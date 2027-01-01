using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using DiskLoom.Models;

namespace DiskLoom.Services;

public sealed class LiveFolderStat
{
    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public long AllocatedSize { get; init; }
    public int FileCount { get; init; }
    public int FolderCount { get; init; }
    public DateTime LastModified { get; init; }
}

public sealed class ScanProgress
{
    public long ScannedFiles { get; init; }
    public long ScannedFolders { get; init; }
    public long TotalBytes { get; init; }
    public int AccessDeniedCount { get; init; }
    public string CurrentPath { get; init; } = string.Empty;
    public TimeSpan Elapsed { get; init; }
    public List<LiveFolderStat>? LiveTopEntries { get; init; }
}

public sealed class ScanResult
{
    public required FileSystemNode RootNode { get; init; }
    public int AccessDeniedCount { get; init; }
    public TimeSpan Elapsed { get; init; }
    public bool WasCancelled { get; init; }
    public string EngineUsed { get; init; } = "NT API";
}

public sealed class DiskScanner
{
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x400;
    private const uint FILE_LIST_DIRECTORY = 0x00000001;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint FILE_SHARE_ALL = 0x00000007;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const int ERROR_ACCESS_DENIED = 5;
    private const int FILE_DIRECTORY_INFORMATION_CLASS = 1;
    private const int QUERY_BUFFER_SIZE = 65536; // 64 KB native buffer per worker
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    // Win32 FILETIME epoch (1601-01-01) to .NET DateTime.Ticks + local UTC offset
    private static readonly long FileTimeToLocalTicksOffset =
        504911232000000000L + TimeZoneInfo.Local.BaseUtcOffset.Ticks;

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_STATUS_BLOCK
    {
        public IntPtr Status;
        public IntPtr Information;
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

    [DllImport("ntdll.dll")]
    private static extern unsafe int NtQueryDirectoryFile(
        IntPtr FileHandle,
        IntPtr Event,
        IntPtr ApcRoutine,
        IntPtr ApcContext,
        out IO_STATUS_BLOCK IoStatusBlock,
        void* FileInformation,
        uint Length,
        int FileInformationClass,
        [MarshalAs(UnmanagedType.U1)] bool ReturnSingleEntry,
        IntPtr FileName,
        [MarshalAs(UnmanagedType.U1)] bool RestartScan);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr proc, nint min, nint max);

    private readonly struct WorkItem
    {
        public FileSystemNode Node { get; init; }
        public string Win32Path { get; init; }
        public int TopLevelIndex { get; init; }
    }

    private sealed class TopSlot
    {
        public required FileSystemNode Node;
        public long Size;
        public long AllocatedSize;
        public int FileCount;
        public int FolderCount;
    }

    private long _scannedFiles;
    private long _scannedFolders;
    private long _totalBytes;
    private int _accessDeniedCount;
    private string _currentPath = string.Empty;
    private long _clusterSize = 4096;

