using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using DiskLoom.Controls;
using DiskLoom.Models;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom;

public sealed class MainForm : Form
{
    private readonly ContextMenuStrip _appMenu = new();
    private readonly Panel _headerBar = new();
    private readonly Panel _driveRibbon = new();
    private readonly Panel _subBar = new();
    private readonly Panel _bodyContainer = new();
    private readonly SplitContainer _splitContainer = new();
    private readonly FluentCardPanel _leftCard = new();
    private readonly FluentCardPanel _rightCard = new();
    private readonly Panel _tabContentHost = new();
    private readonly ModernTabStrip _tabStrip = new();
    private readonly ModernStatusBar _statusBar = new();
    private readonly ContextMenuStrip _nodeContextMenu = new();

    private readonly TreeListView _treeListView = new();
    private readonly TreemapControl _treemap = new();
    private readonly PieChartControl _pieChart = new();
    private readonly ModernListView _lvExtensions = new();
    private readonly ModernListView _lvTopFiles = new();

    private readonly PictureBox _brandLogo = new();
    private Image? _brandLogoImage;
    private IntPtr _smallIconHandle;
    private IntPtr _bigIconHandle;
    private readonly Label _brandTitle = new();
    private readonly ModernButton _btnMenu = new();
    private readonly ModernButton _btnSelectFolder = new();
    private readonly ModernButton _btnRefresh = new();
    private readonly ModernButton _btnStop = new();
    private readonly ModernButton _btnAi = new();
    private readonly ModernButton _btnBenchmark = new();
    private readonly ModernButton _btnAdmin = new();
    private readonly ModernButton _btnSettings = new();
    private readonly ModernButton _btnTheme = new();
    private readonly ModernSearchBox _searchBox = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly string? _initialCliPath;
    private readonly WindowCaptionButton _btnMin = new() { Kind = CaptionButtonKind.Minimize };
    private readonly WindowCaptionButton _btnMax = new() { Kind = CaptionButtonKind.MaximizeRestore };
    private readonly WindowCaptionButton _btnClose = new() { Kind = CaptionButtonKind.Close };
    private readonly bool _isAdmin = ShellHelper.IsRunningAsAdmin();
    private readonly DriveCardStrip _driveCards = new();
    private readonly ToolTip _toolTip = new() { AutoPopDelay = 6000, InitialDelay = 300, ReshowDelay = 120 };
    private int _headerDividerX;
    private int _captionDividerX;
    private Action? _relayoutHeader;

    private readonly Label _lblPath = new();
    private readonly Label _lblPathStats = new();
    private readonly SegmentedControl _segUnits = new();
    private readonly SegmentedControl _segExpand = new();

    private ToolStripMenuItem _miInlineBars = null!;
    private ToolStripMenuItem _miPercentRoot = null!;
    private ToolStripMenuItem _miDarkTheme = null!;
    private ToolStripMenuItem _miShowRightPanel = null!;

    private readonly DiskScanner _scanner = new();
    private CancellationTokenSource? _scanCts;
    private CancellationTokenSource? _insightsCts;
    private Task<SmartInsightsReport?>? _insightsPrecomputeTask;
    private string? _insightsLanguage;
    private string? _currentScanPath;
    private bool _isScanning;
    private bool _isDarkTheme = true;
    private ThemePalette _theme = ThemePalette.Dark;
    private FileSystemNode? _contextTargetNode;

    public MainForm(string? initialPath = null)
    {
        _initialCliPath = initialPath;
        L.CurrentLanguage = _settings.Language;

        Text = _isAdmin ? "DiskLoom (Yönetici • NTFS MFT)" : "DiskLoom";
        Size = new Size(1400, 860);
        MinimumSize = new Size(1000, 600);
        StartPosition = FormStartPosition.CenterScreen;
        Font = new Font("Segoe UI", 9F);

        LoadBrandAssets();
        BuildAppMenu();
        BuildHeaderBar();
        BuildDriveRibbon();
        BuildSubBar();
        BuildContextMenu();
        BuildBody();

        _statusBar.Dock = DockStyle.Bottom;

        Controls.Add(_bodyContainer);
        Controls.Add(_subBar);
        Controls.Add(_driveRibbon);
        Controls.Add(_headerBar);
        Controls.Add(_statusBar);

        _driveCards.RefreshDrives();
        ApplySettingsToUI();

        Shown += (_, _) =>
        {
            string? target = !string.IsNullOrWhiteSpace(_initialCliPath) && Directory.Exists(_initialCliPath)
                ? _initialCliPath
                : (_settings.AutoScanLastPath && !string.IsNullOrWhiteSpace(_settings.LastScannedPath) && Directory.Exists(_settings.LastScannedPath)
                    ? _settings.LastScannedPath
                    : null);
            if (target != null)
            {
                _ = StartScanAsync(target);
            }
        };
    }

    private void LoadBrandAssets()
    {
        try
        {
            var asm = typeof(MainForm).Assembly;
            using var icoStream = asm.GetManifestResourceStream("DiskLoom.Assets.DiskLoom.ico");
            if (icoStream != null)
            {
                Icon = new Icon(icoStream);
            }

            using var pngStream = asm.GetManifestResourceStream("DiskLoom.Assets.DiskLoom.png");
            if (pngStream != null)
            {
                _brandLogoImage = Image.FromStream(pngStream);
            }
        }
        catch
        {
            // Fall back to default icon if resource missing
        }
    }

