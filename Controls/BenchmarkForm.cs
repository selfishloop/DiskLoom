using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

/// <summary>
/// Sleek Windows 11 Fluent dropdown selector button (replaces legacy WinForms ComboBox).
/// </summary>
internal sealed class FluentDropdownButton : Control
{
    private readonly ContextMenuStrip _menu = new() { ShowImageMargin = false };
    private ThemePalette _theme = ThemePalette.Dark;
    private bool _hovered;
    private bool _pressed;

    public FluentDropdownButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Font = new Font("Segoe UI Semibold", 8.8F);
        Cursor = Cursors.Hand;
        Size = new Size(160, 32);
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        _menu.Renderer = new ModernMenuRenderer(theme);
        Invalidate();
    }

    public void SetMenuItems(IEnumerable<(string Label, Action OnSelect)> items)
    {
        _menu.Items.Clear();
        foreach (var (label, onSelect) in items)
        {
            _menu.Items.Add(new ToolStripMenuItem(label, null, (_, _) => onSelect()));
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled) { _hovered = false; _pressed = false; }
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (Enabled) { _hovered = true; Invalidate(); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hovered = false; _pressed = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled)
        {
            _pressed = true;
            Invalidate();
            _menu.Show(this, new Point(0, Height + 3));
            _pressed = false;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (var pbg = new SolidBrush(Parent?.BackColor ?? _theme.WindowBg))
        {
            g.FillRectangle(pbg, ClientRectangle);
        }

        Color bg = !Enabled
            ? _theme.ElevatedBg
            : (_pressed ? _theme.SelectedBg : (_hovered ? _theme.HoverBg : _theme.CardBg));
        Color border = !Enabled
            ? _theme.SubtleDivider
            : (_hovered ? Color.FromArgb(145, _theme.Accent) : _theme.Border);
        Color fg = Enabled ? _theme.TextPrimary : Color.FromArgb(100, _theme.TextSecondary);

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = DwmHelper.CreateRoundedRect(rect, 7);
        using (var fill = new SolidBrush(bg)) g.FillPath(fill, path);
        using (var pen = new Pen(border, 1f)) g.DrawPath(pen, path);

        // Fluent top specular highlight
        if (Enabled && Width > 18)
        {
            using var sheen = new Pen(Color.FromArgb(_theme.IsDark ? 30 : 120, Color.White), 1f);
            g.DrawLine(sheen, 7, 1, Width - 8, 1);
        }

        // Text with clean ellipsis
        var textRect = new Rectangle(10, 0, Math.Max(20, Width - 30), Height);
        TextRenderer.DrawText(g, Text, Font, textRect, fg,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        // Crisp vector downward chevron
        float cx = Width - 14f;
        float cy = Height / 2f - 1.5f;
        using var chevPen = new Pen(Enabled ? _theme.TextSecondary : fg, 1.45f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        };
        g.DrawLines(chevPen, new[]
        {
            new PointF(cx - 3.5f, cy),
            new PointF(cx, cy + 3.5f),
            new PointF(cx + 3.5f, cy)
        });
    }
}

public sealed class BenchmarkForm : Form
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private sealed class DriveEntry
    {
        public string Root { get; init; } = string.Empty;
        public string Display { get; init; } = string.Empty;
    }

    private sealed class RowState
    {
        public BenchmarkProfileId Id { get; init; }
        public string Code { get; init; } = string.Empty;
        public string SubTitle { get; init; } = string.Empty;
        public double? ReadMBs { get; set; }
        public double? ReadIops { get; set; }
        public double? WriteMBs { get; set; }
        public double? WriteIops { get; set; }
    }

    private static readonly int[] SizeOptionsMB = { 256, 512, 1024, 2048, 4096, 8192 };
    private static readonly int[] PassOptions = { 1, 3, 5 };

    private readonly ThemePalette _theme;
    private readonly DiskBenchmarkEngine _engine = new();
    private CancellationTokenSource? _cts;
    private bool _isRunning;
    private BenchmarkProfileId? _activeProfile;
    private bool _activeIsWrite;
    private double _overallPercent;
    private string _statusMessage;

    private readonly List<DriveEntry> _drives = new();
    private DriveEntry? _selectedDrive;
    private int _selectedSizeMB = 1024; // CrystalDiskMark standard 1 GB default
    private int _selectedPasses = 3;    // 3 passes default

    private readonly Panel _titleBar = new();
    private readonly Label _lblTitle = new();
    private readonly WindowCaptionButton _btnClose = new() { Kind = CaptionButtonKind.Close };

    private readonly Panel _controlBar = new();
    private readonly FluentDropdownButton _ddDrive = new();
    private readonly FluentDropdownButton _ddSize = new();
    private readonly FluentDropdownButton _ddPasses = new();
    private readonly ModernButton _btnStartStop = new();
    private readonly ModernButton _btnCopy = new();

    private readonly Panel _canvas = new();
    private readonly RowState[] _rows;

    public BenchmarkForm(ThemePalette theme, string? initialDrivePath)
    {
        _theme = theme;
        _statusMessage = L.Get(
            "Hazır • Windows RAM önbelleğini atlayan doğrudan (NO_BUFFERING) gerçek disk testi",
            "Ready • Direct unbuffered (NO_BUFFERING) hardware speed benchmark");

        _rows = new[]
        {
            new RowState
            {
                Id = BenchmarkProfileId.Seq1MQ8T1,
                Code = "SEQ1M Q8T1",
                SubTitle = L.Get("Sıralı 1 MB • Kuyruk 8\nBüyük dosya tepe hızı", "Sequential 1 MB • Queue 8\nPeak large-file throughput")
            },
            new RowState
            {
                Id = BenchmarkProfileId.Seq1MQ1T1,
                Code = "SEQ1M Q1T1",
                SubTitle = L.Get("Sıralı 1 MB • Tek Kuyruk\nTek iş parçacıklı akış", "Sequential 1 MB • Queue 1\nSingle-threaded stream")
            },
            new RowState
            {
                Id = BenchmarkProfileId.Rnd4KQ32T1,
                Code = "RND4K Q32T1",
                SubTitle = L.Get("Rastgele 4 KB • Kuyruk 32\nAğır çoklu görev IOPS", "Random 4 KB • Queue 32\nHeavy multitasking IOPS")
            },
            new RowState
            {
                Id = BenchmarkProfileId.Rnd4KQ1T1,
                Code = "RND4K Q1T1",
                SubTitle = L.Get("Rastgele 4 KB • Tek Kuyruk\nSistem ve uygulama açılışı", "Random 4 KB • Queue 1\nOS & app responsiveness")
            }
        };

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 610);
        MinimumSize = new Size(720, 560);
        BackColor = _theme.WindowBg;
        ForeColor = _theme.TextPrimary;
        Font = new Font("Segoe UI", 9F);
        DoubleBuffered = true;
        ShowInTaskbar = false;
        Padding = new Padding(1);

        BuildLayout(initialDrivePath);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DwmHelper.ApplyWindows11Chrome(Handle, _theme, useAcrylic: true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(_theme.Border, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (_isRunning) _cts?.Cancel();
            else Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _cts?.Cancel();
        base.OnFormClosing(e);
    }

    private void StartDrag(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
    }

    private void BuildLayout(string? initialDrivePath)
    {
        // Title bar
        _titleBar.Dock = DockStyle.Top;
        _titleBar.Height = 46;
        _titleBar.BackColor = _theme.SurfaceBg;
        _titleBar.MouseDown += StartDrag;
        _titleBar.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.SubtleDivider);
            e.Graphics.DrawLine(pen, 0, _titleBar.Height - 1, _titleBar.Width, _titleBar.Height - 1);
        };

        _lblTitle.Text = L.Get("DiskLoom  •  Disk Hız Testi (Benchmark)", "DiskLoom  •  Disk Speed Benchmark");
        _lblTitle.Font = new Font("Segoe UI Semibold", 10.5F);
        _lblTitle.ForeColor = _theme.TextPrimary;
        _lblTitle.AutoSize = true;
        _lblTitle.Location = new Point(16, 13);
        _lblTitle.BackColor = Color.Transparent;
        _lblTitle.MouseDown += StartDrag;

        _btnClose.Dock = DockStyle.Right;
        _btnClose.Width = 46;
        _btnClose.ApplyTheme(_theme);
        _btnClose.Click += (_, _) => Close();

        _titleBar.Controls.Add(_lblTitle);
        _titleBar.Controls.Add(_btnClose);

        // Modern Fluent control bar
        _controlBar.Dock = DockStyle.Top;
        _controlBar.Height = 58;
        _controlBar.BackColor = _theme.WindowBg;

        _ddDrive.Size = new Size(255, 32);
        _ddDrive.Location = new Point(18, 13);
        _ddDrive.ApplyTheme(_theme);
        PopulateDrives(initialDrivePath);

        _ddSize.Size = new Size(92, 32);
        _ddSize.Location = new Point(_ddDrive.Right + 8, 13);
        _ddSize.Text = DiskBenchmarkEngine.FormatSizeLabel(_selectedSizeMB);
        _ddSize.ApplyTheme(_theme);
        _ddSize.SetMenuItems(SizeOptionsMB.Select(sz => (
            DiskBenchmarkEngine.FormatSizeLabel(sz),
            (Action)(() =>
            {
                _selectedSizeMB = sz;
                _ddSize.Text = DiskBenchmarkEngine.FormatSizeLabel(sz);
                _ddSize.Invalidate();
            })
        )));

        _ddPasses.Size = new Size(86, 32);
        _ddPasses.Location = new Point(_ddSize.Right + 8, 13);
        _ddPasses.Text = L.Get($"{_selectedPasses} Tur", $"{_selectedPasses} Pass");
        _ddPasses.ApplyTheme(_theme);
        _ddPasses.SetMenuItems(PassOptions.Select(p => (
            L.Get($"{p} Tur (Tekrar)", $"{p} Passes"),
            (Action)(() =>
            {
                _selectedPasses = p;
                _ddPasses.Text = L.Get($"{p} Tur", p == 1 ? "1 Pass" : $"{p} Pass");
                _ddPasses.Invalidate();
            })
        )));

        _btnStartStop.Text = L.Get("Başlat", "Start");
        _btnStartStop.IconKind = ButtonIcon.Speed;
        _btnStartStop.Variant = ModernButtonVariant.Primary;
        _btnStartStop.Size = new Size(_btnStartStop.CalculatePreferredWidth(104), 32);
        _btnStartStop.ApplyTheme(_theme);
        _btnStartStop.Click += (_, _) => OnStartStopClicked();

        _btnCopy.Text = L.Get("Kopyala", "Copy");
        _btnCopy.Variant = ModernButtonVariant.Secondary;
        _btnCopy.Size = new Size(_btnCopy.CalculatePreferredWidth(80), 32);
        _btnCopy.Enabled = false;
        _btnCopy.ApplyTheme(_theme);
        _btnCopy.Click += (_, _) => CopyResultsToClipboard();

        void LayoutControls()
        {
            _btnCopy.Location = new Point(_controlBar.Width - _btnCopy.Width - 18, 13);
            _btnStartStop.Location = new Point(_btnCopy.Left - _btnStartStop.Width - 8, 13);
        }

        _controlBar.Controls.AddRange(new Control[] { _ddDrive, _ddSize, _ddPasses, _btnStartStop, _btnCopy });
        _controlBar.Resize += (_, _) => LayoutControls();
        LayoutControls();

        // Main results canvas
        _canvas.Dock = DockStyle.Fill;
        _canvas.BackColor = _theme.WindowBg;
        typeof(Panel).InvokeMember(
            "DoubleBuffered",
            System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            null, _canvas, new object[] { true });
        _canvas.Paint += PaintBenchmarkCanvas;

        Controls.Add(_canvas);
        Controls.Add(_controlBar);
        Controls.Add(_titleBar);
    }

    private void PopulateDrives(string? initialDrivePath)
    {
        _drives.Clear();
        string? initialRoot = string.IsNullOrEmpty(initialDrivePath) ? null : Path.GetPathRoot(initialDrivePath);

        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady) continue;
                string label = string.IsNullOrWhiteSpace(d.VolumeLabel)
                    ? (d.DriveType == DriveType.Removable ? L.Get("USB Bellek", "USB Drive") : L.Get("Yerel Disk", "Local Disk"))
                    : d.VolumeLabel;
                string free = SizeFormatter.FormatAuto(d.AvailableFreeSpace);
                var entry = new DriveEntry
                {
                    Root = d.Name,
                    Display = $"{d.Name.TrimEnd('\\')} {label} ({free} {L.Get("boş", "free")})"
                };
                _drives.Add(entry);
                if (initialRoot != null && string.Equals(d.Name, initialRoot, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedDrive = entry;
                }
            }
            catch { }
        }

        _selectedDrive ??= _drives.FirstOrDefault();
        _ddDrive.Text = _selectedDrive?.Display ?? L.Get("Sürücü bulunamadı", "No drives found");
        _ddDrive.SetMenuItems(_drives.Select(dr => (
            dr.Display,
            (Action)(() =>
            {
                _selectedDrive = dr;
                _ddDrive.Text = dr.Display;
                _ddDrive.Invalidate();
            })
        )));
    }

    private async void OnStartStopClicked()
    {
        if (_isRunning)
        {
            _cts?.Cancel();
            return;
        }

        if (_selectedDrive == null) return;
        var drive = _selectedDrive;

        foreach (var r in _rows)
        {
            r.ReadMBs = null;
            r.ReadIops = null;
            r.WriteMBs = null;
            r.WriteIops = null;
        }

        _isRunning = true;
        _overallPercent = 0;
        _activeProfile = BenchmarkProfileId.Seq1MQ8T1;
        _activeIsWrite = false;
        _ddDrive.Enabled = false;
        _ddSize.Enabled = false;
        _ddPasses.Enabled = false;
        _btnCopy.Enabled = false;
        _btnStartStop.Text = L.Get("Durdur", "Stop");
        _btnStartStop.IconKind = ButtonIcon.Stop;
        _btnStartStop.Variant = ModernButtonVariant.Danger;
        _canvas.Invalidate();

        _cts = new CancellationTokenSource();
        var progress = new Progress<BenchmarkProgress>(p =>
        {
            _activeProfile = p.ActiveProfile;
            _activeIsWrite = p.IsWrite;
            _overallPercent = p.OverallPercent;
            _statusMessage = p.StatusText;

            if (p.CompletedPhase is { } res)
            {
                var row = _rows[(int)res.Profile];
                if (res.IsWrite)
                {
                    row.WriteMBs = res.MBPerSec;
                    row.WriteIops = res.Iops;
                }
                else
                {
                    row.ReadMBs = res.MBPerSec;
                    row.ReadIops = res.Iops;
                }
            }
            _canvas.Invalidate();
        });

        try
        {
            string szLabel = DiskBenchmarkEngine.FormatSizeLabel(_selectedSizeMB);
            await _engine.RunFullBenchmarkAsync(drive.Root, _selectedSizeMB, _selectedPasses, progress, _cts.Token);
            _statusMessage = L.Get(
                $"Tamamlandı • {drive.Display} ({szLabel} × {_selectedPasses} tur, geçici dosya temizlendi)",
                $"Completed • {drive.Display} ({szLabel} × {_selectedPasses} passes, temp file cleaned)");
            _overallPercent = 100;
            _btnCopy.Enabled = true;
        }
        catch (OperationCanceledException)
        {
            _statusMessage = L.Get("Test kullanıcı tarafından durduruldu (geçici dosya temizlendi).", "Benchmark cancelled by user (temp file cleaned).");
        }
        catch (Exception ex)
        {
            _statusMessage = L.Get($"Hata: {ex.Message}", $"Error: {ex.Message}");
            MessageBox.Show(ex.Message, L.Get("Hız Testi Hatası", "Benchmark Error"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _isRunning = false;
            _activeProfile = null;
            _ddDrive.Enabled = true;
            _ddSize.Enabled = true;
            _ddPasses.Enabled = true;
            _btnStartStop.Text = L.Get("Başlat", "Start");
            _btnStartStop.IconKind = ButtonIcon.Speed;
            _btnStartStop.Variant = ModernButtonVariant.Primary;
            _cts?.Dispose();
            _cts = null;
            _canvas.Invalidate();
        }
    }

    private void CopyResultsToClipboard()
    {
        var sb = new StringBuilder();
        string driveName = _selectedDrive?.Display ?? "";
        string szLabel = DiskBenchmarkEngine.FormatSizeLabel(_selectedSizeMB);
        sb.AppendLine($"DiskLoom Benchmark — {driveName} [{szLabel} × {_selectedPasses}]");
        sb.AppendLine("--------------------------------------------------------");
        sb.AppendLine($"{"Profile",-14} {"Read (MB/s)",14} {"Write (MB/s)",14}");
        foreach (var r in _rows)
        {
            string rd = r.ReadMBs.HasValue ? $"{r.ReadMBs.Value:F1}" : "-";
            string wr = r.WriteMBs.HasValue ? $"{r.WriteMBs.Value:F1}" : "-";
            sb.AppendLine($"{r.Code,-14} {rd,14} {wr,14}");
        }
        Clipboard.SetText(sb.ToString());
        _statusMessage = L.Get("Sonuçlar panoya kopyalandı!", "Results copied to clipboard!");
        _canvas.Invalidate();
    }

    private void PaintBenchmarkCanvas(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        int padX = 18;
        int colW = _canvas.Width - padX * 2;
        int labelColW = 246;
        int metricColW = Math.Max(150, (colW - labelColW - 22) / 2);
        int readColX = padX + labelColW + 10;
        int writeColX = readColX + metricColW + 12;

        using var hdrFont = new Font("Segoe UI Semibold", 8.5F);
        using var codeFont = new Font("Segoe UI Semibold", 10F);
        using var subFont = new Font("Segoe UI", 8.2F);
        using var numFont = new Font("Segoe UI Semibold", 15F);
        using var unitFont = new Font("Segoe UI", 8.2F);

        Color readAccent = Color.FromArgb(56, 189, 248);  // Neon Cyan-Blue
        Color writeAccent = Color.FromArgb(167, 139, 250); // Neon Violet

        TextRenderer.DrawText(g, L.Get("TEST PROFİLİ", "TEST PROFILE"), hdrFont,
            new Rectangle(padX + 14, 4, labelColW, 20), _theme.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, L.Get("OKUMA (READ)", "READ"), hdrFont,
            new Rectangle(readColX, 4, metricColW, 20), readAccent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, L.Get("YAZMA (WRITE)", "WRITE"), hdrFont,
            new Rectangle(writeColX, 4, metricColW, 20), writeAccent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        double maxSeq = Math.Max(500, _rows.Take(2).SelectMany(r => new[] { r.ReadMBs ?? 0, r.WriteMBs ?? 0 }).Max());
        double maxRnd = Math.Max(50, _rows.Skip(2).SelectMany(r => new[] { r.ReadMBs ?? 0, r.WriteMBs ?? 0 }).Max());

        int y = 30;
        int rowH = 92;
        int gap = 10;

        for (int i = 0; i < _rows.Length; i++)
        {
            var row = _rows[i];
            bool isActiveRow = _isRunning && _activeProfile == row.Id;
            var cardRect = new Rectangle(padX, y, colW, rowH);

            using (var path = DwmHelper.CreateRoundedRect(cardRect, 10))
            using (var bg = new SolidBrush(_theme.CardBg))
            {
                g.FillPath(bg, path);
                Color borderCol = isActiveRow ? (_activeIsWrite ? writeAccent : readAccent) : _theme.Border;
                using var pen = new Pen(borderCol, isActiveRow ? 1.5f : 1f);
                g.DrawPath(pen, path);
            }

            // Profile title & crisp 2-line subtitle (zero clipping)
            TextRenderer.DrawText(g, row.Code, codeFont,
                new Rectangle(cardRect.X + 14, cardRect.Y + 13, labelColW - 18, 22),
                _theme.TextPrimary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, row.SubTitle, subFont,
                new Rectangle(cardRect.X + 14, cardRect.Y + 38, labelColW - 18, 42),
                _theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);

            double scale = i < 2 ? maxSeq : maxRnd;
            DrawMetricBox(g, new Rectangle(readColX, cardRect.Y + 11, metricColW, rowH - 22),
                row.ReadMBs, row.ReadIops, scale, readAccent, isActiveRow && !_activeIsWrite, numFont, unitFont);
            DrawMetricBox(g, new Rectangle(writeColX, cardRect.Y + 11, metricColW, rowH - 22),
                row.WriteMBs, row.WriteIops, scale, writeAccent, isActiveRow && _activeIsWrite, numFont, unitFont);

            y += rowH + gap;
        }

        // Bottom progress bar + status message
        int progY = _canvas.Height - 44;
        var trackRect = new Rectangle(padX, progY, colW, 6);
        using (var tp = DwmHelper.CreateRoundedRect(trackRect, 3))
        using (var tb = new SolidBrush(_theme.BarTrack))
        {
            g.FillPath(tb, tp);
        }

        int fillW = (int)Math.Round(trackRect.Width * Math.Clamp(_overallPercent, 0, 100) / 100.0);
        if (fillW >= 4)
        {
            var fillRect = new Rectangle(trackRect.X, trackRect.Y, fillW, trackRect.Height);
            using var fp = DwmHelper.CreateRoundedRect(fillRect, 3);
            using var fb = new LinearGradientBrush(trackRect, readAccent, writeAccent, LinearGradientMode.Horizontal);
            g.FillPath(fb, fp);
        }

        TextRenderer.DrawText(g, _statusMessage, subFont,
            new Rectangle(padX, progY + 12, colW, 22), _theme.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void DrawMetricBox(
        Graphics g, Rectangle rect, double? mbPerSec, double? iops, double scaleMax,
        Color accent, bool isRunningNow, Font numFont, Font unitFont)
    {
        using var boxPath = DwmHelper.CreateRoundedRect(rect, 8);
        Color boxBg = _theme.IsDark ? Color.FromArgb(22, 26, 35) : Color.FromArgb(241, 245, 250);
        using (var bb = new SolidBrush(boxBg)) g.FillPath(bb, boxPath);

        if (isRunningNow)
        {
            using var bp = new Pen(Color.FromArgb(160, accent), 1.2f);
            g.DrawPath(bp, boxPath);
        }

        string mainVal = mbPerSec.HasValue
            ? (mbPerSec.Value >= 1000 ? $"{mbPerSec.Value:F0}" : $"{mbPerSec.Value:F1}")
            : (isRunningNow ? "..." : "—");
        string subVal = mbPerSec.HasValue
            ? $"MB/s  •  {iops:N0} IOPS"
            : (isRunningNow ? L.Get("Ölçülüyor...", "Measuring...") : "MB/s");

        TextRenderer.DrawText(g, mainVal, numFont,
            new Rectangle(rect.X + 8, rect.Y + 6, rect.Width - 16, 28),
            mbPerSec.HasValue ? _theme.TextPrimary : _theme.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(g, subVal, unitFont,
            new Rectangle(rect.X + 8, rect.Y + 35, rect.Width - 16, 18),
            mbPerSec.HasValue ? accent : _theme.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        var barTrack = new Rectangle(rect.X + 12, rect.Bottom - 9, rect.Width - 24, 4);
        using (var bt = DwmHelper.CreateRoundedRect(barTrack, 2))
        using (var btb = new SolidBrush(_theme.BarTrack))
        {
            g.FillPath(btb, bt);
        }

        if (mbPerSec.HasValue && scaleMax > 0)
        {
            double ratio = Math.Clamp(mbPerSec.Value / scaleMax, 0.03, 1.0);
            int fw = Math.Max(4, (int)Math.Round(barTrack.Width * ratio));
            var barFill = new Rectangle(barTrack.X, barTrack.Y, fw, barTrack.Height);
            using var bf = DwmHelper.CreateRoundedRect(barFill, 2);
            using var bfb = new SolidBrush(accent);
            g.FillPath(bfb, bf);
        }
    }
}