    public async Task<ScanResult> ScanAsync(
        string rootPath,
        IProgress<ScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        _scannedFiles = 0;
        _scannedFolders = 0;
        _totalBytes = 0;
        _accessDeniedCount = 0;
        _currentPath = rootPath;
        _clusterSize = ShellHelper.GetClusterSize(rootPath);
        FileSystemNode.ActiveClusterSize = _clusterSize;

        var stopwatch = Stopwatch.StartNew();
        using var timerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        TopSlot[]? topSlots = null;
        FileSystemNode? rootNode = null;

        Task? progressTask = null;
        if (progress != null)
        {
            progressTask = Task.Run(async () =>
            {
                try
                {
                    int tick = 0;
                    while (!timerCts.Token.IsCancellationRequested)
                    {
                        tick++;
                        List<LiveFolderStat>? liveEntries = null;
                        var slotsSnapshot = Volatile.Read(ref topSlots);
                        if (slotsSnapshot != null && tick % 3 == 0)
                        {
                            liveEntries = new List<LiveFolderStat>(slotsSnapshot.Length);
                            for (int i = 0; i < slotsSnapshot.Length; i++)
                            {
                                var s = slotsSnapshot[i];
                                liveEntries.Add(new LiveFolderStat
                                {
                                    Name = s.Node.Name,
                                    FullPath = s.Node.FullPath,
                                    IsDirectory = s.Node.IsDirectory,
                                    Size = Interlocked.Read(ref s.Size),
                                    AllocatedSize = Interlocked.Read(ref s.AllocatedSize),
                                    FileCount = Volatile.Read(ref s.FileCount),
                                    FolderCount = Volatile.Read(ref s.FolderCount),
                                    LastModified = s.Node.LastModified
                                });
                            }
                        }

                        progress.Report(new ScanProgress
                        {
                            ScannedFiles = Interlocked.Read(ref _scannedFiles),
                            ScannedFolders = Interlocked.Read(ref _scannedFolders),
                            TotalBytes = Interlocked.Read(ref _totalBytes),
                            AccessDeniedCount = Volatile.Read(ref _accessDeniedCount),
                            CurrentPath = Volatile.Read(ref _currentPath),
                            Elapsed = stopwatch.Elapsed,
                            LiveTopEntries = liveEntries
                        });

                        await Task.Delay(120, timerCts.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Expected when scan finishes
                }
            }, CancellationToken.None);
        }

        bool cancelled = false;
        string engineUsed = "NT API";
        try
        {
            if (NtfsMftScanner.CanUseMftForPath(rootPath, out char driveLetter))
            {
                rootNode = await Task.Run(() => NtfsMftScanner.TryScanVolume(
                    driveLetter,
                    (files, folders, bytes, status) =>
                    {
                        Interlocked.Exchange(ref _scannedFiles, files);
                        Interlocked.Exchange(ref _scannedFolders, folders);
                        Interlocked.Exchange(ref _totalBytes, bytes);
                        Volatile.Write(ref _currentPath, status);
                    },
                    cancellationToken), cancellationToken);

                if (rootNode != null)
                {
                    engineUsed = "NTFS MFT";
                }
            }

            if (rootNode == null)
            {
                rootNode = await Task.Run(() => ScanParallelWorkStealing(rootPath, slots => Volatile.Write(ref topSlots, slots), cancellationToken), cancellationToken);
                engineUsed = "NT API";
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            rootNode ??= new FileSystemNode
            {
                Name = GetDisplayName(rootPath),
                FullPath = rootPath,
                IsDirectory = true,
                LastModified = Directory.Exists(rootPath) ? Directory.GetLastWriteTime(rootPath) : DateTime.Now
            };
        }
        finally
        {
            timerCts.Cancel();
            if (progressTask != null)
            {
                try { await progressTask; } catch { }
            }
        }

        if (!cancelled)
        {
            topSlots = null;
            await Task.Run(() =>
            {
                AggregateBottomUp(rootNode);
                rootNode.SortTreeParallel(SortColumn.Size, ascending: false);
                rootNode.TrimMemory();
                rootNode.IsExpanded = true;
            }, CancellationToken.None);

            // Reclaim temporary scan memory asynchronously after returning results so UI stays instant
            _ = Task.Run(async () =>
            {
                await Task.Delay(250);
                ReclaimMemoryToOS();
            });
        }

        stopwatch.Stop();

        progress?.Report(new ScanProgress
        {
            ScannedFiles = Interlocked.Read(ref _scannedFiles),
            ScannedFolders = Interlocked.Read(ref _scannedFolders),
            TotalBytes = Interlocked.Read(ref _totalBytes),
            AccessDeniedCount = Volatile.Read(ref _accessDeniedCount),
            CurrentPath = rootPath,
            Elapsed = stopwatch.Elapsed
        });

        return new ScanResult
        {
            RootNode = rootNode,
            AccessDeniedCount = _accessDeniedCount,
            Elapsed = stopwatch.Elapsed,
            WasCancelled = cancelled,
            EngineUsed = engineUsed
        };
    }

    private unsafe FileSystemNode ScanParallelWorkStealing(
        string rootPath,
        Action<TopSlot[]> onTopSlotsReady,
        CancellationToken token)
    {
        string normalizedRoot = Path.GetFullPath(rootPath);
        string win32Root = ToWin32LongPath(normalizedRoot);

        var root = new FileSystemNode
        {
            Name = GetDisplayName(normalizedRoot),
            FullPath = normalizedRoot,
            IsDirectory = true,
            LastModified = Directory.Exists(normalizedRoot) ? SafeGetLastWriteTime(normalizedRoot) : DateTime.MinValue,
            IsExpanded = true
        };

        Interlocked.Increment(ref _scannedFolders);

        var queue = new ConcurrentQueue<WorkItem>();
        int pendingWork = 0;

        var topSlotsList = new List<TopSlot>();
        void* rootBuf = NativeMemory.Alloc(QUERY_BUFFER_SIZE);
        try
        {
            EnumerateRootDirectory(root, win32Root, topSlotsList, queue, ref pendingWork, rootBuf, token);
        }
        finally
        {
            NativeMemory.Free(rootBuf);
        }

        var topSlots = topSlotsList.ToArray();
        onTopSlotsReady(topSlots);

        if (pendingWork == 0)
        {
            return root;
        }

        // Launch high-concurrency worker pool with per-worker 64 KB unmanaged NtQueryDirectoryFile buffers
        int workerCount = Math.Clamp(Environment.ProcessorCount * 2, 4, 32);
        using var workSignal = new ManualResetEventSlim(true);
        using var allDone = new ManualResetEventSlim(false);
        Exception? workerError = null;

        var tasks = new Task[workerCount];
        for (int w = 0; w < workerCount; w++)
        {
            tasks[w] = Task.Run(() =>
            {
                var fileBuf = new List<FileEntry>(32);
                void* queryBuf = NativeMemory.Alloc(QUERY_BUFFER_SIZE);
                try
                {
                    while (!token.IsCancellationRequested)
                    {
                        if (queue.TryDequeue(out var item))
                        {
                            ProcessDirectory(item, topSlots, queue, ref pendingWork, workSignal, fileBuf, queryBuf, token);

                            if (Interlocked.Decrement(ref pendingWork) == 0)
                            {
                                allDone.Set();
                                workSignal.Set();
                                break;
                            }
                        }
                        else
                        {
                            if (Volatile.Read(ref pendingWork) == 0)
                            {
                                break;
                            }
                            workSignal.Reset();
                            if (queue.IsEmpty && Volatile.Read(ref pendingWork) > 0)
                            {
                                workSignal.Wait(10, token);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    allDone.Set();
                    workSignal.Set();
                }
                catch (Exception ex)
                {
                    Interlocked.CompareExchange(ref workerError, ex, null);
                    allDone.Set();
                    workSignal.Set();
                }
                finally
                {
                    NativeMemory.Free(queryBuf);
                }
            }, CancellationToken.None);
        }

        Task.WaitAll(tasks);
        token.ThrowIfCancellationRequested();

        if (workerError != null)
        {
            throw workerError;
        }

        return root;
    }

    private unsafe void EnumerateRootDirectory(
        FileSystemNode root,
        string win32DirPath,
        List<TopSlot> topSlotsList,
        ConcurrentQueue<WorkItem> queue,
        ref int pendingWork,
        void* queryBuf,
        CancellationToken token)
    {
        IntPtr hDir = CreateFileW(
            win32DirPath,
            FILE_LIST_DIRECTORY | SYNCHRONIZE,
            FILE_SHARE_ALL,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS,
            IntPtr.Zero);

        if (hDir == INVALID_HANDLE_VALUE)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == ERROR_ACCESS_DENIED)
            {
                root.IsAccessDenied = true;
                Interlocked.Increment(ref _accessDeniedCount);
            }
            return;
        }

        long localFiles = 0;
        long localBytes = 0;
        string basePath = win32DirPath.EndsWith('\\') ? win32DirPath : win32DirPath + "\\";
        var rootFiles = new List<FileEntry>(16);

        try
        {
            while (!token.IsCancellationRequested)
            {
                int status = NtQueryDirectoryFile(
                    hDir,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    out IO_STATUS_BLOCK ioStatus,
                    queryBuf,
                    QUERY_BUFFER_SIZE,
                    FILE_DIRECTORY_INFORMATION_CLASS,
                    false,
                    IntPtr.Zero,
                    false);

                if (status != 0 || ioStatus.Information == IntPtr.Zero)
                {
                    break;
                }

                byte* ptr = (byte*)queryBuf;
                while (true)
                {
                    uint nextOffset = *(uint*)ptr;
                    uint attrs = *(uint*)(ptr + 56);
                    uint nameByteLen = *(uint*)(ptr + 60);
                    int charCount = (int)(nameByteLen >> 1);
                    char* namePtr = (char*)(ptr + 64);

                    if ((attrs & FILE_ATTRIBUTE_REPARSE_POINT) == 0 && !IsDotDirectory(namePtr, charCount))
                    {
                        long writeFt = *(long*)(ptr + 24);
                        long modTicks = FileTimeToLocalTicks(writeFt);
                        string name = new string(namePtr, 0, charCount);

                        if ((attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            var dirNode = new FileSystemNode
                            {
                                Name = name,
                                IsDirectory = true,
                                LastModified = modTicks > 0 ? new DateTime(modTicks) : DateTime.MinValue,
                                Parent = root
                            };

                            root.AddSubDir(dirNode);

                            int slotIdx = topSlotsList.Count;
                            topSlotsList.Add(new TopSlot { Node = dirNode });

                            Interlocked.Increment(ref pendingWork);
                            queue.Enqueue(new WorkItem
                            {
                                Node = dirNode,
                                Win32Path = basePath + name,
                                TopLevelIndex = slotIdx
                            });
                        }
                        else
                        {
                            long size = *(long*)(ptr + 40);
                            long alloc = ShellHelper.AlignToCluster(size, _clusterSize);

                            rootFiles.Add(new FileEntry(name, size, modTicks));

                            var previewNode = new FileSystemNode
                            {
                                Name = name,
                                IsDirectory = false,
                                Size = size,
                                AllocatedSize = alloc,
                                FileCount = 1,
                                LastModified = modTicks > 0 ? new DateTime(modTicks) : DateTime.MinValue,
                                Parent = root
                            };
                            topSlotsList.Add(new TopSlot
                            {
                                Node = previewNode,
                                Size = size,
                                AllocatedSize = alloc,
                                FileCount = 1
                            });

                            localFiles++;
                            localBytes += size;
                        }
                    }

                    if (nextOffset == 0) break;
                    ptr += nextOffset;
                }
            }
        }
        finally
        {
            CloseHandle(hDir);
        }

        if (rootFiles.Count > 0)
        {
            root.SetFiles(rootFiles.ToArray());
        }

        if (localFiles > 0)
        {
            Interlocked.Add(ref _scannedFiles, localFiles);
            Interlocked.Add(ref _totalBytes, localBytes);
        }
    }

    private unsafe void ProcessDirectory(
        WorkItem item,
        TopSlot[] topSlots,
        ConcurrentQueue<WorkItem> queue,
        ref int pendingWork,
        ManualResetEventSlim workSignal,
        List<FileEntry> fileBuf,
        void* queryBuf,
        CancellationToken token)
    {
        var dirNode = item.Node;
        string win32DirPath = item.Win32Path;

        IntPtr hDir = CreateFileW(
            win32DirPath,
            FILE_LIST_DIRECTORY | SYNCHRONIZE,
            FILE_SHARE_ALL,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS,
            IntPtr.Zero);

        if (hDir == INVALID_HANDLE_VALUE)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == ERROR_ACCESS_DENIED)
            {
                dirNode.IsAccessDenied = true;
                Interlocked.Increment(ref _accessDeniedCount);
            }
            return;
        }

        fileBuf.Clear();
        long localFiles = 0;
        long localFolders = 0;
        long localBytes = 0;
        long localAlloc = 0;
        string basePath = win32DirPath.EndsWith('\\') ? win32DirPath : win32DirPath + "\\";
        bool enqueuedAny = false;

        try
        {
            while (!token.IsCancellationRequested)
            {
                int status = NtQueryDirectoryFile(
                    hDir,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    out IO_STATUS_BLOCK ioStatus,
                    queryBuf,
                    QUERY_BUFFER_SIZE,
                    FILE_DIRECTORY_INFORMATION_CLASS,
                    false,
                    IntPtr.Zero,
                    false);

                if (status != 0 || ioStatus.Information == IntPtr.Zero)
                {
                    break;
                }

                byte* ptr = (byte*)queryBuf;
                while (true)
                {
                    uint nextOffset = *(uint*)ptr;
                    uint attrs = *(uint*)(ptr + 56);
                    uint nameByteLen = *(uint*)(ptr + 60);
                    int charCount = (int)(nameByteLen >> 1);
                    char* namePtr = (char*)(ptr + 64);

                    // Skip reparse points and "." / ".." directly on char* with ZERO string allocation
                    if ((attrs & FILE_ATTRIBUTE_REPARSE_POINT) == 0 && !IsDotDirectory(namePtr, charCount))
                    {
                        long writeFt = *(long*)(ptr + 24);
                        long modTicks = FileTimeToLocalTicks(writeFt);
                        string name = new string(namePtr, 0, charCount);

                        if ((attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
                        {
                            var subDir = new FileSystemNode
                            {
                                Name = name,
                                IsDirectory = true,
                                LastModified = modTicks > 0 ? new DateTime(modTicks) : DateTime.MinValue,
                                Parent = dirNode
                            };

                            dirNode.AddSubDir(subDir);
                            localFolders++;

                            Interlocked.Increment(ref pendingWork);
                            queue.Enqueue(new WorkItem
                            {
                                Node = subDir,
                                Win32Path = basePath + name,
                                TopLevelIndex = item.TopLevelIndex
                            });
                            enqueuedAny = true;
                        }
                        else
                        {
                            long size = *(long*)(ptr + 40);
                            long alloc = ShellHelper.AlignToCluster(size, _clusterSize);

                            fileBuf.Add(new FileEntry(name, size, modTicks));
                            localFiles++;
                            localBytes += size;
                            localAlloc += alloc;
                        }
                    }

                    if (nextOffset == 0) break;
                    ptr += nextOffset;
                }
            }
        }
        finally
        {
            CloseHandle(hDir);
        }

        if (fileBuf.Count > 0)
        {
            dirNode.SetFiles(fileBuf.ToArray());
        }

        if (enqueuedAny)
        {
            workSignal.Set();
        }

        Interlocked.Increment(ref _scannedFolders);
        if (localFiles > 0)
        {
            Interlocked.Add(ref _scannedFiles, localFiles);
            Interlocked.Add(ref _totalBytes, localBytes);
        }

        var slot = topSlots[item.TopLevelIndex];
        if (localBytes > 0) Interlocked.Add(ref slot.Size, localBytes);
        if (localAlloc > 0) Interlocked.Add(ref slot.AllocatedSize, localAlloc);
        if (localFiles > 0) Interlocked.Add(ref slot.FileCount, (int)localFiles);
        if (localFolders > 0) Interlocked.Add(ref slot.FolderCount, (int)localFolders);

        Volatile.Write(ref _currentPath, dirNode.Name);
    }

    private static unsafe bool IsDotDirectory(char* namePtr, int charCount)
    {
        if (charCount == 1 && namePtr[0] == '.') return true;
        if (charCount == 2 && namePtr[0] == '.' && namePtr[1] == '.') return true;
        return false;
    }

    private static long FileTimeToLocalTicks(long fileTime)
    {
        if (fileTime <= 0) return 0;
        long ticks = fileTime + FileTimeToLocalTicksOffset;
        if ((ulong)ticks > (ulong)DateTime.MaxValue.Ticks) return 0;
        return ticks;
    }

    private static void AggregateBottomUp(FileSystemNode root)
    {
        long cs = FileSystemNode.ActiveClusterSize;
        var stack = new Stack<(FileSystemNode Node, bool Visited)>();
        stack.Push((root, false));

        while (stack.Count > 0)
        {
            var (node, visited) = stack.Pop();
            if (!node.IsDirectory) continue;

            if (!visited)
            {
                stack.Push((node, true));
                var subDirs = node.SubDirs;
                for (int i = 0; i < subDirs.Count; i++)
                {
                    stack.Push((subDirs[i], false));
                }
            }
            else
            {
                long size = 0;
                long alloc = 0;
                int files = 0;
                int folders = 0;

                var subDirs = node.SubDirs;
                for (int i = 0; i < subDirs.Count; i++)
                {
                    var c = subDirs[i];
                    size += c.Size;
                    alloc += c.AllocatedSize;
                    files += c.FileCount;
                    folders += 1 + c.FolderCount;
                }

                var fileEntries = node.Files;
                for (int i = 0; i < fileEntries.Length; i++)
                {
                    ref readonly var f = ref fileEntries[i];
                    size += f.Size;
                    alloc += f.GetAllocatedSize(cs);
                    files += 1;
                }

                node.Size = size;
                node.AllocatedSize = alloc;
                node.FileCount = files;
                node.FolderCount = folders;
            }
        }
    }

    public static void ReclaimMemoryToOS()
    {
        try
        {
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
        }
        catch
        {
            // Non-fatal
        }
    }

    private static string ToWin32LongPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path;
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return @"\\?\UNC\" + path.Substring(2);
        return @"\\?\" + path;
    }

    private static DateTime SafeGetLastWriteTime(string path)
    {
        try { return Directory.GetLastWriteTime(path); }
        catch { return DateTime.MinValue; }
    }

    private static string GetDisplayName(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length == 2 && trimmed[1] == ':')
        {
            return trimmed + "\\";
        }
        return Path.GetFileName(trimmed) is { Length: > 0 } name ? name : path;
    }
}
