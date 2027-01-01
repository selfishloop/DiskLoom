using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace DiskLoom.Services;

public enum BenchmarkProfileId
{
    Seq1MQ8T1 = 0,
    Seq1MQ1T1 = 1,
    Rnd4KQ32T1 = 2,
    Rnd4KQ1T1 = 3
}

public sealed class BenchmarkPhaseResult
{
    public BenchmarkProfileId Profile { get; init; }
    public bool IsWrite { get; init; }
    public double MBPerSec { get; init; }
    public double Iops { get; init; }
}

public sealed class BenchmarkProgress
{
    public BenchmarkProfileId ActiveProfile { get; init; }
    public bool IsWrite { get; init; }
    public string StatusText { get; init; } = string.Empty;
    public double OverallPercent { get; init; }
    public BenchmarkPhaseResult? CompletedPhase { get; init; }
}

/// <summary>
/// Wraps a 4 KB sector-aligned unmanaged allocation as a Memory&lt;byte&gt; for Win32 FILE_FLAG_NO_BUFFERING I/O.
/// </summary>
internal sealed unsafe class AlignedMemoryManager : MemoryManager<byte>
{
    private void* _ptr;
    private readonly int _length;

    public AlignedMemoryManager(int length, nuint alignment = 4096)
    {
        _length = length;
        _ptr = NativeMemory.AlignedAlloc((nuint)length, alignment);
    }

    public override Span<byte> GetSpan() => new(_ptr, _length);

    public override MemoryHandle Pin(int elementIndex = 0)
    {
        return new MemoryHandle((byte*)_ptr + elementIndex);
    }

    public override void Unpin() { }

    protected override void Dispose(bool disposing)
    {
        if (_ptr != null)
        {
            NativeMemory.AlignedFree(_ptr);
            _ptr = null;
        }
    }
}

/// <summary>
/// CrystalDiskMark-grade unbuffered Windows disk benchmark engine.
/// Uses FILE_FLAG_NO_BUFFERING | FILE_FLAG_WRITE_THROUGH | FILE_FLAG_OVERLAPPED (IOCP)
/// with 4 KB sector-aligned random buffers to bypass Windows RAM file cache completely.
/// </summary>
public sealed class DiskBenchmarkEngine
{
    private const FileOptions FileFlagNoBuffering = (FileOptions)0x20000000;
    private const int SeqBlockSize = 1024 * 1024; // 1 MB
    private const int RndBlockSize = 4096;        // 4 KB

    public static string ResolveTempFilePath(string driveRoot)
    {
        string root = driveRoot.EndsWith('\\') ? driveRoot : driveRoot + "\\";
        string tempDir = Path.GetTempPath();
        string? tempRoot = Path.GetPathRoot(tempDir);

        // If benchmarking the system drive (usually C:\), use user's Temp folder (always writable without Admin)
        if (!string.IsNullOrEmpty(tempRoot) &&
            string.Equals(root, tempRoot, StringComparison.OrdinalIgnoreCase))
        {
            return Path.Combine(tempDir, $".diskloom_bench_{Environment.ProcessId}.tmp");
        }

        // For other drives (D:\, E:\, USB), create a hidden temp file at drive root
        return Path.Combine(root, $".diskloom_bench_{Environment.ProcessId}.tmp");
    }

