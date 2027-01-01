using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DiskLoom.Services;

public readonly record struct FastDeleteProgress(int DeletedFiles, int DeletedDirs, int SkippedCount, long FreedBytes);

public sealed class FastDeleteResult
{
    public int DeletedFiles { get; init; }
    public int DeletedDirs { get; init; }
    public int SkippedCount { get; init; }
    public long FreedBytes { get; init; }
    public bool RootDeleted { get; init; }
    public bool KeptContainerFolder { get; init; }
    public bool AnyDeleted => DeletedFiles > 0 || DeletedDirs > 0 || RootDeleted;
}

public static class FastDeleter
{
    private const uint FILE_ATTRIBUTE_READONLY = 0x00000001;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
    private const uint INVALID_FILE_ATTRIBUTES = 0xFFFFFFFF;
    private const int ERROR_ACCESS_DENIED = 5;
    private const int FIND_FIRST_EX_LARGE_FETCH = 2;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WIN32_FIND_DATAW
    {
        public uint dwFileAttributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftCreationTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastAccessTime;
        public System.Runtime.InteropServices.ComTypes.FILETIME ftLastWriteTime;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint dwReserved0;
        public uint dwReserved1;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string cFileName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
        public string cAlternateFileName;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributesW(string lpFileName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileAttributesW(string lpFileName, uint dwFileAttributes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteFileW(string lpFileName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveDirectoryW(string lpPathName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileExW(
        string lpFileName,
        int fInfoLevelId,
        out WIN32_FIND_DATAW lpFindFileData,
        int fSearchOp,
        IntPtr lpSearchFilter,
        int dwAdditionalFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FindClose(IntPtr hFindFile);

    public static Task<FastDeleteResult> DeleteAsync(
        string path,
        IProgress<FastDeleteProgress>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() => DeleteCore(path, progress, ct), ct);
    }

    private static FastDeleteResult DeleteCore(
        string rawPath,
        IProgress<FastDeleteProgress>? progress,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
            return new FastDeleteResult();

        string trimmed = rawPath.TrimEnd('\\', '/');
        // Never allow deleting a drive root (e.g. C:\)
        if (trimmed.Length <= 2 || (trimmed.Length == 3 && trimmed[1] == ':'))
            return new FastDeleteResult { SkippedCount = 1 };

        string longPath = ToLongPath(trimmed);
        uint rootAttrs = GetFileAttributesW(longPath);
        if (rootAttrs == INVALID_FILE_ATTRIBUTES)
        {
            return new FastDeleteResult { RootDeleted = true };
        }

        // Single file deletion
        if ((rootAttrs & FILE_ATTRIBUTE_DIRECTORY) == 0)
        {
            long size = TryGetFileSize(longPath);
            if (TryDeleteFile(longPath, rootAttrs))
            {
                return new FastDeleteResult
                {
                    DeletedFiles = 1,
                    FreedBytes = size,
                    RootDeleted = true
                };
            }
            return new FastDeleteResult { SkippedCount = 1, RootDeleted = false };
        }

        // Reparse point / symlink / junction: remove the link itself, NEVER recurse into target!
        if ((rootAttrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
        {
            bool removed = TryRemoveDirectory(longPath, rootAttrs);
            return new FastDeleteResult
            {
                DeletedDirs = removed ? 1 : 0,
                SkippedCount = removed ? 0 : 1,
                RootDeleted = removed
            };
        }

        // Keep well-known container folders like Temp intact (clear contents inside instead of deleting %TEMP% itself)
        string folderName = Path.GetFileName(trimmed);
        bool keepSelf = string.Equals(folderName, "Temp", StringComparison.OrdinalIgnoreCase);

        int deletedFiles = 0;
        int deletedDirs = 0;
        int skipped = 0;
        long freedBytes = 0;

        var dirsToVisit = new Stack<string>();
        var dirsBottomUp = new List<string>(256);
        var fileBatch = new List<(string Path, long Size, uint Attrs)>(2048);

        dirsToVisit.Push(longPath);
        dirsBottomUp.Add(longPath);

        var sw = Stopwatch.StartNew();
        long lastReportMs = 0;

        void FlushFileBatch()
        {
            if (fileBatch.Count == 0) return;

            var parallelOpts = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 16),
                CancellationToken = ct
            };

            try
            {
                Parallel.ForEach(fileBatch, parallelOpts, item =>
                {
                    if (TryDeleteFile(item.Path, item.Attrs))
                    {
                        Interlocked.Increment(ref deletedFiles);
                        if (item.Size > 0) Interlocked.Add(ref freedBytes, item.Size);
                    }
                    else
                    {
                        Interlocked.Increment(ref skipped);
                    }
                });
            }
            catch (OperationCanceledException)
            {
                // Stopped by cancellation
            }

            fileBatch.Clear();

            long nowMs = sw.ElapsedMilliseconds;
            if (progress != null && nowMs - lastReportMs >= 100)
            {
                lastReportMs = nowMs;
                progress.Report(new FastDeleteProgress(deletedFiles, deletedDirs, skipped, freedBytes));
            }
        }

        // Phase 1: Walk directory tree & delete files in parallel batches
        while (dirsToVisit.Count > 0 && !ct.IsCancellationRequested)
        {
            string currentDir = dirsToVisit.Pop();
            string searchPattern = currentDir + "\\*";

            // FindExInfoBasic (1) skips short 8.3 names for faster enumeration
            IntPtr hFind = FindFirstFileExW(searchPattern, 1, out var data, 0, IntPtr.Zero, FIND_FIRST_EX_LARGE_FETCH);
            if (hFind == INVALID_HANDLE_VALUE)
            {
                skipped++;
                continue;
            }

            try
            {
                do
                {
                    string name = data.cFileName;
                    if (name == "." || name == "..") continue;

                    string childPath = currentDir + "\\" + name;
                    uint attrs = data.dwFileAttributes;

                    if ((attrs & FILE_ATTRIBUTE_DIRECTORY) != 0)
                    {
                        if ((attrs & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                        {
                            // Remove junction/symlink directly without recursing
                            if (TryRemoveDirectory(childPath, attrs))
                                deletedDirs++;
                            else
                                skipped++;
                        }
                        else
                        {
                            dirsToVisit.Push(childPath);
                            dirsBottomUp.Add(childPath);
                        }
                    }
                    else
                    {
                        long fileSize = ((long)data.nFileSizeHigh << 32) | data.nFileSizeLow;
                        fileBatch.Add((childPath, fileSize, attrs));
                        if (fileBatch.Count >= 2048)
                        {
                            FlushFileBatch();
                        }
                    }
                }
                while (!ct.IsCancellationRequested && FindNextFileW(hFind, out data));
            }
            finally
            {
                FindClose(hFind);
            }
        }

        FlushFileBatch();

        // Phase 2: Remove subdirectories bottom-up (deepest first)
        bool rootDeleted = false;
        int stopIndex = keepSelf ? 1 : 0;

        for (int i = dirsBottomUp.Count - 1; i >= stopIndex && !ct.IsCancellationRequested; i--)
        {
            string dir = dirsBottomUp[i];
            if (TryRemoveDirectory(dir, 0))
            {
                deletedDirs++;
                if (i == 0) rootDeleted = true;
            }
            else if (i > 0)
            {
                // Non-empty because of a locked file inside; already counted or locked dir
                skipped++;
            }
        }

        progress?.Report(new FastDeleteProgress(deletedFiles, deletedDirs, skipped, freedBytes));

        return new FastDeleteResult
        {
            DeletedFiles = deletedFiles,
            DeletedDirs = deletedDirs,
            SkippedCount = skipped,
            FreedBytes = freedBytes,
            RootDeleted = rootDeleted,
            KeptContainerFolder = keepSelf
        };
    }

    private static bool TryDeleteFile(string longPath, uint attrs)
    {
        if (DeleteFileW(longPath)) return true;

        int err = Marshal.GetLastWin32Error();
        if (err == ERROR_ACCESS_DENIED || (attrs & FILE_ATTRIBUTE_READONLY) != 0)
        {
            SetFileAttributesW(longPath, FILE_ATTRIBUTE_NORMAL);
            return DeleteFileW(longPath);
        }

        return false;
    }

    private static bool TryRemoveDirectory(string longPath, uint attrs)
    {
        if (RemoveDirectoryW(longPath)) return true;

        int err = Marshal.GetLastWin32Error();
        if (err == ERROR_ACCESS_DENIED || (attrs & FILE_ATTRIBUTE_READONLY) != 0)
        {
            SetFileAttributesW(longPath, FILE_ATTRIBUTE_NORMAL);
            return RemoveDirectoryW(longPath);
        }

        return false;
    }

    private static long TryGetFileSize(string longPath)
    {
        try
        {
            return new FileInfo(longPath).Length;
        }
        catch
        {
            return 0;
        }
    }

    private static string ToLongPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path;

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
            return @"\\?\UNC\" + path[2..];

        return @"\\?\" + Path.GetFullPath(path);
    }
}
