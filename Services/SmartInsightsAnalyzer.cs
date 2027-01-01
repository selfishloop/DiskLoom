using System.Security.Cryptography;
using DiskLoom.Models;

namespace DiskLoom.Services;

public enum InsightRisk
{
    Safe,      // 🟢 Güvenle temizlenebilir (Temp, GPU/Browser Cache, CrashDump, DeliveryOptimization)
    Cache,     // 🟡 Geliştirici / Oyun / Uygulama önbelleği (yeniden oluşturulabilir)
    Duplicate, // 🟣 Aynı içeriğe sahip büyük kopya dosyalar
    Review     // 🔵 İncele (İndirilenler, eski dosyalar, sistem ipuçları)
}

public sealed class InsightItem
{
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required InsightRisk Risk { get; init; }
    public required long SizeBytes { get; init; }
    public required FileSystemNode PrimaryTarget { get; init; }
    public bool CanDirectDelete { get; init; } = true;
    public string? SystemTip { get; init; }
}

public sealed class SmartInsightsReport
{
    public required string RootPath { get; init; }
    public long TotalRootBytes { get; init; }
    public long SafeBytes { get; init; }
    public long CacheBytes { get; init; }
    public long DuplicateBytes { get; init; }
    public long ReviewBytes { get; init; }
    public long TotalReclaimableBytes => SafeBytes + CacheBytes + DuplicateBytes + ReviewBytes;
    public required string SummaryText { get; init; }
    public required List<InsightItem> Items { get; init; }
}

public static class SmartInsightsAnalyzer
{
    private const long MB = 1024L * 1024L;
    private const long GB = 1024L * 1024L * 1024L;

