using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using DiskLoom.Models;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public sealed class SettingsForm : Form
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private readonly AppSettings _settings;
    private readonly Action _onSettingsChanged;
    private ThemePalette _theme;

    private readonly Panel _titleBar = new();
    private readonly Label _lblTitle = new();
    private readonly WindowCaptionButton _btnClose = new() { Kind = CaptionButtonKind.Close };

    private readonly ModernTabStrip _tabStrip = new();
    private readonly Panel _contentHost = new();
    private int _activeTab;

    public SettingsForm(AppSettings settings, ThemePalette theme, Action onSettingsChanged)
    {
        _settings = settings;
        _theme = theme;
        _onSettingsChanged = onSettingsChanged;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(640, 520);
        MinimumSize = new Size(560, 460);
        BackColor = _theme.WindowBg;
        ForeColor = _theme.TextPrimary;
        Font = new Font("Segoe UI", 9F);
        DoubleBuffered = true;
        ShowInTaskbar = false;
        Padding = new Padding(1);

        BuildChrome();
        ApplyLocalThemeAndLanguage();
        RenderActiveTab();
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
            Close();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void StartDrag(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
    }

    private void BuildChrome()
    {
        _titleBar.Dock = DockStyle.Top;
        _titleBar.Height = 46;
        _titleBar.MouseDown += StartDrag;
        _titleBar.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.SubtleDivider);
            e.Graphics.DrawLine(pen, 0, _titleBar.Height - 1, _titleBar.Width, _titleBar.Height - 1);
        };

        _lblTitle.Font = new Font("Segoe UI Semibold", 10.5F);
        _lblTitle.AutoSize = true;
        _lblTitle.Location = new Point(16, 13);
        _lblTitle.BackColor = Color.Transparent;
        _lblTitle.MouseDown += StartDrag;

        _btnClose.Dock = DockStyle.Right;
        _btnClose.Width = 46;
        _btnClose.Click += (_, _) => Close();

        _titleBar.Controls.Add(_lblTitle);
        _titleBar.Controls.Add(_btnClose);

        _tabStrip.Dock = DockStyle.Top;
        _tabStrip.SelectedIndexChanged += (_, _) =>
        {
            _activeTab = _tabStrip.SelectedIndex;
            RenderActiveTab();
        };

        _contentHost.Dock = DockStyle.Fill;
        _contentHost.Padding = new Padding(18, 14, 18, 14);
        _contentHost.Resize += (_, _) => LayoutContentCards();

        Controls.Add(_contentHost);
        Controls.Add(_tabStrip);
        Controls.Add(_titleBar);
    }

    private void ApplyLocalThemeAndLanguage()
    {
        _theme = _settings.IsDarkTheme ? ThemePalette.Dark : ThemePalette.Light;
        if (IsHandleCreated)
        {
            DwmHelper.ApplyWindows11Chrome(Handle, _theme, useAcrylic: true);
        }

        BackColor = _theme.WindowBg;
        ForeColor = _theme.TextPrimary;
        _titleBar.BackColor = _theme.SurfaceBg;
        _lblTitle.ForeColor = _theme.TextPrimary;
        _lblTitle.Text = L.Get("DiskLoom  •  Ayarlar", "DiskLoom  •  Settings");
        _btnClose.ApplyTheme(_theme);

        int prevIdx = _activeTab;
        _tabStrip.ApplyTheme(_theme);
        _tabStrip.SetTabs(
            L.Get("Genel", "General"),
            L.Get("Görünüm", "Appearance"));
        _tabStrip.SelectedIndex = Math.Clamp(prevIdx, 0, 1);

        _contentHost.BackColor = _theme.WindowBg;
        Invalidate(true);
    }

    private void NotifyChange()
    {
        _settings.Save();
        _onSettingsChanged();
        ApplyLocalThemeAndLanguage();
        RenderActiveTab();
    }

    private void LayoutContentCards()
    {
        int cardW = Math.Max(360, _contentHost.ClientSize.Width - 36);
        foreach (Control c in _contentHost.Controls)
        {
            c.Width = cardW;
            c.Invalidate();
        }
    }

    private void RenderActiveTab()
    {
        _contentHost.SuspendLayout();
        _contentHost.Controls.Clear();

        int y = 12;
        int w = Math.Max(360, _contentHost.ClientSize.Width - 36);

        if (_activeTab == 0)
        {
            // TAB 0: GENERAL
            var langCard = CreateSettingCard(
                L.Get("Uygulama Dili", "Application Language"),
                L.Get("Arayüz, menüler ve sütun başlıklarının görüntüleme dili.", "Display language for menus, labels, and column headers."),
                w);
            var segLang = new SegmentedControl();
            segLang.SetItems("Türkçe", "English");
            segLang.ApplyTheme(_theme);
            segLang.SelectedIndex = L.IsEnglish ? 1 : 0;
            segLang.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            segLang.Location = new Point(langCard.Width - segLang.Width - 14, (langCard.Height - segLang.Height) / 2);
            segLang.SelectedIndexChanged += (_, _) =>
            {
                string nextLang = segLang.SelectedIndex == 1 ? "en" : "tr";
                if (!string.Equals(_settings.Language, nextLang, StringComparison.OrdinalIgnoreCase))
                {
                    _settings.Language = nextLang;
                    L.CurrentLanguage = nextLang;
                    if (AppSettings.IsExplorerContextMenuEnabled())
                    {
                        AppSettings.SetExplorerContextMenu(true, nextLang);
                    }
                    NotifyChange();
                }
            };
            langCard.Controls.Add(segLang);
            langCard.Location = new Point(18, y);
            _contentHost.Controls.Add(langCard);
            y += langCard.Height + 10;

            var autoScanCard = CreateToggleCard(
                L.Get("Açılışta Son Konumu Otomatik Tara", "Auto-Scan Last Path on Startup"),
                L.Get("Uygulama açıldığında son taradığınız klasör veya sürücüyü otomatik tarar.", "Automatically resumes scanning the last opened folder or drive at launch."),
                _settings.AutoScanLastPath,
                w,
                val =>
                {
                    _settings.AutoScanLastPath = val;
                    _settings.Save();
                });
            autoScanCard.Location = new Point(18, y);
            _contentHost.Controls.Add(autoScanCard);
            y += autoScanCard.Height + 10;

            var explorerCard = CreateToggleCard(
                L.Get("Windows Gezgini Sağ Tık Menüsü", "Windows Explorer Context Menu"),
                L.Get("Klasörlere ve sürücülere sağ tıklayınca \"DiskLoom ile Tara\" seçeneğini ekler (Yönetici gerekmez).", "Adds \"Scan with DiskLoom\" to folder & drive right-click menus (no admin required)."),
                AppSettings.IsExplorerContextMenuEnabled(),
                w,
                val =>
                {
                    AppSettings.SetExplorerContextMenu(val, _settings.Language);
                });
            explorerCard.Location = new Point(18, y);
            _contentHost.Controls.Add(explorerCard);
        }
        else if (_activeTab == 1)
        {
            // TAB 1: APPEARANCE
            var themeCard = CreateSettingCard(
                L.Get("Tema", "Theme"),
                L.Get("Koyu veya açık Windows 11 Fluent renk teması.", "Dark or Light Windows 11 Fluent color palette."),
                w);
            var segTheme = new SegmentedControl();
            segTheme.SetItems(L.Get("Koyu", "Dark"), L.Get("Açık", "Light"));
            segTheme.ApplyTheme(_theme);
            segTheme.SelectedIndex = _settings.IsDarkTheme ? 0 : 1;
            segTheme.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            segTheme.Location = new Point(themeCard.Width - segTheme.Width - 14, (themeCard.Height - segTheme.Height) / 2);
            segTheme.SelectedIndexChanged += (_, _) =>
            {
                bool dark = segTheme.SelectedIndex == 0;
                if (_settings.IsDarkTheme != dark)
                {
                    _settings.IsDarkTheme = dark;
                    NotifyChange();
                }
            };
            themeCard.Controls.Add(segTheme);
            themeCard.Location = new Point(18, y);
            _contentHost.Controls.Add(themeCard);
            y += themeCard.Height + 10;

            var unitCard = CreateSettingCard(
                L.Get("Varsayılan Boyut Birimi", "Default Size Unit"),
                L.Get("Dosya ve klasör boyutlarının gösterim birimi.", "Display unit for file and folder sizes."),
                w);
            var segUnit = new SegmentedControl();
            segUnit.SetItems(L.Get("Oto", "Auto"), "KB", "MB", "GB", "%");
            segUnit.ApplyTheme(_theme);
            segUnit.SelectedIndex = _settings.DefaultSizeUnit switch
            {
                SizeUnit.KB => 1,
                SizeUnit.MB => 2,
                SizeUnit.GB => 3,
                SizeUnit.Percent => 4,
                _ => 0
            };
            segUnit.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            segUnit.Location = new Point(unitCard.Width - segUnit.Width - 14, (unitCard.Height - segUnit.Height) / 2);
            segUnit.SelectedIndexChanged += (_, _) =>
            {
                _settings.DefaultSizeUnit = segUnit.SelectedIndex switch
                {
                    1 => SizeUnit.KB,
                    2 => SizeUnit.MB,
                    3 => SizeUnit.GB,
                    4 => SizeUnit.Percent,
                    _ => SizeUnit.Auto
                };
                _settings.Save();
                _onSettingsChanged();
            };
            unitCard.Controls.Add(segUnit);
            unitCard.Location = new Point(18, y);
            _contentHost.Controls.Add(unitCard);
            y += unitCard.Height + 10;

            var inlineBarsCard = CreateToggleCard(
                L.Get("Satır İçi Oran Çubukları", "Inline Percentage Bars"),
                L.Get("Ağaç görünümünde klasör adlarının arkasında doluluk çubuklarını gösterir.", "Shows subtle proportional bars behind folder names in the tree view."),
                _settings.ShowInlineBars,
                w,
                val => { _settings.ShowInlineBars = val; _settings.Save(); _onSettingsChanged(); });
            inlineBarsCard.Location = new Point(18, y);
            _contentHost.Controls.Add(inlineBarsCard);
            y += inlineBarsCard.Height + 10;

            var pctRootCard = CreateToggleCard(
                L.Get("Yüzdeyi Kök Klasöre Göre Hesapla", "Calculate Percent Relative to Root"),
                L.Get("Alt klasör yüzdelerini bir üst klasör yerine toplam taranan diske göre hesaplar.", "Shows percentages relative to the scanned root instead of immediate parent."),
                _settings.PercentRelativeToRoot,
                w,
                val => { _settings.PercentRelativeToRoot = val; _settings.Save(); _onSettingsChanged(); });
            pctRootCard.Location = new Point(18, y);
            _contentHost.Controls.Add(pctRootCard);
            y += pctRootCard.Height + 10;

            var rightPanelCard = CreateToggleCard(
                L.Get("Sağ Analiz Panelini Göster", "Show Right Analysis Panel"),
                L.Get("Ağaç Haritası, Grafik, Uzantılar ve En Büyük 100 panelini gösterir.", "Displays the Treemap, Pie Chart, Extensions, and Top 100 side panel."),
                _settings.ShowRightPanel,
                w,
                val => { _settings.ShowRightPanel = val; _settings.Save(); _onSettingsChanged(); });
            rightPanelCard.Location = new Point(18, y);
            _contentHost.Controls.Add(rightPanelCard);
        }

        _contentHost.ResumeLayout();
    }

    private Panel CreateSettingCard(string title, string description, int width)
    {
        var card = new Panel
        {
            Size = new Size(width, 64),
            BackColor = _theme.WindowBg
        };
        card.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var r = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
            using var path = DwmHelper.CreateRoundedRect(r, 9);
            using (var bg = new SolidBrush(_theme.CardBg)) g.FillPath(bg, path);
            using (var pen = new Pen(_theme.Border, 1f)) g.DrawPath(pen, path);

            using var tFont = new Font("Segoe UI Semibold", 9.5F);
            using var dFont = new Font("Segoe UI", 8.3F);

            int textW = Math.Max(140, card.Width - 220);
            TextRenderer.DrawText(g, title, tFont, new Rectangle(14, 10, textW, 20), _theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, description, dFont, new Rectangle(14, 32, textW, 22), _theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        return card;
    }

    private Panel CreateToggleCard(string title, string description, bool initialValue, int width, Action<bool> onChanged)
    {
        var card = CreateSettingCard(title, description, width);
        var seg = new SegmentedControl();
        seg.SetItems(L.Get("Açık", "On"), L.Get("Kapalı", "Off"));
        seg.ApplyTheme(_theme);
        seg.SelectedIndex = initialValue ? 0 : 1;
        seg.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        seg.Location = new Point(card.Width - seg.Width - 14, (card.Height - seg.Height) / 2);
        seg.SelectedIndexChanged += (_, _) => onChanged(seg.SelectedIndex == 0);
        card.Controls.Add(seg);
        return card;
    }
}
