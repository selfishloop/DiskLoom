using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using DiskLoom.Models;

namespace DiskLoom.Services;

/// <summary>
/// Ultra-fast direct NTFS Master File Table ($MFT) reader (WizTree / TreeSize Pro style).
/// Uses 16 MB sequential reads, multi-core chunk parsing, and O(1) flat record arrays (zero Dictionary hashing).
/// Requires Administrator privileges and an NTFS drive root (e.g. C:\).
/// </summary>
public static unsafe class NtfsMftScanner
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_ALL = 0x00000007;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
    private const uint FSCTL_GET_NTFS_VOLUME_DATA = 0x00090064;
    private const uint MFT_RECORD_MAGIC = 0x454C4946; // "FILE"
    private const uint ROOT_DIRECTORY_INDEX = 5;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    private static readonly long FileTimeToLocalTicksOffset =
        504911232000000000L + TimeZoneInfo.Local.BaseUtcOffset.Ticks;

    [StructLayout(LayoutKind.Sequential)]
    private struct NTFS_VOLUME_DATA_BUFFER
    {
        public long VolumeSerialNumber;
        public long NumberSectors;
        public long TotalClusters;
        public long FreeClusters;
        public long TotalReserved;
        public uint BytesPerSector;
        public uint BytesPerCluster;
        public uint BytesPerFileRecordSegment;
        public uint ClustersPerFileRecordSegment;
        public long MftValidDataLength;
        public long MftStartLcn;
        public long Mft2StartLcn;
        public long MftZoneStart;
        public long MftZoneEnd;
    }

    private readonly struct DataRun
    {
        public readonly long StartLcn;
        public readonly long ClusterCount;

        public DataRun(long startLcn, long clusterCount)
        {
            StartLcn = startLcn;
            ClusterCount = clusterCount;
        }
    }

    private readonly struct RawFileRecord
    {
        public readonly uint RecordIndex;
        public readonly uint ParentIndex;
        public readonly string Name;
        public readonly long Size;
        public readonly long ModTicks;

        public RawFileRecord(uint recordIndex, uint parentIndex, string name, long size, long modTicks)
        {
            RecordIndex = recordIndex;
            ParentIndex = parentIndex;
            Name = name;
            Size = size;
            ModTicks = modTicks;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice,
        uint dwIoControlCode,
        IntPtr lpInBuffer,
        uint nInBufferSize,
        out NTFS_VOLUME_DATA_BUFFER lpOutBuffer,
        uint nOutBufferSize,
        out uint lpBytesReturned,
        IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFilePointerEx(
        IntPtr hFile,
        long liDistanceToMove,
        out long lpNewFilePointer,
        uint dwMoveMethod);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReadFile(
        IntPtr hFile,
        void* lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        IntPtr lpOverlapped);

    public static bool CanUseMftForPath(string path, out char driveLetter)
    {
        driveLetter = '\0';
        if (!ShellHelper.IsRunningAsAdmin()) return false;
        if (string.IsNullOrWhiteSpace(path)) return false;

        string full;
        try { full = Path.GetFullPath(path); }
        catch { return false; }

        string trimmed = full.TrimEnd('\\', '/');
        if (trimmed.Length != 2 || trimmed[1] != ':' || !char.IsAsciiLetter(trimmed[0]))
        {
            return false;
        }

        try
        {
            var di = new DriveInfo(trimmed + "\\");
            if (!di.IsReady || !string.Equals(di.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            driveLetter = char.ToUpperInvariant(trimmed[0]);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static FileSystemNode? TryScanVolume(
        char driveLetter,
        Action<long, long, long, string>? onProgress,
        CancellationToken token)
    {
        string volumePath = $@"\\.\{driveLetter}:";
        IntPtr hVol = CreateFileW(
            volumePath,
            GENERIC_READ,
            FILE_SHARE_ALL,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_SEQUENTIAL_SCAN,
            IntPtr.Zero);

        if (hVol == INVALID_HANDLE_VALUE)
        {
            return null;
        }

        try
        {
            if (!DeviceIoControl(
                hVol,
                FSCTL_GET_NTFS_VOLUME_DATA,
                IntPtr.Zero,
                0,
                out NTFS_VOLUME_DATA_BUFFER volData,
                (uint)sizeof(NTFS_VOLUME_DATA_BUFFER),
                out _,
                IntPtr.Zero))
            {
                return null;
            }

            uint bytesPerSector = volData.BytesPerSector;
            uint bytesPerCluster = volData.BytesPerCluster;
            uint recordSize = volData.BytesPerFileRecordSegment;
            long mftValidLen = volData.MftValidDataLength;

            if (bytesPerSector == 0 || bytesPerCluster == 0 || recordSize < 512 || mftValidLen <= 0)
            {
                return null;
            }

            FileSystemNode.ActiveClusterSize = bytesPerCluster;

            var runs = ReadMftDataRuns(hVol, volData);
            if (runs == null || runs.Count == 0)
            {
                return null;
            }

            // O(1) direct-indexed arrays sized to total MFT records (zero Dictionary hashing!)
            long totalRecordsLong = (mftValidLen + recordSize - 1) / recordSize;
            if (totalRecordsLong > 50_000_000) return null; // Sanity cap
            int maxRecords = (int)totalRecordsLong + 64;

            var dirs = new FileSystemNode?[maxRecords];
            var dirParents = new uint[maxRecords];
            var fileCounts = new int[maxRecords];
            var extSizes = new ConcurrentDictionary<uint, long>();
            var fileChunks = new ConcurrentBag<List<RawFileRecord>>();

            string rootDisplay = $"{driveLetter}:\\";
            var rootNode = new FileSystemNode
            {
                Name = rootDisplay,
                FullPath = rootDisplay,
                IsDirectory = true,
                LastModified = Directory.Exists(rootDisplay) ? Directory.GetLastWriteTime(rootDisplay) : DateTime.Now,
                IsExpanded = true
            };
            dirs[ROOT_DIRECTORY_INDEX] = rootNode;

            // Stream $MFT in 16 MB sequential chunks and parse each chunk in parallel across CPU cores
            uint chunkSize = (uint)((16 * 1024 * 1024) / recordSize * recordSize);
            if (chunkSize < bytesPerCluster) chunkSize = bytesPerCluster;
            byte* buffer = (byte*)NativeMemory.Alloc(chunkSize);

            long scannedFiles = 0;
            long scannedFolders = 1;
            long totalBytes = 0;
            uint currentRecordBase = 0;
            long remainingValidBytes = mftValidLen;
            var sw = Stopwatch.StartNew();
            long lastReportMs = 0;

            try
            {
                foreach (var run in runs)
                {
                    if (remainingValidBytes <= 0) break;
                    token.ThrowIfCancellationRequested();

                    long runOffsetBytes = run.StartLcn * bytesPerCluster;
                    long runTotalBytes = Math.Min(run.ClusterCount * bytesPerCluster, remainingValidBytes);

                    if (!SetFilePointerEx(hVol, runOffsetBytes, out _, 0))
                    {
                        return null;
                    }

                    long runRemaining = runTotalBytes;
                    while (runRemaining > 0)
                    {
                        token.ThrowIfCancellationRequested();

                        uint toRead = (uint)Math.Min(chunkSize, runRemaining);
                        toRead = (toRead / bytesPerSector) * bytesPerSector;
                        if (toRead == 0) break;

                        if (!ReadFile(hVol, buffer, toRead, out uint bytesRead, IntPtr.Zero) || bytesRead == 0)
                        {
                            break;
                        }

                        int recCount = (int)(bytesRead / recordSize);
                        uint chunkBaseIdx = currentRecordBase;
                        currentRecordBase += (uint)recCount;

                        // Parse this 16 MB chunk across all CPU cores in parallel
                        nint bufAddr = (nint)buffer;
                        int sliceSize = Math.Max(2048, recCount / Math.Max(1, Environment.ProcessorCount));
                        var rangePartitioner = Partitioner.Create(0, recCount, sliceSize);

                        Parallel.ForEach(rangePartitioner, range =>
                        {
                            byte* basePtr = (byte*)bufAddr;
                            var localFiles = new List<RawFileRecord>(Math.Max(64, (range.Item2 - range.Item1) / 2));
                            long lf = 0, ld = 0, lb = 0;

                            for (int i = range.Item1; i < range.Item2; i++)
                            {
                                uint recIdx = chunkBaseIdx + (uint)i;
                                if (recIdx >= (uint)maxRecords) continue;

                                byte* rec = basePtr + ((long)i * recordSize);
                                if (*(uint*)rec != MFT_RECORD_MAGIC) continue;

                                ushort flags = *(ushort*)(rec + 22);
                                if ((flags & 0x0001) == 0) continue; // Deleted

                                if (!ApplyUsaFixup(rec, recordSize, bytesPerSector)) continue;

                                ulong baseRef = *(ulong*)(rec + 32) & 0x0000FFFFFFFFFFFFUL;
                                if (baseRef != 0)
                                {
                                    long extSize = ExtractUnnamedDataSizeOnly(rec, recordSize);
                                    if (extSize > 0)
                                    {
                                        uint baseIdx = (uint)baseRef;
                                        extSizes.AddOrUpdate(baseIdx, extSize, (_, prev) => prev + extSize);
                                    }
                                    continue;
                                }

                                if (recIdx < 16) continue;

                                bool isDir = (flags & 0x0002) != 0;
                                ParsePrimaryRecord(
                                    rec, recordSize, isDir,
                                    out uint parentIdx,
                                    out string? name,
                                    out long dataSize,
                                    out long modTicks);

                                if (string.IsNullOrEmpty(name)) continue;

                                if (isDir)
                                {
                                    dirs[recIdx] = new FileSystemNode
                                    {
                                        Name = name,
                                        IsDirectory = true,
                                        LastModified = modTicks > 0 ? new DateTime(modTicks) : DateTime.MinValue
                                    };
                                    dirParents[recIdx] = parentIdx;
                                    ld++;
                                }
                                else
                                {
                                    localFiles.Add(new RawFileRecord(recIdx, parentIdx, name, dataSize, modTicks));
                                    if (parentIdx < (uint)maxRecords)
                                    {
                                        Interlocked.Increment(ref fileCounts[parentIdx]);
                                    }
                                    lf++;
                                    lb += dataSize;
                                }
                            }

                            if (localFiles.Count > 0) fileChunks.Add(localFiles);
                            if (lf > 0) Interlocked.Add(ref scannedFiles, lf);
                            if (ld > 0) Interlocked.Add(ref scannedFolders, ld);
                            if (lb > 0) Interlocked.Add(ref totalBytes, lb);
                        });

                        runRemaining -= bytesRead;
                        remainingValidBytes -= bytesRead;

                        long nowMs = sw.ElapsedMilliseconds;
                        if (onProgress != null && nowMs - lastReportMs >= 80)
                        {
                            lastReportMs = nowMs;
                            onProgress(
                                Interlocked.Read(ref scannedFiles),
                                Interlocked.Read(ref scannedFolders),
                                Interlocked.Read(ref totalBytes),
                                $"NTFS $MFT ({driveLetter}:) okunuyor...");
                        }
                    }
                }
            }
            finally
            {
                NativeMemory.Free(buffer);
            }

            token.ThrowIfCancellationRequested();

            // Step 3: Link directory tree in O(N) direct array scan (zero hashing)
            int limit = Math.Min(maxRecords, (int)currentRecordBase);
            for (int i = 16; i < limit; i++)
            {
                var dir = dirs[i];
                if (dir == null) continue;
                uint parentIdx = dirParents[i];
                if (parentIdx == (uint)i || parentIdx >= (uint)maxRecords) continue;
                var parentDir = dirs[parentIdx];
                if (parentDir != null)
                {
                    dir.Parent = parentDir;
                    parentDir.AddSubDir(dir);
                }
            }

            // Step 4: Allocate exact-length FileEntry[] arrays via O(1) direct indexing
            var dirArrays = new FileEntry[]?[limit];
            var dirCursors = new int[limit];
            for (int i = 0; i < limit; i++)
            {
                int cnt = fileCounts[i];
                if (cnt > 0 && dirs[i] != null)
                {
                    dirArrays[i] = new FileEntry[cnt];
                }
            }

            bool hasExtSizes = !extSizes.IsEmpty;
            foreach (var chunk in fileChunks)
            {
                for (int i = 0; i < chunk.Count; i++)
                {
                    var rf = chunk[i];
                    if (rf.ParentIndex >= (uint)limit) continue;
                    var arr = dirArrays[rf.ParentIndex];
                    if (arr == null) continue;

                    long sz = rf.Size;
                    if (hasExtSizes && extSizes.TryGetValue(rf.RecordIndex, out long extra))
                    {
                        sz += extra;
                    }

                    int pos = dirCursors[rf.ParentIndex]++;
                    if (pos < arr.Length)
                    {
                        arr[pos] = new FileEntry(rf.Name, sz, rf.ModTicks);
                    }
                }
            }

            for (int i = 0; i < limit; i++)
            {
                var arr = dirArrays[i];
                if (arr != null)
                {
                    dirs[i]!.SetFiles(arr);
                }
            }

            onProgress?.Invoke(
                Interlocked.Read(ref scannedFiles),
                Interlocked.Read(ref scannedFolders),
                Interlocked.Read(ref totalBytes),
                $"NTFS $MFT ({driveLetter}:) ağaç oluşturuluyor...");

            return rootNode;
        }
        finally
        {
            CloseHandle(hVol);
        }
    }

    private static List<DataRun>? ReadMftDataRuns(IntPtr hVol, in NTFS_VOLUME_DATA_BUFFER volData)
    {
        uint recSize = volData.BytesPerFileRecordSegment;
        uint sectorSize = volData.BytesPerSector;
        uint readSize = Math.Max(recSize, sectorSize);
        long mft0Offset = volData.MftStartLcn * volData.BytesPerCluster;

        if (!SetFilePointerEx(hVol, mft0Offset, out _, 0)) return null;

        byte* rec = (byte*)NativeMemory.Alloc(readSize);
        try
        {
            if (!ReadFile(hVol, rec, readSize, out uint bytesRead, IntPtr.Zero) || bytesRead < recSize)
            {
                return null;
            }

            if (*(uint*)rec != MFT_RECORD_MAGIC) return null;
            if (!ApplyUsaFixup(rec, recSize, sectorSize)) return null;

            ushort attrOff = *(ushort*)(rec + 20);
            while (attrOff + 16 <= recSize)
            {
                byte* attr = rec + attrOff;
                uint attrType = *(uint*)attr;
                if (attrType == 0xFFFFFFFF) break;

                uint attrLen = *(uint*)(attr + 4);
                if (attrLen < 16 || attrOff + attrLen > recSize) break;

                byte nonResident = attr[8];
                byte nameLen = attr[9];

                if (attrType == 0x80 && nameLen == 0 && nonResident != 0 && attrOff + 34 <= recSize)
                {
                    ushort runOff = *(ushort*)(attr + 32);
                    if (runOff < attrLen)
                    {
                        return DecodeDataRuns(attr + runOff, (int)(attrLen - runOff));
                    }
                }

                attrOff += (ushort)attrLen;
            }

            return null;
        }
        finally
        {
            NativeMemory.Free(rec);
        }
    }

    private static List<DataRun> DecodeDataRuns(byte* ptr, int maxLen)
    {
        var runs = new List<DataRun>(16);
        int pos = 0;
        long currentLcn = 0;

        while (pos < maxLen)
        {
            byte header = ptr[pos++];
            if (header == 0) break;

            int lenBytes = header & 0x0F;
            int offBytes = (header >> 4) & 0x0F;
            if (lenBytes == 0 || lenBytes > 8 || offBytes > 8 || pos + lenBytes + offBytes > maxLen)
            {
                break;
            }

            long clusterCount = 0;
            for (int i = 0; i < lenBytes; i++)
            {
                clusterCount |= ((long)ptr[pos++]) << (i * 8);
            }

            long lcnDelta = 0;
            if (offBytes > 0)
            {
                for (int i = 0; i < offBytes; i++)
                {
                    lcnDelta |= ((long)ptr[pos++]) << (i * 8);
                }
                if ((ptr[pos - 1] & 0x80) != 0)
                {
                    for (int i = offBytes; i < 8; i++)
                    {
                        lcnDelta |= 0xFFL << (i * 8);
                    }
                }
                currentLcn += lcnDelta;
                if (currentLcn >= 0 && clusterCount > 0)
                {
                    runs.Add(new DataRun(currentLcn, clusterCount));
                }
            }
        }

        return runs;
    }

    private static bool ApplyUsaFixup(byte* rec, uint recordSize, uint bytesPerSector)
    {
        ushort usaOffset = *(ushort*)(rec + 4);
        ushort usaCount = *(ushort*)(rec + 6);
        if (usaCount < 2 || usaOffset + usaCount * 2 > recordSize) return false;

        ushort* usa = (ushort*)(rec + usaOffset);
        ushort usn = usa[0];

        for (int i = 1; i < usaCount; i++)
        {
            uint sectorEndOffset = (uint)(i * bytesPerSector - 2);
            if (sectorEndOffset + 2 > recordSize) break;

            ushort* sectorEnd = (ushort*)(rec + sectorEndOffset);
            if (*sectorEnd != usn) return false;
            *sectorEnd = usa[i];
        }

        return true;
    }

    private static void ParsePrimaryRecord(
        byte* rec,
        uint recordSize,
        bool isDir,
        out uint parentIdx,
        out string? name,
        out long dataSize,
        out long modTicks)
    {
        parentIdx = 0;
        name = null;
        dataSize = 0;
        modTicks = 0;

        byte bestNameSpace = 2;
        bool hasData = false;
        long stdModTicks = 0;
        long fnModTicks = 0;

        ushort attrOff = *(ushort*)(rec + 20);
        while (attrOff + 16 <= recordSize)
        {
            byte* attr = rec + attrOff;
            uint attrType = *(uint*)attr;
            if (attrType == 0xFFFFFFFF) break;

            uint attrLen = *(uint*)(attr + 4);
            if (attrLen < 16 || attrOff + attrLen > recordSize) break;

            byte nonResident = attr[8];
            byte nameLen = attr[9];

            if (attrType == 0x10 && nonResident == 0)
            {
                ushort valOff = *(ushort*)(attr + 20);
                uint valLen = *(uint*)(attr + 16);
                if (valLen >= 16 && attrOff + valOff + 16 <= recordSize)
                {
                    long writeFt = *(long*)(attr + valOff + 8);
                    stdModTicks = FileTimeToLocalTicks(writeFt);
                }
            }
            else if (attrType == 0x30 && nonResident == 0)
            {
                ushort valOff = *(ushort*)(attr + 20);
                uint valLen = *(uint*)(attr + 16);
                if (valLen >= 66 && attrOff + valOff + 66 <= recordSize)
                {
                    byte* fn = attr + valOff;
                    byte fnLenChars = fn[64];
                    byte ns = fn[65];

                    bool shouldTake = name == null || (bestNameSpace == 2 && ns != 2);
                    if (shouldTake && fnLenChars > 0 && attrOff + valOff + 66 + fnLenChars * 2 <= recordSize)
                    {
                        parentIdx = (uint)(*(ulong*)fn & 0x0000FFFFFFFFFFFFUL);
                        fnModTicks = FileTimeToLocalTicks(*(long*)(fn + 16));
                        name = new string((char*)(fn + 66), 0, fnLenChars);
                        bestNameSpace = ns;
                    }
                }
            }
            else if (!isDir && !hasData && attrType == 0x80 && nameLen == 0)
            {
                if (nonResident == 0)
                {
                    dataSize = *(uint*)(attr + 16);
                    hasData = true;
                }
                else if (attrOff + 56 <= recordSize)
                {
                    long startVcn = *(long*)(attr + 16);
                    if (startVcn == 0)
                    {
                        dataSize = *(long*)(attr + 48);
                        hasData = true;
                    }
                }
            }

            attrOff += (ushort)attrLen;
        }

        modTicks = stdModTicks > 0 ? stdModTicks : fnModTicks;
    }

    private static long ExtractUnnamedDataSizeOnly(byte* rec, uint recordSize)
    {
        ushort attrOff = *(ushort*)(rec + 20);
        while (attrOff + 16 <= recordSize)
        {
            byte* attr = rec + attrOff;
            uint attrType = *(uint*)attr;
            if (attrType == 0xFFFFFFFF) break;

            uint attrLen = *(uint*)(attr + 4);
            if (attrLen < 16 || attrOff + attrLen > recordSize) break;

            byte nonResident = attr[8];
            byte nameLen = attr[9];

            if (attrType == 0x80 && nameLen == 0)
            {
                if (nonResident == 0)
                {
                    return *(uint*)(attr + 16);
                }
                if (attrOff + 56 <= recordSize)
                {
                    long startVcn = *(long*)(attr + 16);
                    if (startVcn == 0)
                    {
                        return *(long*)(attr + 48);
                    }
                }
            }

            attrOff += (ushort)attrLen;
        }
        return 0;
    }

    private static long FileTimeToLocalTicks(long fileTime)
    {
        if (fileTime <= 0) return 0;
        long ticks = fileTime + FileTimeToLocalTicksOffset;
        if ((ulong)ticks > (ulong)DateTime.MaxValue.Ticks) return 0;
        return ticks;
    }
}
