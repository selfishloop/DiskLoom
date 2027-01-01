using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public sealed class AboutForm : Form
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private readonly ThemePalette _theme;
    private readonly Image? _logoImage;
    private readonly string _version;
    private readonly bool _isAdmin;

    private readonly Panel _titleBar = new();
    private readonly Label _lblTitle = new();
    private readonly WindowCaptionButton _btnClose = new() { Kind = CaptionButtonKind.Close };
    private readonly ModernButton _btnUpdate = new();
    private readonly ModernButton _btnOk = new();

    public AboutForm(ThemePalette theme, Image? logoImage)
    {
        _theme = theme;
        _logoImage = logoImage;
        _isAdmin = ShellHelper.IsRunningAsAdmin();
        _version = typeof(AboutForm).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?.Split('+')[0] ?? "0.9.5";

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(420, 428);
        BackColor = _theme.WindowBg;
        ForeColor = _theme.TextPrimary;
        Font = new Font("Segoe UI", 9F);
        DoubleBuffered = true;
        ShowInTaskbar = false;
        Padding = new Padding(1);

        BuildLayout();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DwmHelper.ApplyWindows11Chrome(Handle, _theme, useAcrylic: true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape || keyData == Keys.Enter)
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

    private void BuildLayout()
    {
        _titleBar.Dock = DockStyle.Top;
        _titleBar.Height = 42;
        _titleBar.BackColor = _theme.SurfaceBg;
        _titleBar.MouseDown += StartDrag;
        _titleBar.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.SubtleDivider);
            e.Graphics.DrawLine(pen, 0, _titleBar.Height - 1, _titleBar.Width, _titleBar.Height - 1);
        };

        _lblTitle.Text = L.Get("Hakkında", "About");
        _lblTitle.Font = new Font("Segoe UI Semibold", 10F);
        _lblTitle.ForeColor = _theme.TextPrimary;
        _lblTitle.AutoSize = true;
        _lblTitle.Location = new Point(16, 12);
        _lblTitle.BackColor = Color.Transparent;
        _lblTitle.MouseDown += StartDrag;

        _btnClose.Dock = DockStyle.Right;
        _btnClose.Width = 44;
        _btnClose.ApplyTheme(_theme);
        _btnClose.Click += (_, _) => Close();

        _titleBar.Controls.Add(_lblTitle);
        _titleBar.Controls.Add(_btnClose);

        _btnUpdate.Text = L.Get("Güncellemeleri Denetle", "Check Updates");
        _btnUpdate.Variant = ModernButtonVariant.Secondary;
        _btnUpdate.ApplyTheme(_theme);
        _btnUpdate.Size = new Size(_btnUpdate.CalculatePreferredWidth(148), 32);
        _btnUpdate.Click += async (_, _) =>
        {
            _btnUpdate.Enabled = false;
            try
            {
                await UpdateService.CheckForUpdatesInteractiveAsync(this);
            }
            finally
            {
                if (!IsDisposed) _btnUpdate.Enabled = true;
            }
        };

        _btnOk.Text = L.Get("Tamam", "OK");
        _btnOk.Variant = ModernButtonVariant.Primary;
        _btnOk.Size = new Size(92, 32);
        _btnOk.ApplyTheme(_theme);
        _btnOk.Click += (_, _) => Close();

        int totalBtnW = _btnUpdate.Width + 10 + _btnOk.Width;
        int startX = (Width - totalBtnW) / 2;
        _btnUpdate.Location = new Point(startX, Height - 50);
        _btnOk.Location = new Point(_btnUpdate.Right + 10, Height - 50);

        Controls.Add(_btnUpdate);
        Controls.Add(_btnOk);
        Controls.Add(_titleBar);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (var border = new Pen(_theme.Border, 1f))
        {
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        // Centered 68x68 crisp logo
        int logoSize = 68;
        int logoX = (Width - logoSize) / 2;
        int logoY = 60;
        if (_logoImage != null)
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using var attrs = new ImageAttributes();
            attrs.SetWrapMode(WrapMode.TileFlipXY);
            g.DrawImage(_logoImage, new Rectangle(logoX, logoY, logoSize, logoSize),
                0, 0, _logoImage.Width, _logoImage.Height, GraphicsUnit.Pixel, attrs);
        }

        // App name
        using var nameFont = new Font("Segoe UI Semibold", 16.5F);
        using var pillFont = new Font("Segoe UI Semibold", 8.5F);
        using var tagFont = new Font("Segoe UI", 9F);
        using var keyFont = new Font("Segoe UI", 8.5F);
        using var valFont = new Font("Segoe UI Semibold", 8.5F);
        using var copyFont = new Font("Segoe UI", 8.2F);

        TextRenderer.DrawText(g, "DiskLoom", nameFont,
            new Rectangle(20, logoY + logoSize + 10, Width - 40, 30),
            _theme.TextPrimary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // Version pill (clean spacing below DiskLoom title)
        string verText = $"v{_version}";
        var verSz = TextRenderer.MeasureText(verText, pillFont);
        int pillW = verSz.Width + 16;
        var pillRect = new Rectangle((Width - pillW) / 2, logoY + logoSize + 52, pillW, 22);
        using (var pp = DwmHelper.CreateRoundedRect(pillRect, 10))
        using (var pb = new SolidBrush(Color.FromArgb(_theme.IsDark ? 42 : 28, _theme.Accent)))
        using (var ppen = new Pen(Color.FromArgb(130, _theme.Accent), 1f))
        {
            g.FillPath(pb, pp);
            g.DrawPath(ppen, pp);
        }
        TextRenderer.DrawText(g, verText, pillFont, pillRect,
            _theme.IsDark ? Color.FromArgb(125, 211, 252) : _theme.Accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // Clean 1-line tagline
        string tagline = L.Get(
            "Windows için hızlı disk alanı analizcisi.",
            "Fast disk space analyzer for Windows.");
        TextRenderer.DrawText(g, tagline, tagFont,
            new Rectangle(24, pillRect.Bottom + 8, Width - 48, 22),
            _theme.TextSecondary,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        // Compact metadata card (Developer, Runtime, Mode)
        var infoRect = new Rectangle(32, pillRect.Bottom + 38, Width - 64, 86);
        using (var ip = DwmHelper.CreateRoundedRect(infoRect, 9))
        using (var ib = new SolidBrush(_theme.CardBg))
        using (var ipen = new Pen(_theme.Border, 1f))
        {
            g.FillPath(ib, ip);
            g.DrawPath(ipen, ip);
        }

        string modeVal = _isAdmin
            ? L.Get("Yönetici (NTFS MFT)", "Admin (NTFS MFT)")
            : L.Get("Standart (NT API)", "Standard (NT API)");

        DrawMetaRow(g, infoRect, 0, L.Get("Geliştirici", "Developer"), "Selfishloop", keyFont, valFont);
        DrawMetaRow(g, infoRect, 1, L.Get("Altyapı", "Runtime"), ".NET 8 • Windows 11", keyFont, valFont);
        DrawMetaRow(g, infoRect, 2, L.Get("Tarama Modu", "Scan Mode"), modeVal, keyFont, valFont);

        // Copyright
        TextRenderer.DrawText(g, "© 2026 Selfishloop", copyFont,
            new Rectangle(20, infoRect.Bottom + 10, Width - 40, 20),
            Color.FromArgb(150, _theme.TextSecondary),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private void DrawMetaRow(Graphics g, Rectangle card, int rowIndex, string label, string value, Font keyFont, Font valFont)
    {
        int rowH = 28;
        int y = card.Y + 2 + rowIndex * rowH;

        if (rowIndex > 0)
        {
            using var div = new Pen(_theme.SubtleDivider);
            g.DrawLine(div, card.X + 12, y, card.Right - 12, y);
        }

        TextRenderer.DrawText(g, label, keyFont,
            new Rectangle(card.X + 14, y, 130, rowH),
            _theme.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

        TextRenderer.DrawText(g, value, valFont,
            new Rectangle(card.X + 140, y, card.Width - 154, rowH),
            _theme.TextPrimary,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}
