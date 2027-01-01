using DiskLoom.Services;

namespace DiskLoom.Models;

public enum SortColumn
{
    Name,
    Size,
    AllocatedSize,
    Percent,
    FileCount,
    FolderCount,
    LastModified
}

public enum SizeUnit
{
    Auto,
    Bytes,
    KB,
    MB,
    GB,
    Percent
}

public sealed class ExtensionStat
{
    public string Extension { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public long TotalSize { get; set; }
    public long AllocatedSize { get; set; }
    public int FileCount { get; set; }
    public Color Color { get; init; }
}

/// <summary>
/// Ultra-compact 24-byte value type for files (no CLR object header, no List, no Parent pointer).
/// Cuts memory usage by ~6x for 1M+ file scans compared to reference-type nodes.
/// </summary>
public readonly struct FileEntry
{
    public readonly string Name;
    public readonly long Size;
    public readonly long LastModifiedTicks;

    public FileEntry(string name, long size, long lastModifiedTicks)
    {
        Name = name;
        Size = size;
        LastModifiedTicks = lastModifiedTicks;
    }

    public DateTime LastModified => LastModifiedTicks <= 0 ? DateTime.MinValue : new DateTime(LastModifiedTicks);
    public string Extension => Path.GetExtension(Name);

    public long GetAllocatedSize(long clusterSize)
    {
        if (Size <= 0) return 0;
        long cs = clusterSize > 0 ? clusterSize : 4096;
        return ((Size + cs - 1) / cs) * cs;
    }
}

public sealed class FileSystemNode
{
    private const byte FlagIsDirectory = 1 << 0;
    private const byte FlagIsAccessDenied = 1 << 1;
    private const byte FlagIsExpanded = 1 << 2;

    public static long ActiveClusterSize { get; set; } = 4096;

    private string? _rootFullPath;
    private byte _flags;
    private List<FileSystemNode>? _subDirs;
    private FileEntry[]? _files;

    public string Name { get; set; } = string.Empty;

    public string FullPath
    {
        get
        {
            if (_rootFullPath != null) return _rootFullPath;
            if (Parent == null) return Name;

            var parts = new Stack<string>();
            var curr = this;
            string root = string.Empty;
            while (curr != null)
            {
                if (curr._rootFullPath != null)
                {
                    root = curr._rootFullPath;
                    break;
                }
                parts.Push(curr.Name);
                curr = curr.Parent;
            }

            if (parts.Count == 0) return root;
            if (string.IsNullOrEmpty(root)) return string.Join(Path.DirectorySeparatorChar, parts);

            string trimmedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return trimmedRoot + Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, parts);
        }
        set => _rootFullPath = value;
    }

    public bool IsDirectory
    {
        get => (_flags & FlagIsDirectory) != 0;
        set { if (value) _flags |= FlagIsDirectory; else _flags &= unchecked((byte)~FlagIsDirectory); }
    }

    public bool IsAccessDenied
    {
        get => (_flags & FlagIsAccessDenied) != 0;
        set { if (value) _flags |= FlagIsAccessDenied; else _flags &= unchecked((byte)~FlagIsAccessDenied); }
    }

    public bool IsExpanded
    {
        get => (_flags & FlagIsExpanded) != 0;
        set { if (value) _flags |= FlagIsExpanded; else _flags &= unchecked((byte)~FlagIsExpanded); }
    }

    public long Size { get; set; }
    public long AllocatedSize { get; set; }
    public int FileCount { get; set; }
    public int FolderCount { get; set; }
    public DateTime LastModified { get; set; }
    public string Extension => IsDirectory ? string.Empty : Path.GetExtension(Name);

    public FileSystemNode? Parent { get; set; }

    public bool HasChildren => (_subDirs != null && _subDirs.Count > 0) || (_files != null && _files.Length > 0);
    public int DirectSubDirCount => _subDirs?.Count ?? 0;
    public int DirectFileCount => _files?.Length ?? 0;
    public IReadOnlyList<FileSystemNode> SubDirs => (IReadOnlyList<FileSystemNode>?)_subDirs ?? Array.Empty<FileSystemNode>();
    public FileEntry[] Files => _files ?? Array.Empty<FileEntry>();

    public void AddSubDir(FileSystemNode dir)
    {
        _subDirs ??= new List<FileSystemNode>(4);
        _subDirs.Add(dir);
    }

    public void SetFiles(FileEntry[]? files)
    {
        _files = (files != null && files.Length > 0) ? files : null;
    }

