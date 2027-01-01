using System.Drawing.Drawing2D;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public sealed class DriveCardInfo
{
    public string RootPath { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }
    public long UsedBytes => Math.Max(0, TotalBytes - FreeBytes);
    public double UsedPercent => TotalBytes > 0 ? Math.Clamp((double)UsedBytes / TotalBytes * 100.0, 0, 100) : 0;
}

public sealed class DriveCardStrip : Control
{
    private readonly List<DriveCardInfo> _drives = new();
    private ThemePalette _theme = ThemePalette.Dark;
    private string? _activeRootPath;
    private int _hoveredIndex = -1;

    private const int CardWidth = 188;
    private const int CardGap = 10;

    public event EventHandler<string>? DriveSelected;

    public DriveCardStrip()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Height = 56;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 8.5F);
    }

    public void RefreshDrives()
    {
        _drives.Clear();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue;
                string defaultLabel = drive.DriveType == DriveType.Removable
                    ? L.Get("USB Bellek", "USB Drive")
                    : L.Get("Yerel Disk", "Local Disk");
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? defaultLabel : drive.VolumeLabel;
                _drives.Add(new DriveCardInfo
                {
                    RootPath = drive.Name,
                    Label = label,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace
                });
            }
            catch
            {
                // Skip unreadable drives
            }
        }
        Invalidate();
    }

    public void SetActivePath(string? path)
    {
        _activeRootPath = string.IsNullOrEmpty(path) ? null : Path.GetPathRoot(path);
        Invalidate();
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        Invalidate();
    }

    private Rectangle GetCardRect(int index)
    {
        return new Rectangle(index * (CardWidth + CardGap), 2, CardWidth, Height - 4);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (var bg = new SolidBrush(Parent?.BackColor ?? _theme.WindowBg))
        {
            g.FillRectangle(bg, ClientRectangle);
        }

        using var titleFont = new Font("Segoe UI Semibold", 9F);
        using var subFont = new Font("Segoe UI", 7.8F);

        for (int i = 0; i < _drives.Count; i++)
        {
            var d = _drives[i];
            var rect = GetCardRect(i);
            if (rect.Left > Width) break;

            bool isActive = _activeRootPath != null &&
                            string.Equals(d.RootPath, _activeRootPath, StringComparison.OrdinalIgnoreCase);
            bool isHovered = i == _hoveredIndex;

            // Glass card fill with subtle vertical gradient
            Color topColor = isActive
                ? (_theme.IsDark ? Color.FromArgb(42, 62, 98) : Color.FromArgb(228, 239, 255))
                : isHovered
                    ? _theme.HoverBg
                    : _theme.CardBg;

            Color botColor = isActive
                ? (_theme.IsDark ? Color.FromArgb(30, 44, 72) : Color.FromArgb(214, 231, 255))
                : _theme.SurfaceBg;

            using var path = DwmHelper.CreateRoundedRect(rect, 8);
            using (var lgb = new LinearGradientBrush(rect, topColor, botColor, LinearGradientMode.Vertical))
            {
                g.FillPath(lgb, path);
            }

            // Border + top specular glass highlight
            Color borderColor = isActive ? _theme.Accent : (isHovered ? _theme.Accent : _theme.Border);
            using (var borderPen = new Pen(borderColor, isActive ? 1.4f : 1f))
            {
                g.DrawPath(borderPen, path);
            }

            if (_theme.IsDark)
            {
                using var specPen = new Pen(Color.FromArgb(38, 255, 255, 255), 1f);
                g.DrawLine(specPen, rect.X + 8, rect.Y + 1, rect.Right - 8, rect.Y + 1);
            }

            // Mini vector drive icon
            var iconRect = new Rectangle(rect.X + 10, rect.Y + 10, 18, 13);
            using (var iconPath = DwmHelper.CreateRoundedRect(iconRect, 3))
            using (var iconBrush = new SolidBrush(isActive ? _theme.Accent : _theme.ElevatedBg))
            using (var iconPen = new Pen(isActive ? _theme.Accent : _theme.TextSecondary, 1f))
            {
                g.FillPath(iconBrush, iconPath);
                g.DrawPath(iconPen, iconPath);
            }
            using (var ledBrush = new SolidBrush(Color.FromArgb(74, 222, 128)))
            {
                g.FillEllipse(ledBrush, iconRect.Right - 5, iconRect.Bottom - 5, 3, 3);
            }

            // Drive title + percentage
            string title = $"{d.RootPath.TrimEnd('\\')} {d.Label}";
            var titleRect = new Rectangle(rect.X + 34, rect.Y + 6, rect.Width - 78, 18);
            TextRenderer.DrawText(
                g, title, titleFont, titleRect, _theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            var pctRect = new Rectangle(rect.Right - 44, rect.Y + 6, 36, 18);
            TextRenderer.DrawText(
                g, $"{d.UsedPercent:F0}%", subFont, pctRect, _theme.TextSecondary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // Space subtitle
            string spaceText = $"{SizeFormatter.FormatAuto(d.UsedBytes)} / {SizeFormatter.FormatAuto(d.TotalBytes)}";
            var subRect = new Rectangle(rect.X + 10, rect.Y + 25, rect.Width - 20, 14);
            TextRenderer.DrawText(
                g, spaceText, subFont, subRect, _theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // Sleek rounded usage progress bar
            var trackRect = new Rectangle(rect.X + 10, rect.Bottom - 10, rect.Width - 20, 5);
            using (var trackPath = DwmHelper.CreateRoundedRect(trackRect, 2))
            using (var tb = new SolidBrush(_theme.BarTrack))
            {
                g.FillPath(tb, trackPath);
            }

            int fillW = (int)Math.Round(trackRect.Width * (d.UsedPercent / 100.0));
            if (fillW >= 3)
            {
                Color barColor = d.UsedPercent >= 90
                    ? Color.FromArgb(239, 68, 68)
                    : d.UsedPercent >= 75
                        ? Color.FromArgb(245, 158, 11)
                        : _theme.Accent;

                var fillRect = new Rectangle(trackRect.X, trackRect.Y, fillW, trackRect.Height);
                using var fillPath = DwmHelper.CreateRoundedRect(fillRect, 2);
                using var fb = new SolidBrush(barColor);
                g.FillPath(fb, fillPath);
            }
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = -1;
        for (int i = 0; i < _drives.Count; i++)
        {
            if (GetCardRect(i).Contains(e.Location))
            {
                hit = i;
                break;
            }
        }
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        for (int i = 0; i < _drives.Count; i++)
        {
            if (GetCardRect(i).Contains(e.Location))
            {
                _activeRootPath = _drives[i].RootPath;
                Invalidate();
                DriveSelected?.Invoke(this, _drives[i].RootPath);
                break;
            }
        }
    }
}

public sealed class SegmentedControl : Control
{
    private readonly List<string> _items = new();
    private int _selectedIndex;
    private int _hoveredIndex = -1;
    private ThemePalette _theme = ThemePalette.Dark;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (value >= 0 && value < _items.Count && value != _selectedIndex)
            {
                _selectedIndex = value;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? SelectedIndexChanged;

    public SegmentedControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Height = 28;
        Font = new Font("Segoe UI Semibold", 8.2F);
        Cursor = Cursors.Hand;
    }

    public void SetItems(params string[] items)
    {
        _items.Clear();
        _items.AddRange(items);
        _selectedIndex = 0;
        Width = Math.Max(80, _items.Sum(t => TextRenderer.MeasureText(t, Font).Width + 16) + 6);
        Invalidate();
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        Invalidate();
    }

    private Rectangle GetItemRect(int index)
    {
        int x = 3;
        for (int i = 0; i <= index; i++)
        {
            int w = TextRenderer.MeasureText(_items[i], Font).Width + 16;
            if (i == index) return new Rectangle(x, 3, w, Height - 6);
            x += w;
        }
        return Rectangle.Empty;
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

        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var outerPath = DwmHelper.CreateRoundedRect(outer, 7))
        using (var fill = new SolidBrush(_theme.SurfaceBg))
        using (var pen = new Pen(_theme.Border))
        {
            g.FillPath(fill, outerPath);
            g.DrawPath(pen, outerPath);
        }

        for (int i = 0; i < _items.Count; i++)
        {
            var r = GetItemRect(i);
            bool active = i == _selectedIndex;
            bool hovered = i == _hoveredIndex;

            if (active || hovered)
            {
                using var path = DwmHelper.CreateRoundedRect(r, 5);
                using var b = new SolidBrush(active ? _theme.Accent : _theme.HoverBg);
                g.FillPath(b, path);
            }

            Color fg = active ? Color.White : _theme.TextSecondary;
            TextRenderer.DrawText(
                g, _items[i], Font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = -1;
        for (int i = 0; i < _items.Count; i++)
        {
            if (GetItemRect(i).Contains(e.Location))
            {
                hit = i;
                break;
            }
        }
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        for (int i = 0; i < _items.Count; i++)
        {
            if (GetItemRect(i).Contains(e.Location))
            {
                SelectedIndex = i;
                break;
            }
        }
    }
}

public sealed class FluentCardPanel : Panel
{
    private ThemePalette _theme = ThemePalette.Dark;

    public FluentCardPanel()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Padding = new Padding(1, 2, 1, 1);
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        BackColor = theme.CardBg;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        using var borderPen = new Pen(_theme.Border);
        g.DrawRectangle(borderPen, 0, 0, Width - 1, Height - 1);

        if (_theme.IsDark)
        {
            // Signature Windows 11 Fluent top specular highlight
            using var specPen = new Pen(Color.FromArgb(36, 255, 255, 255));
            g.DrawLine(specPen, 1, 1, Width - 2, 1);
        }
    }
}
