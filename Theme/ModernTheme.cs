using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace DiskLoom.Theme;

public sealed class ThemePalette
{
    public bool IsDark { get; init; }
    public Color WindowBg { get; init; }
    public Color SurfaceBg { get; init; }
    public Color CardBg { get; init; }
    public Color ElevatedBg { get; init; }
    public Color HoverBg { get; init; }
    public Color SelectedBg { get; init; }
    public Color Border { get; init; }
    public Color SubtleDivider { get; init; }
    public Color TextPrimary { get; init; }
    public Color TextSecondary { get; init; }
    public Color Accent { get; init; }
    public Color AccentHover { get; init; }
    public Color Danger { get; init; }
    public Color DangerHover { get; init; }
    public Color BarTrack { get; init; }

    public static readonly ThemePalette Dark = new()
    {
        IsDark = true,
        WindowBg = Color.FromArgb(20, 22, 27),
        SurfaceBg = Color.FromArgb(26, 29, 36),
        CardBg = Color.FromArgb(30, 34, 42),
        ElevatedBg = Color.FromArgb(39, 44, 55),
        HoverBg = Color.FromArgb(46, 52, 66),
        SelectedBg = Color.FromArgb(37, 78, 138),
        Border = Color.FromArgb(52, 58, 72),
        SubtleDivider = Color.FromArgb(38, 43, 54),
        TextPrimary = Color.FromArgb(241, 245, 249),
        TextSecondary = Color.FromArgb(148, 163, 184),
        Accent = Color.FromArgb(59, 130, 246),
        AccentHover = Color.FromArgb(37, 99, 235),
        Danger = Color.FromArgb(220, 68, 68),
        DangerHover = Color.FromArgb(195, 50, 50),
        BarTrack = Color.FromArgb(45, 50, 62)
    };

    public static readonly ThemePalette Light = new()
    {
        IsDark = false,
        WindowBg = Color.FromArgb(241, 245, 249),
        SurfaceBg = Color.FromArgb(248, 250, 252),
        CardBg = Color.White,
        ElevatedBg = Color.FromArgb(237, 242, 248),
        HoverBg = Color.FromArgb(226, 234, 246),
        SelectedBg = Color.FromArgb(219, 234, 254),
        Border = Color.FromArgb(215, 222, 234),
        SubtleDivider = Color.FromArgb(234, 239, 246),
        TextPrimary = Color.FromArgb(15, 23, 42),
        TextSecondary = Color.FromArgb(100, 116, 139),
        Accent = Color.FromArgb(37, 99, 235),
        AccentHover = Color.FromArgb(29, 78, 216),
        Danger = Color.FromArgb(220, 38, 38),
        DangerHover = Color.FromArgb(185, 28, 28),
        BarTrack = Color.FromArgb(226, 232, 240)
    };
}

public static class DwmHelper
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;
    private const int DWMWA_CAPTION_COLOR = 35;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_MAINWINDOW = 2;      // Mica
    private const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic

    [StructLayout(LayoutKind.Sequential)]
    private struct MARGINS
    {
        public int Left;
        public int Right;
        public int Top;
        public int Bottom;
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref MARGINS pMarInset);

    public static void EnableFramelessShadow(IntPtr hwnd)
    {
        try
        {
            var m = new MARGINS { Left = 0, Right = 0, Top = 1, Bottom = 0 };
            DwmExtendFrameIntoClientArea(hwnd, ref m);
        }
        catch
        {
            // Ignore on older OS
        }
    }

    public static void ApplyWindows11Chrome(IntPtr hwnd, ThemePalette theme, bool useAcrylic = false)
    {
        try
        {
            int darkVal = theme.IsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkVal, sizeof(int));

            int cornerPref = DWMWCP_ROUND;
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int));

            int backdrop = useAcrylic ? DWMSBT_TRANSIENTWINDOW : DWMSBT_MAINWINDOW;
            DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));

            // Seamless caption & border tint matching the Fluent surface
            int captionColor = ColorTranslator.ToWin32(theme.WindowBg);
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));

            int borderColor = ColorTranslator.ToWin32(theme.Border);
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
        }
        catch
        {
            // Ignore on Windows 10 or older builds
        }
    }

    public static void SetDarkTitleBar(IntPtr hwnd, bool dark)
    {
        ApplyWindows11Chrome(hwnd, dark ? ThemePalette.Dark : ThemePalette.Light);
    }

    public static GraphicsPath CreateRoundedRect(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        if (radius <= 0 || bounds.Width <= d || bounds.Height <= d)
        {
            path.AddRectangle(bounds);
            return path;
        }

        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}

public sealed class ModernMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly ThemePalette _theme;

    public ModernMenuRenderer(ThemePalette theme) : base(new ModernColorTable(theme))
    {
        _theme = theme;
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(e.ToolStrip is ToolStripDropDown ? _theme.CardBg : _theme.WindowBg);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown)
        {
            using var p = new Pen(_theme.Border);
            e.Graphics.DrawRectangle(p, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled) return;
        if (e.Item.Selected || e.Item.Pressed)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
            using var path = DwmHelper.CreateRoundedRect(rect, 5);
            using var brush = new SolidBrush(_theme.HoverBg);
            g.FillPath(brush, path);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Enabled ? _theme.TextPrimary : _theme.TextSecondary;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var p = new Pen(_theme.Border);
        e.Graphics.DrawLine(p, 8, y, e.Item.Width - 8, y);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(e.ImageRectangle.X + 2, e.ImageRectangle.Y + 2, 14, 14);
        using var path = DwmHelper.CreateRoundedRect(r, 3);
        using var b = new SolidBrush(_theme.Accent);
        g.FillPath(b, path);

        using var pen = new Pen(Color.White, 1.8f);
        g.DrawLines(pen, new[]
        {
            new Point(r.X + 3, r.Y + 7),
            new Point(r.X + 6, r.Y + 10),
            new Point(r.X + 11, r.Y + 4)
        });
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = _theme.TextSecondary;
        base.OnRenderArrow(e);
    }

    private sealed class ModernColorTable : ProfessionalColorTable
    {
        private readonly ThemePalette _t;
        public ModernColorTable(ThemePalette t) => _t = t;
        public override Color MenuBorder => _t.Border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => _t.HoverBg;
        public override Color MenuItemSelectedGradientBegin => _t.HoverBg;
        public override Color MenuItemSelectedGradientEnd => _t.HoverBg;
        public override Color MenuItemPressedGradientBegin => _t.ElevatedBg;
        public override Color MenuItemPressedGradientEnd => _t.ElevatedBg;
        public override Color ToolStripDropDownBackground => _t.CardBg;
        public override Color ImageMarginGradientBegin => _t.CardBg;
        public override Color ImageMarginGradientMiddle => _t.CardBg;
        public override Color ImageMarginGradientEnd => _t.CardBg;
        public override Color SeparatorDark => _t.Border;
        public override Color SeparatorLight => _t.Border;
    }
}