    public FileSystemNode CreateFileNode(in FileEntry file)
    {
        return new FileSystemNode
        {
            Name = file.Name,
            IsDirectory = false,
            Size = file.Size,
            AllocatedSize = file.GetAllocatedSize(ActiveClusterSize),
            FileCount = 1,
            LastModified = file.LastModified,
            Parent = this
        };
    }

    /// <summary>
    /// Materializes direct children (subdirectories + on-demand file nodes) in the requested sort order.
    /// Called ONLY for visible/expanded/selected folders — never for the whole 1M+ file tree.
    /// </summary>
    public List<FileSystemNode> GetChildren(SortColumn column = SortColumn.Size, bool ascending = false)
    {
        int dirCount = _subDirs?.Count ?? 0;
        int fileCount = _files?.Length ?? 0;
        if (dirCount == 0 && fileCount == 0) return new List<FileSystemNode>(0);

        var list = new List<FileSystemNode>(dirCount + fileCount);
        if (_subDirs != null)
        {
            list.AddRange(_subDirs);
        }
        if (_files != null)
        {
            for (int i = 0; i < _files.Length; i++)
            {
                list.Add(CreateFileNode(in _files[i]));
            }
        }

        if (dirCount > 0 && fileCount > 0)
        {
            list.Sort((a, b) => CompareNodes(a, b, column, ascending));
        }
        return list;
    }

    public double PercentOfParent
    {
        get
        {
            if (Parent == null) return 100.0;
            if (Parent.Size <= 0) return 0.0;
            return Math.Clamp((double)Size / Parent.Size * 100.0, 0.0, 100.0);
        }
    }

    public double PercentOfRoot(long rootSize)
    {
        if (rootSize <= 0) return 0.0;
        return Math.Clamp((double)Size / rootSize * 100.0, 0.0, 100.0);
    }

    public static int CompareNodes(FileSystemNode a, FileSystemNode b, SortColumn column, bool ascending)
    {
        int cmp = column switch
        {
            SortColumn.Name => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name),
            SortColumn.Size or SortColumn.Percent => a.Size.CompareTo(b.Size),
            SortColumn.AllocatedSize => a.AllocatedSize.CompareTo(b.AllocatedSize),
            SortColumn.FileCount => a.FileCount.CompareTo(b.FileCount),
            SortColumn.FolderCount => a.FolderCount.CompareTo(b.FolderCount),
            SortColumn.LastModified => a.LastModified.CompareTo(b.LastModified),
            _ => a.Size.CompareTo(b.Size)
        };

        if (cmp == 0)
        {
            return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
        }