    public async Task RunFullBenchmarkAsync(
        string driveRoot,
        int testSizeMB,
        int passCount,
        IProgress<BenchmarkProgress> progress,
        CancellationToken ct)
    {
        passCount = Math.Clamp(passCount, 1, 5);
        long testSizeBytes = (long)testSizeMB * 1024L * 1024L;
        // Ensure multiple of 1 MB
        testSizeBytes = (testSizeBytes / SeqBlockSize) * SeqBlockSize;

        // Verify enough free space (+128 MB safety margin)
        var di = new DriveInfo(driveRoot);
        if (!di.IsReady)
            throw new IOException(L.Get("Seçili sürücü hazır değil.", "Selected drive is not ready."));
        if (di.AvailableFreeSpace < testSizeBytes + (128L * 1024 * 1024))
            throw new IOException(L.Get(
                $"Yetersiz boş alan. En az {testSizeMB + 128} MB boş alan gerekiyor.",
                $"Insufficient free space. At least {testSizeMB + 128} MB free space is required."));

        string tempFile = ResolveTempFilePath(driveRoot);
        var openFlags = FileFlagNoBuffering | FileOptions.WriteThrough | FileOptions.Asynchronous;

        try
        {
            // Step 0: Prepare uncompressible random test file
            progress.Report(new BenchmarkProgress
            {
                ActiveProfile = BenchmarkProfileId.Seq1MQ8T1,
                IsWrite = false,
                StatusText = L.Get($"Test dosyası hazırlanıyor ({FormatSizeLabel(testSizeMB)})...", $"Preparing test file ({FormatSizeLabel(testSizeMB)})..."),
                OverallPercent = 2
            });

            using (var prepHandle = File.OpenHandle(tempFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None, openFlags, testSizeBytes))
            {
                try { File.SetAttributes(tempFile, FileAttributes.Hidden | FileAttributes.Temporary); } catch { }
                await PopulateRandomFileAsync(prepHandle, testSizeBytes, ct);
            }

            // 8 phases total (4 profiles × Read & Write)
            var phases = new (BenchmarkProfileId Id, string Label, bool IsWrite, bool IsRandom, int BlockSize, int QueueDepth)[]
            {
                (BenchmarkProfileId.Seq1MQ8T1,  "SEQ1M Q8T1",  false, false, SeqBlockSize, 8),
                (BenchmarkProfileId.Seq1MQ8T1,  "SEQ1M Q8T1",  true,  false, SeqBlockSize, 8),
                (BenchmarkProfileId.Seq1MQ1T1,  "SEQ1M Q1T1",  false, false, SeqBlockSize, 1),
                (BenchmarkProfileId.Seq1MQ1T1,  "SEQ1M Q1T1",  true,  false, SeqBlockSize, 1),
                (BenchmarkProfileId.Rnd4KQ32T1, "RND4K Q32T1", false, true,  RndBlockSize, 32),
                (BenchmarkProfileId.Rnd4KQ32T1, "RND4K Q32T1", true,  true,  RndBlockSize, 32),
                (BenchmarkProfileId.Rnd4KQ1T1,  "RND4K Q1T1",  false, true,  RndBlockSize, 1),
                (BenchmarkProfileId.Rnd4KQ1T1,  "RND4K Q1T1",  true,  true,  RndBlockSize, 1),
            };

            int totalSteps = phases.Length * passCount;
            int stepDone = 0;

            for (int p = 0; p < phases.Length; p++)
            {
                ct.ThrowIfCancellationRequested();
                var ph = phases[p];
                string opName = ph.IsWrite ? L.Get("Yazma", "Write") : L.Get("Okuma", "Read");

                BenchmarkPhaseResult? bestResult = null;

                for (int pass = 1; pass <= passCount; pass++)
                {
                    ct.ThrowIfCancellationRequested();
                    string passTag = passCount > 1 ? $" [{pass}/{passCount}]" : "";

                    progress.Report(new BenchmarkProgress
                    {
                        ActiveProfile = ph.Id,
                        IsWrite = ph.IsWrite,
                        StatusText = $"{ph.Label} — {opName}{passTag}...",
                        OverallPercent = 5.0 + (stepDone * 95.0 / totalSteps)
                    });

                    BenchmarkPhaseResult result;
                    using (var handle = File.OpenHandle(tempFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None, openFlags))
                    {
                        result = ph.IsRandom
                            ? await RunRandomPhaseAsync(handle, testSizeBytes, ph.Id, ph.IsWrite, ph.BlockSize, ph.QueueDepth, durationMs: 2600, ct)
                            : await RunSequentialPhaseAsync(handle, testSizeBytes, ph.Id, ph.IsWrite, ph.BlockSize, ph.QueueDepth, ct);
                    }

                    // CrystalDiskMark takes the peak score across passes
                    if (bestResult == null || result.MBPerSec > bestResult.MBPerSec)
                    {
                        bestResult = result;
                    }

                    stepDone++;
                    progress.Report(new BenchmarkProgress
                    {
                        ActiveProfile = ph.Id,
                        IsWrite = ph.IsWrite,
                        StatusText = $"{ph.Label} {opName}{passTag}: {bestResult.MBPerSec:F1} MB/s",
                        OverallPercent = 5.0 + (stepDone * 95.0 / totalSteps),
                        CompletedPhase = bestResult
                    });
                }
            }
        }
        finally
        {
            // Always clean up temporary benchmark file immediately
            try
            {
                if (File.Exists(tempFile))
                {
                    File.SetAttributes(tempFile, FileAttributes.Normal);
                    File.Delete(tempFile);
                }
            }
            catch
            {
                // Ignore cleanup failure if locked externally
            }
        }
    }

    public static string FormatSizeLabel(int sizeMB)
    {
        return sizeMB >= 1024 ? $"{sizeMB / 1024} GB" : $"{sizeMB} MB";
    }

    private static async Task PopulateRandomFileAsync(SafeFileHandle handle, long totalBytes, CancellationToken ct)
    {
        const int qDepth = 4;
        var managers = new AlignedMemoryManager[qDepth];
        try
        {
            for (int i = 0; i < qDepth; i++)
            {
                managers[i] = new AlignedMemoryManager(SeqBlockSize);
                RandomNumberGenerator.Fill(managers[i].GetSpan());
            }

            long totalBlocks = totalBytes / SeqBlockSize;
            long nextBlock = 0;

            var workers = new Task[qDepth];
            for (int w = 0; w < qDepth; w++)
            {
                var mem = managers[w].Memory;
                workers[w] = Task.Run(async () =>
                {
                    while (!ct.IsCancellationRequested)
                    {
                        long idx = Interlocked.Increment(ref nextBlock) - 1;
                        if (idx >= totalBlocks) break;
                        await RandomAccess.WriteAsync(handle, mem, idx * SeqBlockSize, ct).ConfigureAwait(false);
                    }
                }, ct);
            }

            await Task.WhenAll(workers).ConfigureAwait(false);
        }
        finally
        {
            for (int i = 0; i < qDepth; i++) ((IDisposable?)managers[i])?.Dispose();
        }
    }