    private const int WM_SETICON = 0x0080;
    private const int WM_NCCALCSIZE = 0x0083;
    private const int WM_NCHITTEST = 0x0084;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_DEVICECHANGE = 0x0219;
    private const int DBT_DEVNODES_CHANGED = 0x0007;
    private const int DBT_DEVICEARRIVAL = 0x8000;
    private const int DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private const int HTCAPTION = 2;
    private const int HTLEFT = 10;
    private const int HTRIGHT = 11;
    private const int HTTOP = 12;
    private const int HTTOPLEFT = 13;
    private const int HTTOPRIGHT = 14;
    private const int HTBOTTOM = 15;
    private const int HTBOTTOMLEFT = 16;
    private const int HTBOTTOMRIGHT = 17;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;
    private const int SM_CXICON = 11;
    private const int SM_CXSMICON = 49;
    private const int SM_CXSIZEFRAME = 32;
    private const int SM_CYSIZEFRAME = 33;
    private const int SM_CXPADDEDBORDER = 92;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NCCALCSIZE_PARAMS
    {
        public RECT rgrc0;
        public RECT rgrc1;
        public RECT rgrc2;
        public IntPtr lppos;
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr handle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hWnd);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DwmHelper.ApplyWindows11Chrome(Handle, _theme, useAcrylic: true);
        ApplyCrispWindowIcons();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _btnMax.IsMaximized = WindowState == FormWindowState.Maximized;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_DEVICECHANGE)
        {
            int evt = (int)m.WParam;
            if (evt == DBT_DEVICEARRIVAL || evt == DBT_DEVICEREMOVECOMPLETE || evt == DBT_DEVNODES_CHANGED)
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    BeginInvoke(() => _driveCards.RefreshDrives());
                }
            }
        }

        if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
        {
            // Use Win32 IsZoomed(Handle) because managed WindowState is not yet updated during WM_NCCALCSIZE
            if (IsZoomed(Handle))
            {
                uint dpi = (uint)Math.Max(96, DeviceDpi);
                int pad = GetSystemMetricsForDpi(SM_CXPADDEDBORDER, dpi);
                int fx = GetSystemMetricsForDpi(SM_CXSIZEFRAME, dpi) + pad;
                int fy = GetSystemMetricsForDpi(SM_CYSIZEFRAME, dpi) + pad;

                var nccsp = Marshal.PtrToStructure<NCCALCSIZE_PARAMS>(m.LParam);
                nccsp.rgrc0.Left += fx;
                nccsp.rgrc0.Top += fy;
                nccsp.rgrc0.Right -= fx;
                nccsp.rgrc0.Bottom -= fy;
                Marshal.StructureToPtr(nccsp, m.LParam, false);
            }
            m.Result = IntPtr.Zero;
            return;
        }

        if (m.Msg == WM_NCHITTEST)
        {
            base.WndProc(ref m);
            if (WindowState == FormWindowState.Normal)
            {
                Point pt = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                const int grip = 6;
                bool left = pt.X <= grip;
                bool right = pt.X >= ClientSize.Width - grip;
                bool top = pt.Y <= grip;
                bool bottom = pt.Y >= ClientSize.Height - grip;

                if (top && left) { m.Result = (IntPtr)HTTOPLEFT; return; }
                if (top && right) { m.Result = (IntPtr)HTTOPRIGHT; return; }
                if (bottom && left) { m.Result = (IntPtr)HTBOTTOMLEFT; return; }
                if (bottom && right) { m.Result = (IntPtr)HTBOTTOMRIGHT; return; }
                if (top) { m.Result = (IntPtr)HTTOP; return; }
                if (bottom) { m.Result = (IntPtr)HTBOTTOM; return; }
                if (left) { m.Result = (IntPtr)HTLEFT; return; }
                if (right) { m.Result = (IntPtr)HTRIGHT; return; }
            }
            return;
        }

        base.WndProc(ref m);
    }

    private void HandleTitleBarMouseDown(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (e.Clicks == 2)
        {
            WindowState = WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
            return;
        }

        ReleaseCapture();
        SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyCrispWindowIcons();
    }

    private void ApplyCrispWindowIcons()
    {
        if (!IsHandleCreated || _brandLogoImage == null) return;

        try
        {
            uint dpi = (uint)Math.Max(96, DeviceDpi);
            int smallSz = Math.Max(16, GetSystemMetricsForDpi(SM_CXSMICON, dpi));
            int bigSz = Math.Max(32, GetSystemMetricsForDpi(SM_CXICON, dpi));

            IntPtr newSmall = CreateCrispIconHandle(_brandLogoImage, smallSz);
            IntPtr newBig = CreateCrispIconHandle(_brandLogoImage, bigSz);

            SendMessage(Handle, WM_SETICON, (IntPtr)ICON_SMALL, newSmall);
            SendMessage(Handle, WM_SETICON, (IntPtr)ICON_BIG, newBig);

            if (_smallIconHandle != IntPtr.Zero) DestroyIcon(_smallIconHandle);
            if (_bigIconHandle != IntPtr.Zero) DestroyIcon(_bigIconHandle);
            _smallIconHandle = newSmall;
            _bigIconHandle = newBig;
        }
        catch
        {
            // Keep default Form.Icon fallback
        }
    }

    private static IntPtr CreateCrispIconHandle(Image src, int targetSize)
    {
        int midSz = Math.Max(targetSize * 2, 64);
        using var mid = new Bitmap(midSz, midSz, PixelFormat.Format32bppArgb);
        using (var gm = Graphics.FromImage(mid))
        {
            gm.SmoothingMode = SmoothingMode.HighQuality;
            gm.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gm.PixelOffsetMode = PixelOffsetMode.HighQuality;
            gm.CompositingQuality = CompositingQuality.HighQuality;
            using var attrs = new ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY);
            gm.DrawImage(src, new Rectangle(0, 0, midSz, midSz), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, attrs);
        }

        using var finalBmp = new Bitmap(targetSize, targetSize, PixelFormat.Format32bppArgb);
        using (var gf = Graphics.FromImage(finalBmp))
        {
            gf.SmoothingMode = SmoothingMode.HighQuality;
            gf.InterpolationMode = InterpolationMode.HighQualityBicubic;
            gf.PixelOffsetMode = PixelOffsetMode.HighQuality;
            gf.CompositingQuality = CompositingQuality.HighQuality;
            using var attrs = new ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY);
            gf.DrawImage(mid, new Rectangle(0, 0, targetSize, targetSize), 0, 0, midSz, midSz, GraphicsUnit.Pixel, attrs);
        }

        return finalBmp.GetHicon();
    }

    private void BuildAppMenu()
    {
        _appMenu.ShowImageMargin = false;
        _appMenu.Padding = new Padding(4);

        _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Klasör Seç...", "Select Folder..."), null, (_, _) => SelectFolderAndScan()) { ShortcutKeyDisplayString = "Ctrl+O" });
        _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Yeniden Tara", "Rescan"), null, (_, _) => RescanCurrent()) { ShortcutKeyDisplayString = "F5" });
        _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Taramayı Durdur", "Stop Scan"), null, (_, _) => CancelScan()) { ShortcutKeyDisplayString = "Esc" });
        if (!_isAdmin)
        {
            _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Yönetici Olarak Yeniden Başlat (NTFS MFT)", "Restart as Administrator (NTFS MFT)"), null, (_, _) => ElevateToAdmin()));
        }

        _appMenu.Items.Add(new ToolStripSeparator());

        var mExport = new ToolStripMenuItem(L.Get("Dışa Aktar", "Export"));
        mExport.DropDownItems.Add(new ToolStripMenuItem(L.Get("CSV Olarak Dışa Aktar...", "Export as CSV..."), null, (_, _) => ExportCsv()));
        mExport.DropDownItems.Add(new ToolStripMenuItem(L.Get("HTML Raporu Dışa Aktar...", "Export HTML Report..."), null, (_, _) => ExportHtml()));
        _appMenu.Items.Add(mExport);

        var mView = new ToolStripMenuItem(L.Get("Görünüm", "View"));
        var mUnits = new ToolStripMenuItem(L.Get("Boyut Birimi", "Size Unit"));
        mUnits.DropDownItems.Add(new ToolStripMenuItem(L.Get("Otomatik", "Auto"), null, (_, _) => SetSizeUnit(SizeUnit.Auto)));
        mUnits.DropDownItems.Add(new ToolStripMenuItem(L.Get("Bayt (B)", "Bytes (B)"), null, (_, _) => SetSizeUnit(SizeUnit.Bytes)));
        mUnits.DropDownItems.Add(new ToolStripMenuItem(L.Get("Kilobayt (KB)", "Kilobytes (KB)"), null, (_, _) => SetSizeUnit(SizeUnit.KB)));
        mUnits.DropDownItems.Add(new ToolStripMenuItem(L.Get("Megabayt (MB)", "Megabytes (MB)"), null, (_, _) => SetSizeUnit(SizeUnit.MB)));
        mUnits.DropDownItems.Add(new ToolStripMenuItem(L.Get("Gigabayt (GB)", "Gigabytes (GB)"), null, (_, _) => SetSizeUnit(SizeUnit.GB)));
        mUnits.DropDownItems.Add(new ToolStripMenuItem(L.Get("Yüzde (%)", "Percent (%)"), null, (_, _) => SetSizeUnit(SizeUnit.Percent)));
        mView.DropDownItems.Add(mUnits);

        _miInlineBars = new ToolStripMenuItem(L.Get("Satır İçi Oran Çubukları", "Inline Percentage Bars")) { Checked = _treeListView.ShowInlineBars, CheckOnClick = true };
        _miInlineBars.CheckedChanged += (_, _) =>
        {
            _treeListView.ShowInlineBars = _miInlineBars.Checked;
            _treeListView.Invalidate();
        };
        mView.DropDownItems.Add(_miInlineBars);

        _miPercentRoot = new ToolStripMenuItem(L.Get("Yüzdeyi Kök Klasöre Göre Hesapla", "Percent Relative to Root")) { Checked = _treeListView.PercentRelativeToRoot, CheckOnClick = true };
        _miPercentRoot.CheckedChanged += (_, _) =>
        {
            _treeListView.PercentRelativeToRoot = _miPercentRoot.Checked;
            _treeListView.Invalidate();
        };
        mView.DropDownItems.Add(_miPercentRoot);

        _miShowRightPanel = new ToolStripMenuItem(L.Get("Sağ Analiz Panelini Göster", "Show Right Analysis Panel")) { Checked = !_splitContainer.Panel2Collapsed, CheckOnClick = true };
        _miShowRightPanel.CheckedChanged += (_, _) => _splitContainer.Panel2Collapsed = !_miShowRightPanel.Checked;
        mView.DropDownItems.Add(_miShowRightPanel);

        mView.DropDownItems.Add(new ToolStripSeparator());
        _miDarkTheme = new ToolStripMenuItem(L.Get("Koyu Tema", "Dark Theme")) { Checked = _isDarkTheme, CheckOnClick = true, ShortcutKeyDisplayString = "Ctrl+D" };
        _miDarkTheme.CheckedChanged += (_, _) => ApplyTheme(_miDarkTheme.Checked);
        mView.DropDownItems.Add(_miDarkTheme);
        _appMenu.Items.Add(mView);

        var mExpand = new ToolStripMenuItem(L.Get("Genişlet", "Expand"));
        mExpand.DropDownItems.Add(new ToolStripMenuItem(L.Get("Seviye 1", "Level 1"), null, (_, _) => _treeListView.ExpandToLevel(1)));
        mExpand.DropDownItems.Add(new ToolStripMenuItem(L.Get("Seviye 2", "Level 2"), null, (_, _) => _treeListView.ExpandToLevel(2)));
        mExpand.DropDownItems.Add(new ToolStripMenuItem(L.Get("Seviye 3", "Level 3"), null, (_, _) => _treeListView.ExpandToLevel(3)));
        mExpand.DropDownItems.Add(new ToolStripSeparator());
        mExpand.DropDownItems.Add(new ToolStripMenuItem(L.Get("Tümünü Genişlet", "Expand All"), null, (_, _) => _treeListView.ExpandToLevel(50)));
        mExpand.DropDownItems.Add(new ToolStripMenuItem(L.Get("Tümünü Daralt", "Collapse All"), null, (_, _) => _treeListView.ExpandToLevel(0)));
        _appMenu.Items.Add(mExpand);

        var mSort = new ToolStripMenuItem(L.Get("Sırala", "Sort"));
        mSort.DropDownItems.Add(new ToolStripMenuItem(L.Get("Boyuta Göre (Büyükten Küçüğe)", "By Size (Largest First)"), null, (_, _) => _treeListView.SortBy(SortColumn.Size, false)));
        mSort.DropDownItems.Add(new ToolStripMenuItem(L.Get("Ada Göre (A-Z)", "By Name (A-Z)"), null, (_, _) => _treeListView.SortBy(SortColumn.Name, true)));
        mSort.DropDownItems.Add(new ToolStripMenuItem(L.Get("Ayrılan Boyuta Göre", "By Allocated Size"), null, (_, _) => _treeListView.SortBy(SortColumn.AllocatedSize, false)));
        mSort.DropDownItems.Add(new ToolStripMenuItem(L.Get("Dosya Sayısına Göre", "By File Count"), null, (_, _) => _treeListView.SortBy(SortColumn.FileCount, false)));
        mSort.DropDownItems.Add(new ToolStripMenuItem(L.Get("Klasör Sayısına Göre", "By Folder Count"), null, (_, _) => _treeListView.SortBy(SortColumn.FolderCount, false)));
        mSort.DropDownItems.Add(new ToolStripMenuItem(L.Get("Son Değişikliğe Göre", "By Last Modified"), null, (_, _) => _treeListView.SortBy(SortColumn.LastModified, false)));
        _appMenu.Items.Add(mSort);

        _appMenu.Items.Add(new ToolStripSeparator());
        _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Disk Hız Testi (Benchmark)...", "Disk Speed Benchmark..."), null, (_, _) => ShowBenchmarkDialog()));
        _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Ayarlar...", "Settings..."), null, (_, _) => ShowSettingsDialog()) { ShortcutKeyDisplayString = "Ctrl+," });
        _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Hakkında", "About"), null, (_, _) => ShowAboutDialog()));
        _appMenu.Items.Add(new ToolStripSeparator());
        _appMenu.Items.Add(new ToolStripMenuItem(L.Get("Çıkış", "Exit"), null, (_, _) => Close()));
    }

    private void BuildHeaderBar()
    {
        _headerBar.Dock = DockStyle.Top;
        _headerBar.Height = 52;
        _headerBar.MouseDown += HandleTitleBarMouseDown;
        _headerBar.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.SubtleDivider);
            e.Graphics.DrawLine(pen, 0, _headerBar.Height - 1, _headerBar.Width, _headerBar.Height - 1);

            int sepTop = 13;
            int sepBottom = _headerBar.Height - 13;
            if (_headerDividerX > 0)
            {
                e.Graphics.DrawLine(pen, _headerDividerX, sepTop, _headerDividerX, sepBottom);
            }
            if (_captionDividerX > 0)
            {
                e.Graphics.DrawLine(pen, _captionDividerX, sepTop, _captionDividerX, sepBottom);
            }
        };

        _brandLogo.Size = new Size(34, 34);
        _brandLogo.Location = new Point(12, 9);
        _brandLogo.BackColor = Color.Transparent;
        _brandLogo.MouseDown += HandleTitleBarMouseDown;
        _brandLogo.Paint += (_, e) =>
        {
            if (_brandLogoImage == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.CompositingQuality = CompositingQuality.HighQuality;

            int midW = Math.Max(_brandLogo.Width * 2, 64);
            int midH = Math.Max(_brandLogo.Height * 2, 64);
            using var mid = new Bitmap(midW, midH, PixelFormat.Format32bppArgb);
            using (var gm = Graphics.FromImage(mid))
            {
                gm.SmoothingMode = SmoothingMode.HighQuality;
                gm.InterpolationMode = InterpolationMode.HighQualityBicubic;
                gm.PixelOffsetMode = PixelOffsetMode.HighQuality;
                gm.CompositingQuality = CompositingQuality.HighQuality;
                using var attrs = new ImageAttributes();
                attrs.SetWrapMode(WrapMode.TileFlipXY);
                gm.DrawImage(
                    _brandLogoImage,
                    new Rectangle(0, 0, midW, midH),
                    0, 0, _brandLogoImage.Width, _brandLogoImage.Height,
                    GraphicsUnit.Pixel,
                    attrs);
            }

            using var attrs2 = new ImageAttributes();
            attrs2.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(
                mid,
                new Rectangle(0, 0, _brandLogo.Width, _brandLogo.Height),
                0, 0, midW, midH,
                GraphicsUnit.Pixel,
                attrs2);
        };

        _brandTitle.Text = _isAdmin ? "DiskLoom • MFT" : "DiskLoom";
        _brandTitle.Font = new Font("Segoe UI Semibold", 11.5F);
        _brandTitle.AutoSize = true;
        _brandTitle.BackColor = Color.Transparent;
        _brandTitle.MouseDown += HandleTitleBarMouseDown;

        _btnMenu.Text = string.Empty;
        _btnMenu.IconKind = ButtonIcon.Menu;
        _btnMenu.Variant = ModernButtonVariant.Secondary;
        _btnMenu.Size = new Size(32, 32);
        _btnMenu.Click += (_, _) => _appMenu.Show(_btnMenu, new Point(0, _btnMenu.Height + 3));
        _toolTip.SetToolTip(_btnMenu, "Menü (Dosya, Görünüm, Sırala, Dışa Aktar)");

        _btnSelectFolder.Text = "Klasör Seç";
        _btnSelectFolder.IconKind = ButtonIcon.FolderOpen;
        _btnSelectFolder.Variant = ModernButtonVariant.Primary;
        _btnSelectFolder.Size = new Size(_btnSelectFolder.CalculatePreferredWidth(104), 32);
        _btnSelectFolder.Click += (_, _) => SelectFolderAndScan();
        _toolTip.SetToolTip(_btnSelectFolder, "Klasör Seç ve Tara (Ctrl+O)");

        _btnRefresh.Text = string.Empty;
        _btnRefresh.IconKind = ButtonIcon.Refresh;
        _btnRefresh.Variant = ModernButtonVariant.Secondary;
        _btnRefresh.Size = new Size(32, 32);
        _btnRefresh.Enabled = false;
        _btnRefresh.Click += (_, _) => RescanCurrent();
        _toolTip.SetToolTip(_btnRefresh, "Yeniden Tara (F5)");

        _btnStop.Text = string.Empty;
        _btnStop.IconKind = ButtonIcon.Stop;
        _btnStop.Variant = ModernButtonVariant.Danger;
        _btnStop.Size = new Size(32, 32);
        _btnStop.Enabled = false;
        _btnStop.Click += (_, _) => CancelScan();
        _toolTip.SetToolTip(_btnStop, "Taramayı Durdur (Esc)");

        _btnAi.Text = "AI Analiz";
        _btnAi.IconKind = ButtonIcon.Sparkle;
        _btnAi.Variant = ModernButtonVariant.Ai;
        _btnAi.Size = new Size(_btnAi.CalculatePreferredWidth(98), 32);
        _btnAi.Enabled = false;
        _btnAi.Click += (_, _) => ShowAiInsights();
        _toolTip.SetToolTip(_btnAi, "Akıllı Yerel Analiz — Gereksiz Dosyalar & Temizlik Önerileri");

        _btnBenchmark.Text = string.Empty;
        _btnBenchmark.IconKind = ButtonIcon.Speed;
        _btnBenchmark.Variant = ModernButtonVariant.Secondary;
        _btnBenchmark.Size = new Size(32, 32);
        _btnBenchmark.Click += (_, _) => ShowBenchmarkDialog();
        _toolTip.SetToolTip(_btnBenchmark, L.Get("Disk Hız Testi (Benchmark)", "Disk Speed Benchmark"));

        _btnAdmin.Text = "Yönetici";
        _btnAdmin.IconKind = ButtonIcon.Shield;
        _btnAdmin.Variant = ModernButtonVariant.Secondary;
        _btnAdmin.Size = new Size(_btnAdmin.CalculatePreferredWidth(92), 32);
        _btnAdmin.Visible = !_isAdmin;
        _btnAdmin.Click += (_, _) => ElevateToAdmin();
        _toolTip.SetToolTip(_btnAdmin, "Yönetici Olarak Yeniden Başlat (Ultra Hızlı NTFS MFT + Sistem Klasörleri)");

        _btnSettings.Text = string.Empty;
        _btnSettings.IconKind = ButtonIcon.Settings;
        _btnSettings.Variant = ModernButtonVariant.Secondary;
        _btnSettings.Size = new Size(32, 32);
        _btnSettings.Click += (_, _) => ShowSettingsDialog();
        _toolTip.SetToolTip(_btnSettings, L.Get("Ayarlar (Ctrl+,)", "Settings (Ctrl+,)"));

        _btnTheme.Text = string.Empty;
        _btnTheme.IconKind = ButtonIcon.Sun;
        _btnTheme.Variant = ModernButtonVariant.Secondary;
        _btnTheme.Size = new Size(32, 32);
        _btnTheme.Click += (_, _) =>
        {
            _miDarkTheme.Checked = !_isDarkTheme;
            _settings.IsDarkTheme = _isDarkTheme;
            _settings.Save();
        };
        _toolTip.SetToolTip(_btnTheme, "Açık Temaya Geç (Ctrl+D)");

        _searchBox.Placeholder = "Ara veya filtrele (*.mp4, bin)...";
        _searchBox.Size = new Size(240, 32);
        _searchBox.TextChanged += (_, _) => _treeListView.SetFilter(_searchBox.Text);

        _btnMin.Size = new Size(44, 51);
        _btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _toolTip.SetToolTip(_btnMin, "Simge Durumuna Küçült");

        _btnMax.Size = new Size(44, 51);
        _btnMax.Click += (_, _) =>
        {
            WindowState = WindowState == FormWindowState.Maximized
                ? FormWindowState.Normal
                : FormWindowState.Maximized;
        };
        _toolTip.SetToolTip(_btnMax, "Ekranı Kapla / Geri Yükle");

        _btnClose.Size = new Size(46, 51);
        _btnClose.Click += (_, _) => Close();
        _toolTip.SetToolTip(_btnClose, "Kapat");

        void LayoutHeaderControls()
        {
            int midY = _headerBar.Height / 2;
            _brandLogo.Location = new Point(12, midY - _brandLogo.Height / 2);

            var titleSize = TextRenderer.MeasureText(_brandTitle.Text, _brandTitle.Font);
            _brandTitle.Location = new Point(_brandLogo.Right + 8, midY - titleSize.Height / 2);

            _headerDividerX = _brandTitle.Left + titleSize.Width + 12;
            int x = _headerDividerX + 12;

            _btnMenu.Location = new Point(x, midY - _btnMenu.Height / 2);
            x = _btnMenu.Right + 8;

            _btnSelectFolder.Size = new Size(_btnSelectFolder.CalculatePreferredWidth(104), 32);
            _btnSelectFolder.Location = new Point(x, midY - _btnSelectFolder.Height / 2);
            x = _btnSelectFolder.Right + 8;

            _btnRefresh.Location = new Point(x, midY - _btnRefresh.Height / 2);
            x = _btnRefresh.Right + 6;

            _btnStop.Location = new Point(x, midY - _btnStop.Height / 2);
            x = _btnStop.Right + 10;

            _btnAi.Size = new Size(_btnAi.CalculatePreferredWidth(98), 32);
            _btnAi.Location = new Point(x, midY - _btnAi.Height / 2);
            x = _btnAi.Right + 6;

            _btnBenchmark.Location = new Point(x, midY - _btnBenchmark.Height / 2);

            // Right-aligned native-style caption buttons
            _btnClose.Location = new Point(_headerBar.Width - _btnClose.Width, 0);
            _btnMax.Location = new Point(_btnClose.Left - _btnMax.Width, 0);
            _btnMin.Location = new Point(_btnMax.Left - _btnMin.Width, 0);

            _captionDividerX = _btnMin.Left - 8;
            int rightEdge = _captionDividerX - 8;

            _btnTheme.Location = new Point(rightEdge - _btnTheme.Width, midY - _btnTheme.Height / 2);
            rightEdge = _btnTheme.Left;

            _btnSettings.Location = new Point(rightEdge - _btnSettings.Width - 6, midY - _btnSettings.Height / 2);
            rightEdge = _btnSettings.Left;

            if (!_isAdmin)
            {
                _btnAdmin.Size = new Size(_btnAdmin.CalculatePreferredWidth(92), 32);
                _btnAdmin.Location = new Point(rightEdge - _btnAdmin.Width - 6, midY - _btnAdmin.Height / 2);
                rightEdge = _btnAdmin.Left;
            }

            int availSearchW = Math.Clamp(rightEdge - _btnBenchmark.Right - 24, 130, 260);
            _searchBox.Size = new Size(availSearchW, 32);
            _searchBox.Location = new Point(rightEdge - _searchBox.Width - 8, midY - _searchBox.Height / 2);
            _headerBar.Invalidate();
        }

        _headerBar.Controls.AddRange(new Control[]
        {
            _brandLogo, _brandTitle, _btnMenu, _btnSelectFolder, _btnRefresh, _btnStop, _btnAi, _btnBenchmark,
            _searchBox, _btnAdmin, _btnSettings, _btnTheme, _btnMin, _btnMax, _btnClose
        });

        _relayoutHeader = LayoutHeaderControls;
        _headerBar.Resize += (_, _) => LayoutHeaderControls();
        LayoutHeaderControls();
    }

    private void BuildDriveRibbon()
    {
        _driveRibbon.Dock = DockStyle.Top;
        _driveRibbon.Height = 68;
        _driveRibbon.Padding = new Padding(12, 6, 12, 6);

        _driveCards.Dock = DockStyle.Fill;
        _driveCards.DriveSelected += (_, rootPath) => _ = StartScanAsync(rootPath);
        _driveRibbon.Controls.Add(_driveCards);
    }

    private void BuildSubBar()
    {
        _subBar.Dock = DockStyle.Top;
        _subBar.Height = 38;
        _subBar.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.SubtleDivider);
            e.Graphics.DrawLine(pen, 0, _subBar.Height - 1, _subBar.Width, _subBar.Height - 1);
        };

        _lblPath.Text = "Taramak için yukarıdan bir sürücü kartına tıklayın veya klasör seçin";
        _lblPath.Font = new Font("Segoe UI Semibold", 9.5F);
        _lblPath.AutoEllipsis = true;
        _lblPath.TextAlign = ContentAlignment.MiddleLeft;
        _lblPath.Location = new Point(14, 0);
        _lblPath.Height = 38;
        _lblPath.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;

        _lblPathStats.Text = "";
        _lblPathStats.Font = new Font("Segoe UI", 8.5F);
        _lblPathStats.AutoSize = false;
        _lblPathStats.TextAlign = ContentAlignment.MiddleRight;
        _lblPathStats.Size = new Size(300, 38);
        _lblPathStats.Anchor = AnchorStyles.Top | AnchorStyles.Right;

        _segUnits.SetItems("Oto", "KB", "MB", "GB", "%");
        _segUnits.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _segUnits.SelectedIndexChanged += (_, _) =>
        {
            SizeUnit unit = _segUnits.SelectedIndex switch
            {
                0 => SizeUnit.Auto,
                1 => SizeUnit.KB,
                2 => SizeUnit.MB,
                3 => SizeUnit.GB,
                _ => SizeUnit.Percent
            };
            SetSizeUnit(unit);
        };

        _segExpand.SetItems("1", "2", "3", "Tümü");
        _segExpand.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        _segExpand.SelectedIndexChanged += (_, _) =>
        {
            int level = _segExpand.SelectedIndex switch
            {
                0 => 1,
                1 => 2,
                2 => 3,
                _ => 50
            };
            _treeListView.ExpandToLevel(level);
        };

        _subBar.Resize += (_, _) =>
        {
            int right = _subBar.Width - 12;
            _segExpand.Location = new Point(right - _segExpand.Width, 5);
            _segUnits.Location = new Point(_segExpand.Left - _segUnits.Width - 10, 5);
            _lblPathStats.Location = new Point(_segUnits.Left - _lblPathStats.Width - 12, 0);
            _lblPath.Width = Math.Max(120, _lblPathStats.Left - 24);
        };

        _subBar.Controls.AddRange(new Control[]
        {
            _lblPath, _lblPathStats, _segUnits, _segExpand
        });
    }

    private void BuildContextMenu()
    {
        _nodeContextMenu.Opening += (_, e) =>
        {
            _contextTargetNode = ResolveContextTargetNode();
            if (_contextTargetNode == null)
            {
                e.Cancel = true;
                return;
            }

            _nodeContextMenu.Items["miRescanFolder"]!.Enabled = _contextTargetNode.IsDirectory && !_isScanning;
            _nodeContextMenu.Items["miDelete"]!.Enabled = _contextTargetNode.Parent != null && !_isScanning;
        };

        PopulateContextMenuItems();
    }

    private void PopulateContextMenuItems()
    {
        _nodeContextMenu.Items.Clear();

        var miOpenExplorer = new ToolStripMenuItem(L.Get("Gezgin'de Aç", "Open in Explorer"), null, (_, _) =>
        {
            if (_contextTargetNode != null)
                ShellHelper.OpenInExplorer(_contextTargetNode.FullPath, _contextTargetNode.IsDirectory);
        });

        var miOpenTerminal = new ToolStripMenuItem(L.Get("PowerShell'de Aç", "Open in PowerShell"), null, (_, _) =>
        {
            if (_contextTargetNode != null)
                ShellHelper.OpenInTerminal(_contextTargetNode.FullPath, _contextTargetNode.IsDirectory);
        });

        var miCopyPath = new ToolStripMenuItem(L.Get("Yolu Kopyala", "Copy Path"), null, (_, _) =>
        {
            if (_contextTargetNode != null)
                Clipboard.SetText(_contextTargetNode.FullPath);
        });

        var miRescanFolder = new ToolStripMenuItem(L.Get("Bu Klasörü Yeniden Tara", "Rescan This Folder"), null, (_, _) =>
        {
            if (_contextTargetNode != null && _contextTargetNode.IsDirectory)
                _ = StartScanAsync(_contextTargetNode.FullPath);
        }) { Name = "miRescanFolder" };

        var miDelete = new ToolStripMenuItem(L.Get("Hızlı Kalıcı Sil", "Fast Permanent Delete"), null, (_, _) =>
        {
            if (_contextTargetNode != null)
                _ = DeleteNodeWithConfirmationAsync(_contextTargetNode);
        }) { Name = "miDelete" };

        var miProperties = new ToolStripMenuItem(L.Get("Özellikler", "Properties"), null, (_, _) =>
        {
            if (_contextTargetNode != null)
                ShellHelper.ShowProperties(_contextTargetNode.FullPath, Handle);
        });

        _nodeContextMenu.Items.AddRange(new ToolStripItem[]
        {
            miOpenExplorer,
            miOpenTerminal,
            miCopyPath,
            new ToolStripSeparator(),
            miRescanFolder,
            miDelete,
            new ToolStripSeparator(),
            miProperties
        });
    }

    private FileSystemNode? ResolveContextTargetNode()
    {
        var source = _nodeContextMenu.SourceControl;
        if (source == _treeListView) return _treeListView.SelectedNode;
        if (source == _treemap) return _treemap.SelectedNode ?? _treemap.HoveredNode;
        if (source == _lvTopFiles && _lvTopFiles.SelectedItems.Count > 0)
            return _lvTopFiles.SelectedItems[0].Tag as FileSystemNode;
        return _treeListView.SelectedNode;
    }

    private void BuildBody()
    {
        _bodyContainer.Dock = DockStyle.Fill;
        _bodyContainer.Padding = new Padding(10, 8, 10, 8);

        _splitContainer.Dock = DockStyle.Fill;
        _splitContainer.Orientation = Orientation.Vertical;
        _splitContainer.SplitterDistance = 780;
        _splitContainer.SplitterWidth = 8;

        // Left Card (TreeListView)
        _leftCard.Dock = DockStyle.Fill;

        _treeListView.Dock = DockStyle.Fill;
        _treeListView.ContextMenuStrip = _nodeContextMenu;
        _treeListView.SelectedNodeChanged += (_, node) => OnSelectedNodeChanged(node);
        _treeListView.NodeDoubleClicked += (_, node) =>
        {
            if (!node.IsDirectory) ShellHelper.OpenFileDefault(node.FullPath);
        };
        _treeListView.DeleteRequested += (_, node) => _ = DeleteNodeWithConfirmationAsync(node);
        _leftCard.Controls.Add(_treeListView);
        _splitContainer.Panel1.Controls.Add(_leftCard);

        // Right Card (ModernTabStrip + Content)
        _rightCard.Dock = DockStyle.Fill;

        _tabStrip.Dock = DockStyle.Top;
        _tabStrip.SetTabs("Ağaç Haritası", "Grafik", "Uzantılar", "En Büyük 100");
        _tabStrip.SelectedIndexChanged += (_, _) => SwitchDetailTab(_tabStrip.SelectedIndex);

        _tabContentHost.Dock = DockStyle.Fill;

        // View 0: Treemap
        _treemap.Dock = DockStyle.Fill;
        _treemap.ContextMenuStrip = _nodeContextMenu;
        _treemap.TileClicked += (_, node) => _treeListView.SelectAndRevealNode(node);
        _treemap.TileDoubleClicked += (_, node) =>
        {
            if (node.IsDirectory)
            {
                _treeListView.SelectAndRevealNode(node);
                _treemap.SetNode(node);
            }
            else
            {
                ShellHelper.OpenInExplorer(node.FullPath, false);
            }
        };

        // View 1: PieChart
        _pieChart.Dock = DockStyle.Fill;
        _pieChart.Visible = false;
        _pieChart.SliceClicked += (_, node) => _treeListView.SelectAndRevealNode(node);
        _pieChart.SliceDoubleClicked += (_, node) =>
        {
            if (node.IsDirectory)
            {
                _treeListView.SelectAndRevealNode(node);
                _pieChart.SetNode(node);
            }
            else
            {
                ShellHelper.OpenInExplorer(node.FullPath, false);
            }
        };

        // View 2: Extensions (Owner-Drawn Modern ListView)
        ConfigureModernListView(_lvExtensions);
        _lvExtensions.Columns.Add("Uzantı", 95);
        _lvExtensions.Columns.Add("Kategori", 135);
        _lvExtensions.Columns.Add("Boyut", 95, HorizontalAlignment.Right);
        _lvExtensions.Columns.Add("Yüzde", 72, HorizontalAlignment.Right);
        _lvExtensions.Columns.Add("Dosya", 80, HorizontalAlignment.Right);
        _lvExtensions.Visible = false;

        // View 3: Top 100 Files (Owner-Drawn Modern ListView)
        ConfigureModernListView(_lvTopFiles);
        _lvTopFiles.ContextMenuStrip = _nodeContextMenu;
        _lvTopFiles.Columns.Add("Dosya Adı", 190);
        _lvTopFiles.Columns.Add("Boyut", 90, HorizontalAlignment.Right);
        _lvTopFiles.Columns.Add("Yüzde", 65, HorizontalAlignment.Right);
        _lvTopFiles.Columns.Add("Klasör Yolu", 260);
        _lvTopFiles.DoubleClick += (_, _) =>
        {
            if (_lvTopFiles.SelectedItems.Count > 0 && _lvTopFiles.SelectedItems[0].Tag is FileSystemNode node)
            {
                _treeListView.SelectAndRevealNode(node);
            }
        };
        _lvTopFiles.Visible = false;

        _tabContentHost.Controls.AddRange(new Control[] { _treemap, _pieChart, _lvExtensions, _lvTopFiles });
        _rightCard.Controls.Add(_tabContentHost);
        _rightCard.Controls.Add(_tabStrip);
        _splitContainer.Panel2.Controls.Add(_rightCard);

        _bodyContainer.Controls.Add(_splitContainer);
    }

    private void SwitchDetailTab(int index)
    {
        _treemap.Visible = index == 0;
        _pieChart.Visible = index == 1;
        _lvExtensions.Visible = index == 2;
        _lvTopFiles.Visible = index == 3;
    }

    private void ConfigureModernListView(ListView lv)
    {
        lv.Dock = DockStyle.Fill;
        lv.View = View.Details;
        lv.FullRowSelect = true;
        lv.BorderStyle = BorderStyle.None;
        lv.OwnerDraw = true;
        lv.Font = new Font("Segoe UI", 9F);

        lv.DrawColumnHeader += (_, e) =>
        {
            using var bg = new SolidBrush(_theme.SurfaceBg);
            e.Graphics.FillRectangle(bg, e.Bounds);

            using var pen = new Pen(_theme.Border);
            e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 5);

            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                        (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);
            var textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height);
            using var bold = new Font(lv.Font, FontStyle.Bold);
            TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? "", bold, textRect, _theme.TextSecondary, flags);
        };

        lv.DrawItem += (_, _) =>
        {
            // Background and divider are drawn per-cell inside DrawSubItem
            // to prevent Win32 OwnerDraw scroll repaint glitches on subitems.
        };

        lv.DrawSubItem += (_, e) =>
        {
            bool selected = e.Item?.Selected == true;
            Color bg = selected
                ? _theme.SelectedBg
                : (e.ItemIndex % 2 == 1
                    ? (_isDarkTheme ? Color.FromArgb(34, 38, 47) : Color.FromArgb(248, 250, 252))
                    : _theme.CardBg);

            using (var b = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(b, e.Bounds);
            }

            using (var div = new Pen(_theme.SubtleDivider))
            {
                e.Graphics.DrawLine(div, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            }

            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                        (e.Header?.TextAlign == HorizontalAlignment.Right ? TextFormatFlags.Right : TextFormatFlags.Left);

            var textRect = new Rectangle(e.Bounds.X + 8, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 16), e.Bounds.Height);

            // Draw category color dot on Extensions list first column
            if (lv == _lvExtensions && e.ColumnIndex == 0 && e.Item?.Tag is Color dotColor)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using var dotBrush = new SolidBrush(dotColor);
                e.Graphics.FillEllipse(dotBrush, e.Bounds.X + 8, e.Bounds.Y + (e.Bounds.Height - 9) / 2, 9, 9);
                e.Graphics.SmoothingMode = SmoothingMode.Default;
                textRect = new Rectangle(e.Bounds.X + 22, e.Bounds.Y, Math.Max(4, e.Bounds.Width - 28), e.Bounds.Height);
            }

            Color fg = e.ColumnIndex <= 1 ? _theme.TextPrimary : _theme.TextSecondary;
            TextRenderer.DrawText(e.Graphics, e.SubItem?.Text ?? "", lv.Font, textRect, fg, flags);
        };
    }

    private void SelectFolderAndScan()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = L.Get("Boyut analizi yapılacak klasörü seçin", "Select a folder to analyze disk usage"),
            UseDescriptionForTitle = true
        };

        if (!string.IsNullOrEmpty(_currentScanPath) && Directory.Exists(_currentScanPath))
        {
            dlg.InitialDirectory = _currentScanPath;
        }

        if (dlg.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(dlg.SelectedPath))
        {
            _ = StartScanAsync(dlg.SelectedPath);
        }
    }

    private void RescanCurrent()
    {
        if (!string.IsNullOrEmpty(_currentScanPath) && Directory.Exists(_currentScanPath))
        {
            _ = StartScanAsync(_currentScanPath);
        }
    }

    private void CancelScan()
    {
        _scanCts?.Cancel();
    }

    private void ElevateToAdmin()
    {
        if (_isAdmin) return;
        if (ShellHelper.RestartAsAdmin())
        {
            Close();
        }
    }

    private void ShowSettingsDialog()
    {
        using var dlg = new SettingsForm(_settings, _theme, ApplySettingsToUI);
        dlg.ShowDialog(this);
    }

    private void ShowAboutDialog()
    {
        using var dlg = new AboutForm(_theme, _brandLogoImage);
        dlg.ShowDialog(this);
    }

    private void ShowBenchmarkDialog()
    {
        using var dlg = new BenchmarkForm(_theme, _currentScanPath);
        dlg.ShowDialog(this);
    }

    private void ApplySettingsToUI()
    {
        L.CurrentLanguage = _settings.Language;

        _miInlineBars.Checked = _settings.ShowInlineBars;
        _miPercentRoot.Checked = _settings.PercentRelativeToRoot;
        _miShowRightPanel.Checked = _settings.ShowRightPanel;
        _miDarkTheme.Checked = _settings.IsDarkTheme;

        _treeListView.ShowInlineBars = _settings.ShowInlineBars;
        _treeListView.PercentRelativeToRoot = _settings.PercentRelativeToRoot;
        _splitContainer.Panel2Collapsed = !_settings.ShowRightPanel;
        SetSizeUnit(_settings.DefaultSizeUnit);
        ApplyTheme(_settings.IsDarkTheme);
        ApplyLanguageToUI();
    }

    private void ApplyLanguageToUI()
    {
        Text = _isAdmin
            ? L.Get("DiskLoom (Yönetici • NTFS MFT)", "DiskLoom (Admin • NTFS MFT)")
            : "DiskLoom";

        _btnSelectFolder.Text = L.Get("Klasör Seç", "Select Folder");
        _btnAi.Text = L.Get("AI Analiz", "AI Insights");
        _btnAdmin.Text = L.Get("Yönetici", "Admin");
        _searchBox.Placeholder = L.Get("Ara veya filtrele (*.mp4, bin)...", "Search or filter (*.mp4, bin)...");

        _toolTip.SetToolTip(_btnMenu, L.Get("Menü (Dosya, Görünüm, Sırala, Ayarlar)", "Menu (File, View, Sort, Settings)"));
        _toolTip.SetToolTip(_btnSelectFolder, L.Get("Klasör Seç ve Tara (Ctrl+O)", "Select Folder & Scan (Ctrl+O)"));
        _toolTip.SetToolTip(_btnRefresh, L.Get("Yeniden Tara (F5)", "Rescan (F5)"));
        _toolTip.SetToolTip(_btnStop, L.Get("Taramayı Durdur (Esc)", "Stop Scan (Esc)"));
        _toolTip.SetToolTip(_btnAi, L.Get("Akıllı Yerel Analiz — Gereksiz Dosyalar & Temizlik Önerileri", "Local Smart Insights — Cleanup & Duplicates"));
        _toolTip.SetToolTip(_btnBenchmark, L.Get("Disk Hız Testi (Benchmark)", "Disk Speed Benchmark"));
        _toolTip.SetToolTip(_btnAdmin, L.Get("Yönetici Olarak Yeniden Başlat (Ultra Hızlı NTFS MFT)", "Restart as Administrator (Ultra-Fast NTFS MFT)"));
        _toolTip.SetToolTip(_btnSettings, L.Get("Ayarlar (Ctrl+,)", "Settings (Ctrl+,)"));
        _toolTip.SetToolTip(_btnTheme, _isDarkTheme
            ? L.Get("Açık Temaya Geç (Ctrl+D)", "Switch to Light Theme (Ctrl+D)")
            : L.Get("Koyu Temaya Geç (Ctrl+D)", "Switch to Dark Theme (Ctrl+D)"));
        _toolTip.SetToolTip(_btnMin, L.Get("Simge Durumuna Küçült", "Minimize"));
        _toolTip.SetToolTip(_btnMax, L.Get("Ekranı Kapla / Geri Yükle", "Maximize / Restore"));
        _toolTip.SetToolTip(_btnClose, L.Get("Kapat", "Close"));

        if (_treeListView.RootNode == null)
        {
            _lblPath.Text = L.Get(
                "Taramak için yukarıdan bir sürücü kartına tıklayın veya klasör seçin",
                "Click a drive card above or select a folder to start scanning");
            if (!_isScanning)
            {
                _statusBar.UpdateText(L.Get("Hazır", "Ready"));
            }
        }
        else if (_treeListView.SelectedNode != null)
        {
            OnSelectedNodeChanged(_treeListView.SelectedNode);
        }

        int prevUnitIdx = _segUnits.SelectedIndex;
        _segUnits.SetItems(L.Get("Oto", "Auto"), "KB", "MB", "GB", "%");
        _segUnits.SelectedIndex = Math.Clamp(prevUnitIdx, 0, 4);

        int prevExpIdx = _segExpand.SelectedIndex;
        _segExpand.SetItems("1", "2", "3", L.Get("Tümü", "All"));
        _segExpand.SelectedIndex = Math.Clamp(prevExpIdx, 0, 3);

        int prevTabIdx = _tabStrip.SelectedIndex;
        _tabStrip.SetTabs(
            L.Get("Ağaç Haritası", "Treemap"),
            L.Get("Grafik", "Chart"),
            L.Get("Uzantılar", "Extensions"),
            L.Get("En Büyük 100", "Top 100"));
        _tabStrip.SelectedIndex = Math.Clamp(prevTabIdx, 0, 3);

        if (_lvExtensions.Columns.Count >= 5)
        {
            _lvExtensions.Columns[0].Text = L.Get("Uzantı", "Extension");
            _lvExtensions.Columns[1].Text = L.Get("Kategori", "Category");
            _lvExtensions.Columns[2].Text = L.Get("Boyut", "Size");
            _lvExtensions.Columns[3].Text = L.Get("Yüzde", "Percent");
            _lvExtensions.Columns[4].Text = L.Get("Dosya", "Files");
        }
        if (_lvTopFiles.Columns.Count >= 4)
        {
            _lvTopFiles.Columns[0].Text = L.Get("Dosya Adı", "File Name");
            _lvTopFiles.Columns[1].Text = L.Get("Boyut", "Size");
            _lvTopFiles.Columns[2].Text = L.Get("Yüzde", "Percent");
            _lvTopFiles.Columns[3].Text = L.Get("Klasör Yolu", "Folder Path");
        }

        _appMenu.Items.Clear();
        BuildAppMenu();
        _appMenu.Renderer = new ModernMenuRenderer(_theme);

        PopulateContextMenuItems();
        _nodeContextMenu.Renderer = new ModernMenuRenderer(_theme);

        _driveCards.RefreshDrives();
        _treeListView.ApplyLanguage();
        if (_treeListView.RootNode != null && _insightsLanguage != L.CurrentLanguage)
        {
            StartBackgroundInsights(_treeListView.RootNode);
        }
        _relayoutHeader?.Invoke();
        Invalidate(true);
    }

    private void InvalidateInsightsCache()
    {
        try { _insightsCts?.Cancel(); } catch { }
        _insightsCts?.Dispose();
        _insightsCts = null;
        _insightsPrecomputeTask = null;
        _insightsLanguage = null;
    }

    private void StartBackgroundInsights(FileSystemNode root)
    {
        InvalidateInsightsCache();
        var cts = new CancellationTokenSource();
        _insightsCts = cts;
        _insightsLanguage = L.CurrentLanguage;
        var token = cts.Token;

        _insightsPrecomputeTask = Task.Run<SmartInsightsReport?>(() =>
        {
            if (token.IsCancellationRequested) return null;
            return SmartInsightsAnalyzer.Analyze(root, token);
        }, token);
    }

    private void ShowAiInsights()
    {
        var root = _treeListView.RootNode;
        if (root == null)
        {
            MessageBox.Show(
                L.Get("Akıllı analiz için önce bir sürücü veya klasör tarayın.", "Please scan a drive or folder before running Smart Insights."),
                L.Get("DiskLoom AI Analiz", "DiskLoom AI Insights"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        if (_insightsPrecomputeTask == null ||
            _insightsPrecomputeTask.IsFaulted ||
            _insightsPrecomputeTask.IsCanceled ||
            _insightsLanguage != L.CurrentLanguage)
        {
            StartBackgroundInsights(root);
        }

        using var dlg = new AiInsightsForm(
            _insightsPrecomputeTask!,
            _theme,
            refreshReportAsync: () =>
            {
                if (_treeListView.RootNode == null) return Task.FromResult<SmartInsightsReport?>(null);
                StartBackgroundInsights(_treeListView.RootNode);
                return _insightsPrecomputeTask!;
            },
            onRevealNode: node =>
            {
                _treeListView.SelectAndRevealNode(node);
            },
            onDeleteNodeAsync: node => DeleteNodeWithConfirmationAsync(node),
            onDeleteBatchAsync: nodes => DeleteNodesBatchWithConfirmationAsync(nodes));
        dlg.ShowDialog(this);
    }

    private async Task<int> DeleteNodesBatchWithConfirmationAsync(IReadOnlyList<FileSystemNode> nodes)
    {
        var valid = nodes.Where(n => n.Parent != null).ToList();
        if (valid.Count == 0) return 0;

        long totalBytes = valid.Sum(n => n.Size);
        var confirm = MessageBox.Show(
            L.Get(
                $"Seçili {valid.Count} öğeyi (Toplam: {SizeFormatter.FormatAuto(totalBytes)}) kalıcı olarak hızlı silmek istediğinize emin misiniz?\n\nKullanımdaki kilitli dosyalar otomatik atlanacaktır.",
                $"Are you sure you want to permanently fast-delete {valid.Count} selected items (Total: {SizeFormatter.FormatAuto(totalBytes)})?\n\nLocked files in use will be skipped automatically."),
            L.Get("Hızlı Toplu Silme Onayı", "Fast Batch Delete Confirmation"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.Yes) return 0;

        _statusBar.IsBusy = true;
        int cleanedItems = 0;
        int totalDeletedFiles = 0;
        int totalSkipped = 0;
        long totalFreed = 0;

        try
        {
            for (int i = 0; i < valid.Count; i++)
            {
                var node = valid[i];
                int idx = i + 1;
                var progress = new Progress<FastDeleteProgress>(p =>
                {
                    _statusBar.UpdateText(
                        L.Get($"Hızlı siliniyor ({idx}/{valid.Count}): {node.Name}", $"Fast deleting ({idx}/{valid.Count}): {node.Name}"),
                        L.Get(
                            $"Silinen: {totalDeletedFiles + p.DeletedFiles:N0} dosya  •  Açılan: {SizeFormatter.FormatAuto(totalFreed + p.FreedBytes)}",
                            $"Deleted: {totalDeletedFiles + p.DeletedFiles:N0} files  •  Freed: {SizeFormatter.FormatAuto(totalFreed + p.FreedBytes)}"));
                });

                var res = await FastDeleter.DeleteAsync(node.FullPath, progress);
                totalDeletedFiles += res.DeletedFiles;
                totalSkipped += res.SkippedCount;
                totalFreed += res.FreedBytes;

                if (res.RootDeleted)
                {
                    node.RemoveFromParent();
                    cleanedItems++;
                }
                else if (res.AnyDeleted)
                {
                    node.ApplyPartialCleanup(res.FreedBytes, res.DeletedFiles, res.DeletedDirs);
                    cleanedItems++;
                }
            }
        }
        finally
        {
            _statusBar.IsBusy = false;
        }

        if (cleanedItems > 0)
        {
            _treeListView.RefreshTree();
            InvalidateInsightsCache();
            if (_treeListView.RootNode != null)
            {
                OnSelectedNodeChanged(_treeListView.RootNode);
            }
            _driveCards.RefreshDrives();

            string skipNote = totalSkipped > 0
                ? L.Get($" ({totalSkipped:N0} kullanımdaki öğe atlandı)", $" ({totalSkipped:N0} locked items skipped)")
                : "";
            _statusBar.UpdateText(L.Get(
                $"Hızlı temizlik tamamlandı: {totalDeletedFiles:N0} dosya silindi • {SizeFormatter.FormatAuto(totalFreed)} açıldı{skipNote}.",
                $"Fast cleanup complete: {totalDeletedFiles:N0} files deleted • {SizeFormatter.FormatAuto(totalFreed)} freed{skipNote}."));
        }
        else if (totalSkipped > 0)
        {
            MessageBox.Show(
                L.Get(
                    "Seçili öğeler başka programlar tarafından kullanıldığı veya yetki gerektiği için silinemedi.",
                    "Selected items could not be deleted because they are in use or require elevated permissions."),
                L.Get("Silme Bilgisi", "Delete Info"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        return cleanedItems;
    }

    private async Task StartScanAsync(string path)
    {
        if (_isScanning)
        {
            _scanCts?.Cancel();
            return;
        }

        if (!Directory.Exists(path))
        {
            MessageBox.Show(
                L.Get($"Klasör bulunamadı:\n{path}", $"Folder not found:\n{path}"),
                L.Get("Uyarı", "Warning"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        // Release previous scan tree immediately before starting a new scan to avoid double RAM peak
        InvalidateInsightsCache();
        _treeListView.SetRootNode(null);
        DiskScanner.ReclaimMemoryToOS();

        _currentScanPath = path;
        _settings.LastScannedPath = path;
        _settings.Save();
        _driveCards.SetActivePath(path);
        _isScanning = true;
        _btnRefresh.Enabled = false;
        _btnStop.Enabled = true;
        _btnAi.Enabled = false;
        _statusBar.IsBusy = true;
        _statusBar.UpdateText(L.Get($"Taranıyor: {path}", $"Scanning: {path}"), "");
        _lblPath.Text = path;
        _lblPathStats.Text = L.Get("Taranıyor...", "Scanning...");

        _scanCts = new CancellationTokenSource();
        var progress = new Progress<ScanProgress>(p =>
        {
            if (!_isScanning) return;

            _statusBar.UpdateText(
                L.Get($"Taranıyor: {p.CurrentPath}", $"Scanning: {p.CurrentPath}"),
                L.Get(
                    $"Dosya: {p.ScannedFiles:N0}  •  Klasör: {p.ScannedFolders:N0}  •  Toplam: {SizeFormatter.FormatAuto(p.TotalBytes)}  •  {p.Elapsed.TotalSeconds:F1} sn",
                    $"Files: {p.ScannedFiles:N0}  •  Folders: {p.ScannedFolders:N0}  •  Total: {SizeFormatter.FormatAuto(p.TotalBytes)}  •  {p.Elapsed.TotalSeconds:F1} s"));
            _lblPathStats.Text = L.Get(
                $"Taranıyor... {SizeFormatter.FormatAuto(p.TotalBytes)} ({p.ScannedFiles:N0} dosya)",
                $"Scanning... {SizeFormatter.FormatAuto(p.TotalBytes)} ({p.ScannedFiles:N0} files)");

            if (p.LiveTopEntries != null && p.LiveTopEntries.Count > 0)
            {
                var liveRoot = new FileSystemNode
                {
                    Name = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : path,
                    FullPath = path,
                    IsDirectory = true,
                    Size = p.TotalBytes,
                    AllocatedSize = p.LiveTopEntries.Sum(e => e.AllocatedSize),
                    FileCount = (int)Math.Min(int.MaxValue, p.ScannedFiles),
                    FolderCount = (int)Math.Min(int.MaxValue, p.ScannedFolders),
                    IsExpanded = true
                };

                var liveFiles = new List<FileEntry>();
                foreach (var entry in p.LiveTopEntries)
                {
                    if (entry.IsDirectory)
                    {
                        liveRoot.AddSubDir(new FileSystemNode
                        {
                            Name = entry.Name,
                            FullPath = entry.FullPath,
                            IsDirectory = true,
                            Size = entry.Size,
                            AllocatedSize = entry.AllocatedSize,
                            FileCount = entry.FileCount,
                            FolderCount = entry.FolderCount,
                            LastModified = entry.LastModified,
                            Parent = liveRoot
                        });
                    }
                    else
                    {
                        liveFiles.Add(new FileEntry(entry.Name, entry.Size, entry.LastModified.Ticks));
                    }
                }
                if (liveFiles.Count > 0)
                {
                    liveRoot.SetFiles(liveFiles.ToArray());
                }

                liveRoot.SortTree(_treeListView.CurrentSortColumn, _treeListView.SortAscending);
                _treeListView.SetRootNode(liveRoot);
            }
        });

        try
        {
            var result = await _scanner.ScanAsync(path, progress, _scanCts.Token);

            if (result.WasCancelled)
            {
                _statusBar.UpdateText(L.Get("Tarama kullanıcı tarafından durduruldu.", "Scan stopped by user."));
            }
            else
            {
                _treeListView.SetRootNode(result.RootNode);
                if (_treeListView.CurrentSortColumn != SortColumn.Size || _treeListView.SortAscending)
                {
                    _treeListView.SortBy(_treeListView.CurrentSortColumn, _treeListView.SortAscending);
                }
                _treeListView.ExpandToLevel(1);
                OnSelectedNodeChanged(result.RootNode);
                StartBackgroundInsights(result.RootNode);

                string deniedNote = result.AccessDeniedCount > 0
                    ? L.Get($"  •  Erişim engelli: {result.AccessDeniedCount:N0}", $"  •  Access denied: {result.AccessDeniedCount:N0}")
                    : "";
                _statusBar.UpdateText(
                    L.Get($"Tamamlandı [{result.EngineUsed}]: {path}", $"Completed [{result.EngineUsed}]: {path}"),
                    L.Get(
                        $"Dosya: {result.RootNode.FileCount:N0}  •  Klasör: {result.RootNode.FolderCount:N0}  •  Toplam: {SizeFormatter.FormatAuto(result.RootNode.Size)}  •  {result.Elapsed.TotalSeconds:F2} sn{deniedNote}",
                        $"Files: {result.RootNode.FileCount:N0}  •  Folders: {result.RootNode.FolderCount:N0}  •  Total: {SizeFormatter.FormatAuto(result.RootNode.Size)}  •  {result.Elapsed.TotalSeconds:F2} s{deniedNote}"));
            }
        }
        catch (Exception ex)
        {
            _statusBar.UpdateText(L.Get("Tarama hatası.", "Scan error."));
            MessageBox.Show(
                L.Get($"Tarama sırasında hata oluştu:\n{ex.Message}", $"An error occurred during scan:\n{ex.Message}"),
                L.Get("Hata", "Error"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        finally
        {
            _isScanning = false;
            _btnRefresh.Enabled = !string.IsNullOrEmpty(_currentScanPath);
            _btnStop.Enabled = false;
            _btnAi.Enabled = _treeListView.RootNode != null;
            _statusBar.IsBusy = false;
            _scanCts?.Dispose();
            _scanCts = null;
            _driveCards.RefreshDrives();
        }
    }

    private void OnSelectedNodeChanged(FileSystemNode? node)
    {
        if (node == null)
        {
            _lblPath.Text = L.Get("Seçili öğe yok", "No item selected");
            _lblPathStats.Text = "";
            _treemap.SetNode(null);
            _pieChart.SetNode(null);
            _lvExtensions.Items.Clear();
            _lvTopFiles.Items.Clear();
            return;
        }

        _lblPath.Text = node.FullPath;
        _lblPathStats.Text = node.IsDirectory
            ? L.Get(
                $"{SizeFormatter.FormatAuto(node.Size)}  •  {node.FileCount:N0} dosya, {node.FolderCount:N0} klasör",
                $"{SizeFormatter.FormatAuto(node.Size)}  •  {node.FileCount:N0} files, {node.FolderCount:N0} folders")
            : L.Get(
                $"{SizeFormatter.FormatAuto(node.Size)}  (Ayrılan: {SizeFormatter.FormatAuto(node.AllocatedSize)})",
                $"{SizeFormatter.FormatAuto(node.Size)}  (Allocated: {SizeFormatter.FormatAuto(node.AllocatedSize)})");

        var visualTarget = node.IsDirectory ? node : (node.Parent ?? node);
        _treemap.SetNode(visualTarget);
        _pieChart.SetNode(visualTarget);
        PopulateExtensions(visualTarget);
        PopulateTopFiles(visualTarget);
    }

    private void PopulateExtensions(FileSystemNode node)
    {
        _lvExtensions.BeginUpdate();
        _lvExtensions.Items.Clear();

        var stats = node.GetExtensionStats();
        long totalSize = Math.Max(1, node.Size);

        foreach (var s in stats.Take(200))
        {
            double pct = (double)s.TotalSize / totalSize * 100.0;
            var item = new ListViewItem(s.Extension) { Tag = s.Color };
            item.SubItems.Add(s.Category);
            item.SubItems.Add(SizeFormatter.FormatAuto(s.TotalSize));
            item.SubItems.Add($"{pct:F1}%");
            item.SubItems.Add(s.FileCount.ToString("N0"));
            _lvExtensions.Items.Add(item);
        }

        _lvExtensions.EndUpdate();
    }

    private void PopulateTopFiles(FileSystemNode node)
    {
        _lvTopFiles.BeginUpdate();
        _lvTopFiles.Items.Clear();

        var topFiles = node.GetTopFiles(100);
        long totalSize = Math.Max(1, node.Size);

        foreach (var file in topFiles)
        {
            double pct = (double)file.Size / totalSize * 100.0;
            var item = new ListViewItem(file.Name) { Tag = file };
            item.SubItems.Add(SizeFormatter.FormatAuto(file.Size));
            item.SubItems.Add($"{pct:F1}%");
            item.SubItems.Add(Path.GetDirectoryName(file.FullPath) ?? "");
            _lvTopFiles.Items.Add(item);
        }

        _lvTopFiles.EndUpdate();
    }

    private void SetSizeUnit(SizeUnit unit)
    {
        _treeListView.SizeUnit = unit;
        int segIdx = unit switch
        {
            SizeUnit.Auto => 0,
            SizeUnit.KB => 1,
            SizeUnit.MB => 2,
            SizeUnit.GB => 3,
            SizeUnit.Percent => 4,
            _ => -1
        };
        if (segIdx >= 0 && _segUnits.SelectedIndex != segIdx)
        {
            _segUnits.SelectedIndex = segIdx;
        }
        _treeListView.Invalidate();
    }

    private async Task<bool> DeleteNodeWithConfirmationAsync(FileSystemNode node)
    {
        if (node.Parent == null)
        {
            MessageBox.Show(
                L.Get("Kök klasör buradan silinemez.", "The root folder cannot be deleted from here."),
                L.Get("Bilgi", "Info"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return false;
        }

        string kindTr = node.IsDirectory ? "klasörü ve içindeki tüm dosyaları" : "dosyayı";
        string kindEn = node.IsDirectory ? "folder and all its contents" : "file";
        var confirm = MessageBox.Show(
            L.Get(
                $"Şu {kindTr} kalıcı olarak hızlı silmek istediğinize emin misiniz?\n\n{node.FullPath}\nBoyut: {SizeFormatter.FormatAuto(node.Size)}\n\n(Geri Dönüşüm Kutusu'na gitmez; kullanımdaki kilitli dosyalar otomatik atlanır.)",
                $"Are you sure you want to permanently fast-delete this {kindEn}?\n\n{node.FullPath}\nSize: {SizeFormatter.FormatAuto(node.Size)}\n\n(Bypasses Recycle Bin; locked files in use are skipped automatically.)"),
            L.Get("Hızlı Kalıcı Silme Onayı", "Fast Permanent Delete"),
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);

        if (confirm != DialogResult.Yes) return false;

        _statusBar.IsBusy = true;
        var progress = new Progress<FastDeleteProgress>(p =>
        {
            _statusBar.UpdateText(
                L.Get($"Hızlı siliniyor: {node.Name}", $"Fast deleting: {node.Name}"),
                L.Get(
                    $"Silinen: {p.DeletedFiles:N0} dosya  •  Açılan: {SizeFormatter.FormatAuto(p.FreedBytes)}",
                    $"Deleted: {p.DeletedFiles:N0} files  •  Freed: {SizeFormatter.FormatAuto(p.FreedBytes)}"));
        });

        FastDeleteResult res;
        try
        {
            res = await FastDeleter.DeleteAsync(node.FullPath, progress);
        }
        finally
        {
            _statusBar.IsBusy = false;
        }

        if (res.RootDeleted || res.AnyDeleted)
        {
            var parent = node.Parent;
            if (res.RootDeleted)
            {
                node.RemoveFromParent();
            }
            else
            {
                node.ApplyPartialCleanup(res.FreedBytes, res.DeletedFiles, res.DeletedDirs);
            }

            _treeListView.RefreshTree();
            InvalidateInsightsCache();
            if (res.RootDeleted && parent != null)
            {
                _treeListView.SelectAndRevealNode(parent);
            }
            else if (!res.RootDeleted)
            {
                OnSelectedNodeChanged(node);
            }
            _driveCards.RefreshDrives();

            string skipNote = res.SkippedCount > 0
                ? L.Get($" ({res.SkippedCount:N0} kullanımdaki öğe atlandı)", $" ({res.SkippedCount:N0} locked items skipped)")
                : "";
            _statusBar.UpdateText(L.Get(
                $"Silindi: {node.Name} — {res.DeletedFiles:N0} dosya ({SizeFormatter.FormatAuto(res.FreedBytes)}){skipNote}",
                $"Deleted: {node.Name} — {res.DeletedFiles:N0} files ({SizeFormatter.FormatAuto(res.FreedBytes)}){skipNote}"));
            return true;
        }
        else
        {
            MessageBox.Show(
                L.Get(
                    "Öğe silinemedi. Dosya başka bir program tarafından kullanılıyor olabilir veya yönetici yetkisi gerekebilir.",
                    "Could not delete item. The file may be in use by another program or require administrator privileges."),
                L.Get("Silme Hatası", "Delete Error"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return false;
        }
    }

    private void ExportCsv()
    {
        if (_treeListView.RootNode == null)
        {
            MessageBox.Show(
                L.Get("Dışa aktarılacak tarama sonucu yok.", "No scan results to export."),
                L.Get("Bilgi", "Info"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = L.Get("CSV Dosyası (*.csv)|*.csv", "CSV File (*.csv)|*.csv"),
            FileName = $"DiskLoomReport_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };

        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            ReportExporter.ExportCsv(_treeListView.RootNode, sfd.FileName);
            _statusBar.UpdateText(L.Get($"CSV raporu kaydedildi: {sfd.FileName}", $"CSV report saved: {sfd.FileName}"));
        }
    }

    private void ExportHtml()
    {
        if (_treeListView.RootNode == null)
        {
            MessageBox.Show(
                L.Get("Dışa aktarılacak tarama sonucu yok.", "No scan results to export."),
                L.Get("Bilgi", "Info"),
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Filter = L.Get("HTML Raporu (*.html)|*.html", "HTML Report (*.html)|*.html"),
            FileName = $"DiskLoomReport_{DateTime.Now:yyyyMMdd_HHmm}.html"
        };

        if (sfd.ShowDialog(this) == DialogResult.OK)
        {
            ReportExporter.ExportHtml(_treeListView.RootNode, sfd.FileName);
            _statusBar.UpdateText(L.Get($"HTML raporu kaydedildi: {sfd.FileName}", $"HTML report saved: {sfd.FileName}"));
        }
    }

    private void ApplyTheme(bool dark)
    {
        _isDarkTheme = dark;
        _theme = dark ? ThemePalette.Dark : ThemePalette.Light;

        if (IsHandleCreated)
        {
            DwmHelper.ApplyWindows11Chrome(Handle, _theme, useAcrylic: true);
        }

        var renderer = new ModernMenuRenderer(_theme);
        _appMenu.Renderer = renderer;
        _nodeContextMenu.Renderer = renderer;

        BackColor = _theme.WindowBg;
        ForeColor = _theme.TextPrimary;

        _headerBar.BackColor = _theme.SurfaceBg;
        _driveRibbon.BackColor = _theme.WindowBg;
        _subBar.BackColor = _theme.WindowBg;
        _bodyContainer.BackColor = _theme.WindowBg;
        _splitContainer.BackColor = _theme.WindowBg;
        _leftCard.ApplyTheme(_theme);
        _rightCard.ApplyTheme(_theme);
        _tabContentHost.BackColor = _theme.CardBg;

        _btnMenu.ApplyTheme(_theme);
        _btnSelectFolder.ApplyTheme(_theme);
        _btnRefresh.ApplyTheme(_theme);
        _btnStop.ApplyTheme(_theme);
        _btnAi.ApplyTheme(_theme);
        _btnBenchmark.ApplyTheme(_theme);
        _btnAdmin.ApplyTheme(_theme);
        _btnSettings.ApplyTheme(_theme);
        _btnTheme.ApplyTheme(_theme);
        _btnMin.ApplyTheme(_theme);
        _btnMax.ApplyTheme(_theme);
        _btnClose.ApplyTheme(_theme);
        _btnTheme.IconKind = dark ? ButtonIcon.Sun : ButtonIcon.Moon;
        _toolTip.SetToolTip(_btnTheme, dark
            ? L.Get("Açık Temaya Geç (Ctrl+D)", "Switch to Light Theme (Ctrl+D)")
            : L.Get("Koyu Temaya Geç (Ctrl+D)", "Switch to Dark Theme (Ctrl+D)"));
        _searchBox.ApplyTheme(_theme);
        _driveCards.ApplyTheme(_theme);
        _segUnits.ApplyTheme(_theme);
        _segExpand.ApplyTheme(_theme);
        _tabStrip.ApplyTheme(_theme);
        _statusBar.ApplyTheme(_theme);

        _brandTitle.ForeColor = _theme.TextPrimary;
        _lblPath.ForeColor = _theme.TextPrimary;
        _lblPathStats.ForeColor = _theme.TextSecondary;

        _treeListView.IsDarkTheme = dark;
        _treemap.IsDarkTheme = dark;
        _pieChart.IsDarkTheme = dark;

        _lvExtensions.BackColor = _theme.CardBg;
        _lvExtensions.ForeColor = _theme.TextPrimary;
        _lvExtensions.ApplyScrollBarTheme(dark);
        _lvTopFiles.BackColor = _theme.CardBg;
        _lvTopFiles.ForeColor = _theme.TextPrimary;
        _lvTopFiles.ApplyScrollBarTheme(dark);

        Invalidate(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape && _isScanning)
        {
            CancelScan();
            return true;
        }
        if (keyData == (Keys.Control | Keys.O))
        {
            SelectFolderAndScan();
            return true;
        }
        if (keyData == Keys.F5 && !_isScanning)
        {
            RescanCurrent();
            return true;
        }
        if (keyData == (Keys.Control | Keys.D))
        {
            _miDarkTheme.Checked = !_isDarkTheme;
            _settings.IsDarkTheme = _isDarkTheme;
            _settings.Save();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Oemcomma))
        {
            ShowSettingsDialog();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _scanCts?.Cancel();
        InvalidateInsightsCache();
        _toolTip.Dispose();
        _brandLogoImage?.Dispose();
        if (_smallIconHandle != IntPtr.Zero) { DestroyIcon(_smallIconHandle); _smallIconHandle = IntPtr.Zero; }
        if (_bigIconHandle != IntPtr.Zero) { DestroyIcon(_bigIconHandle); _bigIconHandle = IntPtr.Zero; }
        base.OnFormClosing(e);
    }
}