        return ascending ? cmp : -cmp;
    }

    private static int CompareFileEntries(FileEntry a, FileEntry b, SortColumn column, bool ascending)
    {
        int cmp = column switch
        {
            SortColumn.Name => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name),
            SortColumn.Size or SortColumn.Percent or SortColumn.AllocatedSize => a.Size.CompareTo(b.Size),
            SortColumn.LastModified => a.LastModifiedTicks.CompareTo(b.LastModifiedTicks),
            _ => a.Size.CompareTo(b.Size)
        };

        if (cmp == 0)
        {
            return StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
        }

        return ascending ? cmp : -cmp;
    }

    public void SortTreeParallel(SortColumn column, bool ascending)
    {
        if (_files != null && _files.Length > 1)
        {
            Array.Sort(_files, (a, b) => CompareFileEntries(a, b, column, ascending));
        }

        if (_subDirs != null && _subDirs.Count > 0)
        {
            if (_subDirs.Count > 1)
            {
                _subDirs.Sort((a, b) => CompareNodes(a, b, column, ascending));
            }

            Parallel.ForEach(_subDirs, sub => sub.SortTree(column, ascending));
        }
    }

    public void SortTree(SortColumn column, bool ascending)
    {
        // Iterative traversal to avoid stack overflow on very deep directories
        var stack = new Stack<FileSystemNode>();
        stack.Push(this);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node._files != null && node._files.Length > 1)
            {
                Array.Sort(node._files, (a, b) => CompareFileEntries(a, b, column, ascending));
            }

            if (node._subDirs != null && node._subDirs.Count > 0)
            {
                if (node._subDirs.Count > 1)
                {
                    node._subDirs.Sort((a, b) => CompareNodes(a, b, column, ascending));
                }

                for (int i = 0; i < node._subDirs.Count; i++)
                {
                    stack.Push(node._subDirs[i]);
                }
            }
        }
    }

    public void TrimMemory()
    {
        var stack = new Stack<FileSystemNode>();
        stack.Push(this);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node._subDirs != null)
            {
                if (node._subDirs.Count == 0)
                {
                    node._subDirs = null;
                }
                else
                {
                    node._subDirs.TrimExcess();
                    for (int i = 0; i < node._subDirs.Count; i++)
                    {
                        stack.Push(node._subDirs[i]);
                    }
                }
            }
        }
    }

    public void ExpandToLevel(int maxLevel, int currentLevel = 0)
    {
        IsExpanded = currentLevel < maxLevel && IsDirectory && HasChildren;
        if (_subDirs == null) return;
        for (int i = 0; i < _subDirs.Count; i++)
        {
            _subDirs[i].ExpandToLevel(maxLevel, currentLevel + 1);
        }
    }

    public void RecalculateUpwards()
    {
        long cs = ActiveClusterSize;
        var current = this;
        while (current != null)
        {
            if (current.IsDirectory)
            {
                long size = 0;
                long alloc = 0;
                int files = 0;
                int folders = 0;

                if (current._subDirs != null)
                {
                    for (int i = 0; i < current._subDirs.Count; i++)
                    {
                        var child = current._subDirs[i];
                        size += child.Size;
                        alloc += child.AllocatedSize;
                        files += child.FileCount;
                        folders += 1 + child.FolderCount;
                    }
                }

                if (current._files != null)
                {
                    for (int i = 0; i < current._files.Length; i++)
                    {
                        ref readonly var f = ref current._files[i];
                        size += f.Size;
                        alloc += f.GetAllocatedSize(cs);
                        files += 1;
                    }
                }

                current.Size = size;
                current.AllocatedSize = alloc;
                current.FileCount = files;
                current.FolderCount = folders;
            }

            current = current.Parent;
        }
    }

    public void ApplyPartialCleanup(long freedBytes, int deletedFiles, int deletedDirs)
    {
        if (!IsDirectory) return;

        long remainingSize = Math.Max(0, Size - freedBytes);
        long remainingAlloc = Math.Max(0, AllocatedSize - freedBytes);
        int remainingFiles = Math.Max(0, FileCount - deletedFiles);
        int remainingFolders = Math.Max(0, FolderCount - deletedDirs);

        _subDirs = null;
        _files = null;
        Size = remainingSize;
        AllocatedSize = remainingAlloc;
        FileCount = remainingFiles;
        FolderCount = remainingFolders;

        Parent?.RecalculateUpwards();
    }

    public bool RemoveFromParent()
    {
        if (Parent == null) return false;
        var parent = Parent;

        if (IsDirectory)
        {
            if (parent._subDirs != null && parent._subDirs.Remove(this))
            {
                Parent = null;
                parent.RecalculateUpwards();
                return true;
            }
            return false;
        }

        if (parent._files != null)
        {
            int idx = -1;
            for (int i = 0; i < parent._files.Length; i++)
            {
                if (string.Equals(parent._files[i].Name, Name, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }

            if (idx >= 0)
            {
                if (parent._files.Length == 1)
                {
                    parent._files = null;
                }
                else
                {
                    var next = new FileEntry[parent._files.Length - 1];
                    if (idx > 0) Array.Copy(parent._files, 0, next, 0, idx);
                    if (idx < parent._files.Length - 1) Array.Copy(parent._files, idx + 1, next, idx, parent._files.Length - idx - 1);
                    parent._files = next;
                }

                Parent = null;
                parent.RecalculateUpwards();
                return true;
            }
        }

        return false;
    }

    public List<FileSystemNode> GetTopFiles(int maxCount = 100)
    {
        var heap = new PriorityQueue<(FileSystemNode Dir, int FileIndex), long>();

        if (!IsDirectory)
        {
            return new List<FileSystemNode> { this };
        }

        var stack = new Stack<FileSystemNode>();
        stack.Push(this);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node._files != null)
            {
                var files = node._files;
                for (int i = 0; i < files.Length; i++)
                {
                    long sz = files[i].Size;
                    if (heap.Count < maxCount)
                    {
                        heap.Enqueue((node, i), sz);
                    }
                    else if (heap.TryPeek(out _, out long smallest) && sz > smallest)
                    {
                        heap.DequeueEnqueue((node, i), sz);
                    }
                }
            }

            if (node._subDirs != null)
            {
                for (int i = 0; i < node._subDirs.Count; i++)
                {
                    stack.Push(node._subDirs[i]);
                }
            }
        }

        var result = new List<FileSystemNode>(heap.Count);
        while (heap.Count > 0)
        {
            var (dir, idx) = heap.Dequeue();
            result.Add(dir.CreateFileNode(in dir._files![idx]));
        }
        result.Reverse();
        return result;
    }

    public List<ExtensionStat> GetExtensionStats()
    {
        var map = new Dictionary<string, ExtensionStat>(StringComparer.OrdinalIgnoreCase);
        long cs = ActiveClusterSize;

        void AddFile(string extRaw, long size, long alloc)
        {
            string ext = string.IsNullOrEmpty(extRaw) ? L.Get("(Uzantısız)", "(No extension)") : extRaw.ToLowerInvariant();
            if (!map.TryGetValue(ext, out var stat))
            {
                var (category, color) = FileCategoryHelper.GetCategory(ext);
                stat = new ExtensionStat
                {
                    Extension = ext,
                    Category = category,
                    Color = color
                };
                map[ext] = stat;
            }

            stat.TotalSize += size;
            stat.AllocatedSize += alloc;
            stat.FileCount++;
        }

        if (!IsDirectory)
        {
            AddFile(Extension, Size, AllocatedSize);
        }
        else
        {
            var stack = new Stack<FileSystemNode>();
            stack.Push(this);

            while (stack.Count > 0)
            {
                var node = stack.Pop();
                if (node._files != null)
                {
                    var files = node._files;
                    for (int i = 0; i < files.Length; i++)
                    {
                        ref readonly var f = ref files[i];
                        AddFile(f.Extension, f.Size, f.GetAllocatedSize(cs));
                    }
                }

                if (node._subDirs != null)
                {
                    for (int i = 0; i < node._subDirs.Count; i++)
                    {
                        stack.Push(node._subDirs[i]);
                    }
                }
            }
        }

        var list = map.Values.ToList();
        list.Sort((a, b) => b.TotalSize.CompareTo(a.TotalSize));
        return list;
    }
}