    private static readonly HashSet<string> SafeTempDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Temp", "CrashDumps", "Minidump", "DXCache", "GLCache", "NV_Cache",
        "ShaderCache", "D3DSCache", "DirectXShaderCache", "GPUCache", "Code Cache",
        "ReportArchive", "ReportQueue"
    };

    private static readonly HashSet<string> DevCacheDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".nuget", "npm-cache", "pnpm-store", ".gradle", "__pycache__", "Intermediate"
    };

    private static readonly HashSet<string> TrashExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".log", ".dmp", ".tmp", ".bak", ".old"
    };

    private static readonly HashSet<string> DownloadInstallerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".iso", ".exe", ".msi", ".zip", ".rar", ".7z", ".img"
    };

    public static SmartInsightsReport Analyze(FileSystemNode root, CancellationToken ct = default)
    {
        var items = new List<InsightItem>();
        var largeOldFiles = new List<(FileSystemNode Dir, FileEntry File, int AgeDays)>();
        var largeTrashFiles = new List<(FileSystemNode Dir, FileEntry File)>();
        var largeDownloads = new List<(FileSystemNode Dir, FileEntry File)>();
        var dupCandidatesBySize = new Dictionary<long, List<(FileSystemNode Dir, FileEntry File)>>();
        var now = DateTime.Now;

        var stack = new Stack<(FileSystemNode Node, bool InDownloads, bool InSystem)>();
        stack.Push((root, false, false));

        while (stack.Count > 0)
        {
            if (ct.IsCancellationRequested) break;
            var (node, inDownloads, inSystem) = stack.Pop();
            if (!node.IsDirectory) continue;

            bool isDownloadsHere = inDownloads || string.Equals(node.Name, "Downloads", StringComparison.OrdinalIgnoreCase);
            bool isSystemHere = inSystem ||
                (node.Parent != null && node.Parent.Parent == null &&
                 string.Equals(node.Name, "Windows", StringComparison.OrdinalIgnoreCase));

            // 1. Directory-level smart rules
            if (node.Parent != null && node.Size >= 15 * MB)
            {
                if (TryClassifyDirectory(node, now, out var dirInsight))
                {
                    items.Add(dirInsight!);
                    continue;
                }
            }

            // 2. Scan direct files
            var files = node.Files;
            for (int i = 0; i < files.Length; i++)
            {
                ref readonly var f = ref files[i];
                if (f.Size < 50 * MB) continue;

                // Track 50 MB+ non-system files for ultra-fast duplicate detection
                if (!isSystemHere && f.Size >= 50 * MB)
                {
                    if (!dupCandidatesBySize.TryGetValue(f.Size, out var bucket))
                    {
                        bucket = new List<(FileSystemNode, FileEntry)>(2);
                        dupCandidatesBySize[f.Size] = bucket;
                    }
                    bucket.Add((node, f));
                }

                // System root files (hiberfil.sys / pagefile.sys)
                if (node.Parent == null &&
                    (string.Equals(f.Name, "hiberfil.sys", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(f.Name, "pagefile.sys", StringComparison.OrdinalIgnoreCase)) &&
                    f.Size >= 1 * GB)
                {
                    bool isHiber = f.Name.StartsWith("hiber", StringComparison.OrdinalIgnoreCase);
                    items.Add(new InsightItem
                    {
                        Title = isHiber
                            ? L.Get("Hazırda Bekletme Dosyası (hiberfil.sys)", "Hibernation File (hiberfil.sys)")
                            : L.Get("Sanal Bellek Dosyası (pagefile.sys)", "Virtual Memory Page File (pagefile.sys)"),
                        Description = isHiber
                            ? L.Get(
                                "Windows'un Hızlı Başlatma ve Hazırda Bekletme özelliği için ayırdığı sistem dosyası.",
                                "System file reserved by Windows for Fast Startup and Hibernation.")
                            : L.Get(
                                "Windows sanal bellek (RAM taşma) dosyası. Doğrudan silinemez.",
                                "Windows virtual memory (RAM paging) file. Cannot be deleted directly."),
                        Risk = InsightRisk.Review,
                        SizeBytes = f.Size,
                        PrimaryTarget = node.CreateFileNode(in f),
                        CanDirectDelete = false,
                        SystemTip = isHiber
                            ? L.Get(
                                "İpucu: Yönetici PowerShell'de 'powercfg /h off' komutuyla bu alanı anında boşaltabilirsin.",
                                "Tip: Run 'powercfg /h off' in an elevated PowerShell to reclaim this space immediately.")
                            : L.Get(
                                "İpucu: Sistem Özellikleri → Performans → Sanal Bellek ekranından boyutu sınırlandırılabilir.",
                                "Tip: You can limit its size under System Properties → Performance → Virtual Memory.")
                    });
                    continue;
                }

                string ext = f.Extension;

                // Large Docker / WSL virtual disks (.vhdx > 2 GB)
                if (f.Size >= 2 * GB && string.Equals(ext, ".vhdx", StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new InsightItem
                    {
                        Title = L.Get($"WSL / Docker Sanal Diski: {f.Name}", $"WSL / Docker Virtual Disk: {f.Name}"),
                        Description = L.Get(
                            "WSL2 ve Docker sanal diskleri içinden dosya silsen bile otomatik küçülmez, diskte şişmiş kalabilir.",
                            "WSL2 and Docker virtual disks do not shrink automatically after deleting files inside them."),
                        Risk = InsightRisk.Review,
                        SizeBytes = f.Size,
                        PrimaryTarget = node.CreateFileNode(in f),
                        CanDirectDelete = false,
                        SystemTip = L.Get(
                            "İpucu: 'wsl --shutdown' sonrası Optimize-VHD veya diskpart 'compact vdisk' ile boş alanı geri kazanabilirsin.",
                            "Tip: After 'wsl --shutdown', run Optimize-VHD or diskpart 'compact vdisk' to reclaim unused space.")
                    });
                    continue;
                }

                // Large log/dump/tmp files (> 80 MB)
                if (f.Size >= 80 * MB && TrashExtensions.Contains(ext))
                {
                    largeTrashFiles.Add((node, f));
                    continue;
                }

                // Large downloads (> 200 MB installers/archives in Downloads)
                if (isDownloadsHere && f.Size >= 200 * MB && DownloadInstallerExtensions.Contains(ext))
                {
                    largeDownloads.Add((node, f));
                    continue;
                }

                // Large untouched old files (> 500 MB and > 180 days old)
                if (!isSystemHere && f.Size >= 500 * MB && f.LastModifiedTicks > 0)
                {
                    int ageDays = (int)(now - f.LastModified).TotalDays;
                    if (ageDays >= 180)
                    {
                        largeOldFiles.Add((node, f, ageDays));
                    }
                }
            }

            var subDirs = node.SubDirs;
            for (int i = 0; i < subDirs.Count; i++)
            {
                stack.Push((subDirs[i], isDownloadsHere, isSystemHere));
            }
        }

        // 3. Fast Partial-Hash Duplicate Finder (first 64 KB + last 64 KB SHA-256)
        if (!ct.IsCancellationRequested)
        {
            AddDuplicateInsights(dupCandidatesBySize, items, ct);
        }

        // Top 5 large trash files
        foreach (var (dir, file) in largeTrashFiles.OrderByDescending(x => x.File.Size).Take(5))
        {
            items.Add(new InsightItem
            {
                Title = L.Get($"Büyük Geçici / Günlük Dosyası: {file.Name}", $"Large Temp / Log File: {file.Name}"),
                Description = L.Get(
                    $"Genellikle hata dökümü veya eski uygulama günlüğüdür ({file.Extension}). Güvenle temizlenebilir.",
                    $"Usually a crash dump or old application log ({file.Extension}). Safe to delete."),
                Risk = InsightRisk.Safe,
                SizeBytes = file.Size,
                PrimaryTarget = dir.CreateFileNode(in file),
                CanDirectDelete = true
            });
        }

        // Top 6 forgotten downloads
        foreach (var (dir, file) in largeDownloads.OrderByDescending(x => x.File.Size).Take(6))
        {
            int ageDays = file.LastModifiedTicks > 0 ? Math.Max(0, (int)(now - file.LastModified).TotalDays) : 0;
            string ageNoteTr = ageDays > 30 ? $" ({ageDays} gündür bekliyor)" : "";
            string ageNoteEn = ageDays > 30 ? $" (sitting for {ageDays} days)" : "";
            items.Add(new InsightItem
            {
                Title = L.Get($"İndirilenler'de Büyük Dosya: {file.Name}", $"Large File in Downloads: {file.Name}"),
                Description = L.Get(
                    $"Kurulumu tamamlandıysa veya yedeği varsa artık saklaman gerekmeyebilir{ageNoteTr}.",
                    $"If installation is complete or you have a backup, you may no longer need to keep it{ageNoteEn}."),
                Risk = InsightRisk.Review,
                SizeBytes = file.Size,
                PrimaryTarget = dir.CreateFileNode(in file),
                CanDirectDelete = true
            });
        }

        // Top 5 large old files
        foreach (var (dir, file, ageDays) in largeOldFiles.OrderByDescending(x => x.File.Size).Take(5))
        {
            int months = Math.Max(6, ageDays / 30);
            items.Add(new InsightItem
            {
                Title = L.Get($"Uzun Süredir Dokunulmayan: {file.Name}", $"Long-Untouched File: {file.Name}"),
                Description = L.Get(
                    $"Yaklaşık {months} aydır değiştirilmemiş büyük dosya. Hâlâ ihtiyacın olup olmadığını kontrol edebilirsin.",
                    $"Large file unmodified for about {months} months. Check if you still need it."),
                Risk = InsightRisk.Review,
                SizeBytes = file.Size,
                PrimaryTarget = dir.CreateFileNode(in file),
                CanDirectDelete = true
            });
        }

        var sorted = items
            .OrderByDescending(i => i.SizeBytes)
            .Take(40)
            .ToList();

        return BuildReport(root.FullPath, root.Size, sorted);
    }

    public static SmartInsightsReport BuildReport(string rootPath, long totalRootBytes, List<InsightItem> items)
    {
        long safeBytes = items.Where(i => i.Risk == InsightRisk.Safe).Sum(i => i.SizeBytes);
        long cacheBytes = items.Where(i => i.Risk == InsightRisk.Cache).Sum(i => i.SizeBytes);
        long dupBytes = items.Where(i => i.Risk == InsightRisk.Duplicate).Sum(i => i.SizeBytes);
        long reviewBytes = items.Where(i => i.Risk == InsightRisk.Review).Sum(i => i.SizeBytes);
        long totalReclaim = safeBytes + cacheBytes + dupBytes + reviewBytes;

        string summary;
        if (items.Count == 0)
        {
            summary = L.Get(
                $"{rootPath} oldukça temiz görünüyor! Önemli bir gereksiz dosya veya şişmiş önbellek tespit edilmedi.",
                $"{rootPath} looks clean! No significant junk files or bloated caches were detected.");
        }
        else
        {
            double pct = totalRootBytes > 0 ? (double)totalReclaim / totalRootBytes * 100.0 : 0;
            var parts = new List<string>();
            if (safeBytes > 0) parts.Add(L.Get($"{SizeFormatter.FormatAuto(safeBytes)} güvenli", $"{SizeFormatter.FormatAuto(safeBytes)} safe"));
            if (cacheBytes > 0) parts.Add(L.Get($"{SizeFormatter.FormatAuto(cacheBytes)} önbellek", $"{SizeFormatter.FormatAuto(cacheBytes)} cache"));
            if (dupBytes > 0) parts.Add(L.Get($"{SizeFormatter.FormatAuto(dupBytes)} kopya dosya", $"{SizeFormatter.FormatAuto(dupBytes)} duplicates"));
            if (reviewBytes > 0) parts.Add(L.Get($"{SizeFormatter.FormatAuto(reviewBytes)} incelenebilir", $"{SizeFormatter.FormatAuto(reviewBytes)} to review"));

            summary = L.Get(
                $"{rootPath} üzerinde toplam {SizeFormatter.FormatAuto(totalReclaim)} (%{pct:F1}) potansiyel alan: {string.Join(" • ", parts)}.",
                $"Total {SizeFormatter.FormatAuto(totalReclaim)} ({pct:F1}%) reclaimable on {rootPath}: {string.Join(" • ", parts)}.");
        }

        return new SmartInsightsReport
        {
            RootPath = rootPath,
            TotalRootBytes = totalRootBytes,
            SafeBytes = safeBytes,
            CacheBytes = cacheBytes,
            DuplicateBytes = dupBytes,
            ReviewBytes = reviewBytes,
            SummaryText = summary,
            Items = items
        };
    }

    private static void AddDuplicateInsights(
        Dictionary<long, List<(FileSystemNode Dir, FileEntry File)>> buckets,
        List<InsightItem> items,
        CancellationToken ct)
    {
        // Only hash size buckets with 2..12 files (buckets with >12 identical-size 50MB+ files
        // are almost always game/VM/DB fixed-size chunks, not user duplicates).
        // Hard 1200 ms time budget guarantees analysis NEVER hangs on slow HDDs or antivirus scans.
        var multiBuckets = buckets
            .Where(kvp => kvp.Value.Count >= 2 && kvp.Value.Count <= 12)
            .OrderByDescending(kvp => kvp.Key * (kvp.Value.Count - 1))
            .Take(25);

        int duplicatesAdded = 0;
        int filesHashed = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var buf = new byte[131072]; // 64 KB head + 64 KB tail

        foreach (var kvp in multiBuckets)
        {
            if (ct.IsCancellationRequested || duplicatesAdded >= 8 || filesHashed >= 50 || sw.ElapsedMilliseconds >= 1200)
                break;

            var byHash = new Dictionary<string, List<(FileSystemNode Dir, FileEntry File, string FullPath)>>();

            foreach (var (dir, file) in kvp.Value)
            {
                if (ct.IsCancellationRequested || filesHashed >= 50 || sw.ElapsedMilliseconds >= 1200)
                    return;

                filesHashed++;
                string fullPath = Path.Combine(dir.FullPath, file.Name);
                string? hash = ComputeFastPartialHash(fullPath, file.Size, buf);
                if (hash == null) continue;

                if (!byHash.TryGetValue(hash, out var list))
                {
                    list = new List<(FileSystemNode, FileEntry, string)>(2);
                    byHash[hash] = list;
                }
                list.Add((dir, file, fullPath));
            }

            foreach (var group in byHash.Values)
            {
                if (group.Count < 2) continue;
                // Keep oldest/shortest-path as "original", flag newer/deeper copy as removable duplicate
                var ordered = group.OrderBy(g => g.FullPath.Length).ThenBy(g => g.File.LastModifiedTicks).ToList();
                var original = ordered[0];
                var duplicate = ordered[1];

                items.Add(new InsightItem
                {
                    Title = L.Get($"Tekrar Eden Kopya Dosya: {duplicate.File.Name}", $"Duplicate File: {duplicate.File.Name}"),
                    Description = L.Get(
                        $"Birebir aynı kopyası zaten şurada var: {original.Dir.FullPath} (Toplam {group.Count} kopya bulundu).",
                        $"An identical copy already exists in: {original.Dir.FullPath} ({group.Count} copies found)."),
                    Risk = InsightRisk.Duplicate,
                    SizeBytes = duplicate.File.Size,
                    PrimaryTarget = duplicate.Dir.CreateFileNode(in duplicate.File),
                    CanDirectDelete = true
                });
                duplicatesAdded++;
                if (duplicatesAdded >= 8) break;
            }
        }
    }

    private const FileAttributes CloudPlaceholderMask =
        FileAttributes.Offline |
        FileAttributes.ReparsePoint |
        (FileAttributes)0x00040000 | // FILE_ATTRIBUTE_RECALL_ON_OPEN
        (FileAttributes)0x00400000;  // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS

    private static string? ComputeFastPartialHash(string path, long fileSize, byte[] buf)
    {
        try
        {
            // Never open OneDrive / iCloud / cloud-placeholder files (would trigger network download stall)
            var attrs = File.GetAttributes(path);
            if ((attrs & CloudPlaceholderMask) != 0)
            {
                return null;
            }

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
            int headRead = fs.Read(buf, 0, 65536);
            int totalRead = headRead;

            if (fileSize > 65536)
            {
                fs.Seek(Math.Max(0, fileSize - 65536), SeekOrigin.Begin);
                int tailRead = fs.Read(buf, headRead, 65536);
                totalRead += tailRead;
            }

            Span<byte> hash = stackalloc byte[32];
            SHA256.HashData(buf.AsSpan(0, totalRead), hash);
            return Convert.ToHexString(hash);
        }
        catch
        {
            return null;
        }
    }

    private static bool TryClassifyDirectory(FileSystemNode node, DateTime now, out InsightItem? insight)
    {
        insight = null;
        string name = node.Name;
        string parentName = node.Parent?.Name ?? string.Empty;

        // Recycle Bin
        if (string.Equals(name, "$Recycle.Bin", StringComparison.OrdinalIgnoreCase) && node.Size >= 20 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get("Geri Dönüşüm Kutusu ($Recycle.Bin)", "Recycle Bin ($Recycle.Bin)"),
                Description = L.Get(
                    "Daha önce sildiğin ama hâlâ diskte yer kaplayan dosyalar. Geri Dönüşüm Kutusu'nu boşaltarak hemen açabilirsin.",
                    "Previously deleted files still taking up disk space. Empty the Recycle Bin to reclaim it immediately."),
                Risk = InsightRisk.Safe,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = false,
                SystemTip = L.Get(
                    "İpucu: Masaüstündeki Geri Dönüşüm Kutusu'na sağ tıklayıp 'Geri Dönüşüm Kutusu'nu Boşalt' seçebilirsin.",
                    "Tip: Right-click the Recycle Bin on your desktop and select 'Empty Recycle Bin'.")
            };
            return true;
        }

        // Windows.old & Upgrade Leftovers ($WINDOWS.~BT / $WINDOWS.~WS)
        if ((string.Equals(name, "Windows.old", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "$WINDOWS.~BT", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "$WINDOWS.~WS", StringComparison.OrdinalIgnoreCase)) && node.Size >= 200 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get($"Eski Windows Güncelleme Artığı ({name})", $"Old Windows Upgrade Leftover ({name})"),
                Description = L.Get(
                    "Önceki Windows yükseltmesinden kalan yedek/kurulum dosyaları. Sistem sorunsuzsa Disk Temizleme ile kaldırılabilir.",
                    "Backup/setup files from a previous Windows upgrade. Can be removed via Disk Cleanup if your system is stable."),
                Risk = InsightRisk.Cache,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = false,
                SystemTip = L.Get(
                    "İpucu: Windows Ayarlar → Sistem → Depolama → Geçici Dosyalar ekranından güvenle temizlenebilir.",
                    "Tip: Safely clean under Windows Settings → System → Storage → Temporary Files.")
            };
            return true;
        }

        // WinSxS Component Store (info tip when > 8 GB)
        if (string.Equals(name, "WinSxS", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(parentName, "Windows", StringComparison.OrdinalIgnoreCase) &&
            node.Size >= 8 * GB)
        {
            insight = new InsightItem
            {
                Title = L.Get("Windows Bileşen Deposu (WinSxS)", "Windows Component Store (WinSxS)"),
                Description = L.Get(
                    "Eski Windows güncelleme bileşenleri birikmiş olabilir. Bu klasör elle silinmemelidir.",
                    "Old Windows update components may have accumulated. Do not delete this folder manually."),
                Risk = InsightRisk.Review,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = false,
                SystemTip = L.Get(
                    "İpucu: Yönetici PowerShell'de 'dism /online /cleanup-image /startcomponentcleanup' ile birkaç GB açabilirsin.",
                    "Tip: Run 'dism /online /cleanup-image /startcomponentcleanup' in an elevated PowerShell to reclaim several GB.")
            };
            return true;
        }

        // GPU Driver Installer Leftovers (C:\NVIDIA, C:\AMD, C:\Intel, NVIDIA Downloader)
        if (node.Parent?.Parent == null &&
            (string.Equals(name, "NVIDIA", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "AMD", StringComparison.OrdinalIgnoreCase)) &&
            node.Size >= 150 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get($"Ekran Kartı Sürücü Kurulum Artığı ({name})", $"GPU Driver Installer Leftovers ({name})"),
                Description = L.Get(
                    "Sürücü kurulumu sırasında çıkarılan eski kurulum paketleri. Sürücü kurulduktan sonra güvenle silinebilir.",
                    "Extracted setup packages left over from GPU driver installations. Safe to remove after installation."),
                Risk = InsightRisk.Safe,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Windows Delivery Optimization Cache (P2P Update Cache)
        if (string.Equals(name, "Cache", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(parentName, "DeliveryOptimization", StringComparison.OrdinalIgnoreCase) &&
            node.Size >= 50 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get("Windows Teslim İyileştirme Önbelleği", "Windows Delivery Optimization Cache"),
                Description = L.Get(
                    "Windows Update P2P dağıtım önbelleği. Güvenle temizlenebilir.",
                    "Windows Update P2P delivery cache. Safe to clean."),
                Risk = InsightRisk.Safe,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Windows Update Download cache
        if (string.Equals(name, "Download", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(parentName, "SoftwareDistribution", StringComparison.OrdinalIgnoreCase) &&
            node.Size >= 50 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get("Windows Update İndirme Önbelleği", "Windows Update Download Cache"),
                Description = L.Get(
                    "Kurulmuş Windows güncellemelerinden geriye kalan kurulum paketleri. Güvenle temizlenebilir.",
                    "Leftover installation packages from installed Windows updates. Safe to clean."),
                Risk = InsightRisk.Safe,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Steam / Game Store Caches
        if ((string.Equals(name, "shadercache", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "downloading", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "depotcache", StringComparison.OrdinalIgnoreCase)) &&
            (string.Equals(parentName, "steamapps", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(parentName, "Steam", StringComparison.OrdinalIgnoreCase)) &&
            node.Size >= 80 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get($"Steam Önbelleği (Steam\\{name})", $"Steam Cache (Steam\\{name})"),
                Description = L.Get(
                    "Yarım kalan oyun indirmeleri veya derlenmiş shader önbelleği. Temizlenirse oyun açılışında yeniden oluşturulur.",
                    "Incomplete game downloads or compiled shader cache. Rebuilt automatically when games launch."),
                Risk = InsightRisk.Cache,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Browser / Discord / Spotify / Electron App Caches
        if ((string.Equals(name, "Cache", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "Cache_Data", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "Service Worker", StringComparison.OrdinalIgnoreCase)) &&
            node.Size >= 100 * MB)
        {
            string appHint = !string.IsNullOrEmpty(parentName) ? $" ({parentName})" : "";
            insight = new InsightItem
            {
                Title = L.Get($"Uygulama / Tarayıcı Önbelleği{appHint}", $"App / Browser Cache{appHint}"),
                Description = L.Get(
                    "Tarayıcı veya masaüstü uygulaması (Chrome/Edge/Discord/Spotify vb.) önbelleği. Güvenle temizlenebilir.",
                    "Cache for a browser or desktop app (Chrome/Edge/Discord/Spotify, etc.). Safe to clean."),
                Risk = InsightRisk.Safe,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Safe Temp & GPU Shader Caches
        if (SafeTempDirNames.Contains(name) && node.Size >= 30 * MB)
        {
            bool isShader = name.Contains("Cache", StringComparison.OrdinalIgnoreCase);
            insight = new InsightItem
            {
                Title = isShader
                    ? L.Get($"Grafik / Uygulama Önbelleği ({name})", $"Graphics / App Cache ({name})")
                    : L.Get($"Geçici Dosyalar ({name})", $"Temporary Files ({name})"),
                Description = isShader
                    ? L.Get(
                        "GPU sürücüsü veya uygulamanın biriktirdiği önbellek. Silinirse gerektiğinde otomatik yeniden oluşur.",
                        "Cache built up by GPU drivers or apps. Automatically regenerated when needed.")
                    : L.Get(
                        "Uygulamaların bıraktığı geçici dosyalar ve hata dökümleri. Güvenle temizlenebilir.",
                        "Temporary files and crash dumps left behind by applications. Safe to clean."),
                Risk = InsightRisk.Safe,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Never flag an entire Rust target/ folder (even if compiled months ago),
        // so the latest compiled binaries (target\release\*.exe, target\debug\*.exe) are always preserved.
        // Instead, let traversal descend and flag only intermediate/old build folders below.
        if (IsRustTargetDirectory(node))
        {
            return false;
        }

        // Rust intermediate/old build artifacts (preserves target\release\*.exe & target\debug\*.exe regardless of age)
        if (node.Size >= 50 * MB &&
            (string.Equals(name, "incremental", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "deps", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "build", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, ".fingerprint", StringComparison.OrdinalIgnoreCase)) &&
            TryFindAncestorRustTarget(node, out var rustTarget))
        {
            string projectName = rustTarget?.Parent?.Name ?? string.Empty;
            string projectHint = !string.IsNullOrEmpty(projectName) ? $" ({projectName})" : "";
            string profileLabel = !string.IsNullOrEmpty(parentName) ? $"{parentName}\\{name}" : name;

            insight = new InsightItem
            {
                Title = L.Get($"Rust Eski / Ara Derleme Artığı: {profileLabel}{projectHint}", $"Rust Old / Intermediate Build: {profileLabel}{projectHint}"),
                Description = L.Get(
                    $"Son derlenen .exe çıktısına dokunmadan yalnızca eski/ara derleme dosyalarını ({node.FileCount:N0} dosya) temizler.",
                    $"Cleans only old/intermediate build files ({node.FileCount:N0} files) while keeping your latest compiled binaries intact."),
                Risk = InsightRisk.Cache,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Rust .cargo\registry & .cargo\git caches (never flag .cargo\bin)
        if ((string.Equals(name, "registry", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "git", StringComparison.OrdinalIgnoreCase)) &&
            string.Equals(parentName, ".cargo", StringComparison.OrdinalIgnoreCase) &&
            node.Size >= 80 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get($"Rust Cargo Önbelleği (.cargo\\{name})", $"Rust Cargo Cache (.cargo\\{name})"),
                Description = L.Get(
                    "İndirilmiş crate kaynakları ve paket önbelleği (.cargo\\bin korunur). Gerektiğinde Cargo otomatik indirir.",
                    "Downloaded crate sources and package cache (.cargo\\bin is preserved). Cargo re-downloads as needed."),
                Risk = InsightRisk.Cache,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Rustup temporary downloads / leftover installers
        if ((string.Equals(name, "downloads", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "tmp", StringComparison.OrdinalIgnoreCase)) &&
            string.Equals(parentName, ".rustup", StringComparison.OrdinalIgnoreCase) &&
            node.Size >= 50 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get($"Rustup Geçici İndirmeler (.rustup\\{name})", $"Rustup Temp Downloads (.rustup\\{name})"),
                Description = L.Get(
                    "Rustup araç zinciri kurulumlarından kalan geçici indirme dosyaları. Güvenle temizlenebilir.",
                    "Temporary download files left over from rustup toolchain installations. Safe to clean."),
                Risk = InsightRisk.Safe,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // Developer & Package Caches
        if (DevCacheDirNames.Contains(name) && node.Size >= 100 * MB)
        {
            int ageDays = node.LastModified != DateTime.MinValue ? Math.Max(0, (int)(now - node.LastModified).TotalDays) : 0;
            string parentHint = !string.IsNullOrEmpty(parentName) ? $" ({parentName})" : "";
            string ageHintTr = ageDays >= 30 ? $" • {ageDays} gündür dokunulmamış" : "";
            string ageHintEn = ageDays >= 30 ? $" • untouched for {ageDays} days" : "";

            insight = new InsightItem
            {
                Title = L.Get($"Geliştirici Klasörü: {name}{parentHint}", $"Developer Folder: {name}{parentHint}"),
                Description = L.Get(
                    $"Paket veya derleme önbelleği ({node.FileCount:N0} dosya{ageHintTr}). Paket yöneticisiyle kolayca geri yüklenebilir.",
                    $"Package or build cache ({node.FileCount:N0} files{ageHintEn}). Can be easily restored via package manager."),
                Risk = InsightRisk.Cache,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        // vcpkg downloads / buildtrees
        if ((string.Equals(name, "buildtrees", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(name, "downloads", StringComparison.OrdinalIgnoreCase)) &&
            string.Equals(parentName, "vcpkg", StringComparison.OrdinalIgnoreCase) &&
            node.Size >= 150 * MB)
        {
            insight = new InsightItem
            {
                Title = L.Get($"vcpkg Derleme Önbelleği (vcpkg\\{name})", $"vcpkg Build Cache (vcpkg\\{name})"),
                Description = L.Get(
                    "vcpkg paket kurulumlarından kalan ara derleme veya indirme dosyaları. Kurulum sonrası güvenle temizlenebilir.",
                    "Intermediate build or download files from vcpkg installations. Safe to clean after installing."),
                Risk = InsightRisk.Cache,
                SizeBytes = node.Size,
                PrimaryTarget = node,
                CanDirectDelete = true
            };
            return true;
        }

        return false;
    }

    private static bool IsRustTargetDirectory(FileSystemNode node)
    {
        if (!node.IsDirectory) return false;
        string name = node.Name;
        bool nameMatches = string.Equals(name, "target", StringComparison.OrdinalIgnoreCase) ||
                           name.StartsWith("target-", StringComparison.OrdinalIgnoreCase) ||
                           name.StartsWith("target_", StringComparison.OrdinalIgnoreCase);
        if (!nameMatches) return false;
        return HasDirectFile(node.Parent, "Cargo.toml") || HasDirectFile(node, ".rustc_info.json");
    }

    private static bool TryFindAncestorRustTarget(FileSystemNode node, out FileSystemNode? rustTarget)
    {
        var cur = node.Parent;
        for (int depth = 0; depth < 3 && cur != null; depth++)
        {
            if (IsRustTargetDirectory(cur))
            {
                rustTarget = cur;
                return true;
            }
            cur = cur.Parent;
        }
        rustTarget = null;
        return false;
    }

    private static bool HasDirectFile(FileSystemNode? dir, string fileName)
    {
        if (dir == null || !dir.IsDirectory) return false;
        var files = dir.Files;
        for (int i = 0; i < files.Length; i++)
        {
            if (string.Equals(files[i].Name, fileName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