    private static async Task<BenchmarkPhaseResult> RunSequentialPhaseAsync(
        SafeFileHandle handle,
        long totalBytes,
        BenchmarkProfileId profile,
        bool isWrite,
        int blockSize,
        int queueDepth,
        CancellationToken ct)
    {
        var managers = new AlignedMemoryManager[queueDepth];
        try
        {
            for (int i = 0; i < queueDepth; i++)
            {
                managers[i] = new AlignedMemoryManager(blockSize);
                if (isWrite)
                {
                    RandomNumberGenerator.Fill(managers[i].GetSpan());
                }
            }

            long totalBlocks = totalBytes / blockSize;
            long nextBlock = 0;
            long bytesTransferred = 0;
            long ioOps = 0;

            var sw = Stopwatch.StartNew();
            var workers = new Task[queueDepth];

            for (int w = 0; w < queueDepth; w++)
            {
                var mem = managers[w].Memory;
                workers[w] = Task.Run(async () =>
                {
                    long localBytes = 0;
                    long localOps = 0;
                    while (!ct.IsCancellationRequested)
                    {
                        long idx = Interlocked.Increment(ref nextBlock) - 1;
                        if (idx >= totalBlocks) break;
                        long offset = idx * blockSize;

                        if (isWrite)
                        {
                            await RandomAccess.WriteAsync(handle, mem, offset, ct).ConfigureAwait(false);
                            localBytes += blockSize;
                        }
                        else
                        {
                            int read = await RandomAccess.ReadAsync(handle, mem, offset, ct).ConfigureAwait(false);
                            localBytes += read;
                        }
                        localOps++;
                    }
                    Interlocked.Add(ref bytesTransferred, localBytes);
                    Interlocked.Add(ref ioOps, localOps);
                }, ct);
            }

            await Task.WhenAll(workers).ConfigureAwait(false);
            sw.Stop();

            double sec = Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkPhaseResult
            {
                Profile = profile,
                IsWrite = isWrite,
                MBPerSec = (bytesTransferred / (1024.0 * 1024.0)) / sec,
                Iops = ioOps / sec
            };
        }
        finally
        {
            for (int i = 0; i < queueDepth; i++) ((IDisposable?)managers[i])?.Dispose();
        }
    }

    private static async Task<BenchmarkPhaseResult> RunRandomPhaseAsync(
        SafeFileHandle handle,
        long totalBytes,
        BenchmarkProfileId profile,
        bool isWrite,
        int blockSize,
        int queueDepth,
        int durationMs,
        CancellationToken ct)
    {
        var managers = new AlignedMemoryManager[queueDepth];
        try
        {
            for (int i = 0; i < queueDepth; i++)
            {
                managers[i] = new AlignedMemoryManager(blockSize);
                if (isWrite)
                {
                    RandomNumberGenerator.Fill(managers[i].GetSpan());
                }
            }

            long totalBlocks = Math.Max(1, totalBytes / blockSize);
            long bytesTransferred = 0;
            long ioOps = 0;

            var sw = Stopwatch.StartNew();
            var workers = new Task[queueDepth];

            for (int w = 0; w < queueDepth; w++)
            {
                var mem = managers[w].Memory;
                int seed = Environment.TickCount ^ (w * 7919);
                workers[w] = Task.Run(async () =>
                {
                    var rng = new Random(seed);
                    long localBytes = 0;
                    long localOps = 0;

                    while (!ct.IsCancellationRequested && sw.ElapsedMilliseconds < durationMs)
                    {
                        long blockIdx = rng.NextInt64(0, totalBlocks);
                        long offset = blockIdx * blockSize;

                        if (isWrite)
                        {
                            await RandomAccess.WriteAsync(handle, mem, offset, ct).ConfigureAwait(false);
                            localBytes += blockSize;
                        }
                        else
                        {
                            int read = await RandomAccess.ReadAsync(handle, mem, offset, ct).ConfigureAwait(false);
                            localBytes += read;
                        }
                        localOps++;
                    }

                    Interlocked.Add(ref bytesTransferred, localBytes);
                    Interlocked.Add(ref ioOps, localOps);
                }, ct);
            }

            await Task.WhenAll(workers).ConfigureAwait(false);
            sw.Stop();

            double sec = Math.Max(0.001, sw.Elapsed.TotalSeconds);
            return new BenchmarkPhaseResult
            {
                Profile = profile,
                IsWrite = isWrite,
                MBPerSec = (bytesTransferred / (1024.0 * 1024.0)) / sec,
                Iops = ioOps / sec
            };
        }
        finally
        {
            for (int i = 0; i < queueDepth; i++) ((IDisposable?)managers[i])?.Dispose();
        }
    }
}