public static class FileCategoryHelper
{
    public static (string Category, Color Color) GetCategory(string extension)
    {
        string ext = extension.ToLowerInvariant();
        return ext switch
        {
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".flv" or ".webm" or ".m4v"
                => (L.Get("Video", "Video"), Color.FromArgb(224, 92, 92)),
            ".mp3" or ".wav" or ".flac" or ".aac" or ".ogg" or ".wma" or ".m4a"
                => (L.Get("Ses", "Audio"), Color.FromArgb(230, 145, 56)),
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".svg" or ".ico" or ".tif" or ".tiff" or ".psd" or ".raw"
                => (L.Get("Görsel", "Image"), Color.FromArgb(90, 178, 118)),
            ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" or ".iso" or ".cab" or ".wim"
                => (L.Get("Arşiv / Disk İmajı", "Archive / Disk Image"), Color.FromArgb(156, 108, 214)),
            ".exe" or ".dll" or ".msi" or ".sys" or ".bat" or ".cmd" or ".ps1" or ".com" or ".ocx"
                => (L.Get("Uygulama / Sistem", "App / System"), Color.FromArgb(66, 133, 244)),
            ".cs" or ".cpp" or ".c" or ".h" or ".hpp" or ".js" or ".ts" or ".tsx" or ".jsx" or ".py" or ".java" or ".go" or ".rs" or ".html" or ".css" or ".json" or ".xml" or ".yaml" or ".yml" or ".sql" or ".sln" or ".csproj"
                => (L.Get("Kod / Geliştirme", "Code / Dev"), Color.FromArgb(46, 176, 196)),
            ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".md" or ".rtf" or ".csv" or ".odt"
                => (L.Get("Belge", "Document"), Color.FromArgb(219, 176, 48)),
            ".db" or ".sqlite" or ".mdf" or ".ldf" or ".bak" or ".vmdk" or ".vhdx" or ".vhd" or ".bin" or ".dat" or ".pak"
                => (L.Get("Veritabanı / Veri", "Database / Data"), Color.FromArgb(194, 94, 152)),
            _ => (L.Get("Diğer", "Other"), Color.FromArgb(128, 138, 152))
        };
    }

    public static Color GetColorForNode(FileSystemNode node)
    {
        if (node.IsDirectory)
        {
            return Color.FromArgb(232, 184, 72);
        }
        return GetCategory(node.Extension).Color;
    }
}
