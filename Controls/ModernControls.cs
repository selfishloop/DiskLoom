using System.Diagnostics.CodeAnalysis;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public enum ModernButtonVariant
{
    Secondary,
    Primary,
    Danger,
    Ai
}

public enum ButtonIcon
{
    None,
    FolderOpen,
    Refresh,
    Stop,
    Sun,
    Moon,
    Shield,
    Menu,
    Sparkle,
    Settings,
    Speed
}

public sealed class ModernButton : Control
{
    private bool _isHovered;
    private bool _isPressed;
    private ThemePalette _theme = ThemePalette.Dark;
    private ButtonIcon _iconKind = ButtonIcon.None;

    public ModernButtonVariant Variant { get; set; } = ModernButtonVariant.Secondary;
    public int CornerRadius { get; set; } = 7;

    public ButtonIcon IconKind
    {
        get => _iconKind;
        set
        {
            if (_iconKind != value)
            {
                _iconKind = value;
                Invalidate();
            }
        }
    }

    public ModernButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);
        Font = new Font("Segoe UI Semibold", 9F);
        Cursor = Cursors.Hand;
        Size = new Size(100, 34);
    }

    public int CalculatePreferredWidth(int minWidth = 34)
    {
        bool hasIcon = IconKind != ButtonIcon.None;
        bool hasText = !string.IsNullOrEmpty(Text);

        if (!hasText)
        {
            return Math.Max(minWidth, Height);
        }

        var textSize = TextRenderer.MeasureText(
            Text,
            Font,
            new Size(int.MaxValue, Height),
            TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        int width = hasIcon
            ? 12 + 16 + 7 + textSize.Width + 14
            : 14 + textSize.Width + 14;

        return Math.Max(minWidth, width);
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        Invalidate();
    }

    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled)
        {
            _isHovered = false;
            _isPressed = false;
        }
        Cursor = Enabled ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        if (Enabled)
        {
            _isHovered = true;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _isHovered = false;
        _isPressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled)
        {
            _isPressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _isPressed = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (var parentBg = new SolidBrush(Parent?.BackColor ?? _theme.SurfaceBg))
        {
            g.FillRectangle(parentBg, ClientRectangle);
        }

        Color bgTop, bgBottom, fg, border, sheenColor;
        if (!Enabled)
        {
            bgTop = _theme.ElevatedBg;
            bgBottom = _theme.ElevatedBg;
            fg = Color.FromArgb(95, _theme.TextSecondary);
            border = _theme.SubtleDivider;
            sheenColor = Color.Transparent;
        }
        else if (Variant == ModernButtonVariant.Primary)
        {
            Color baseCol = _isPressed
                ? ControlPaint.Dark(_theme.AccentHover, 0.08f)
                : (_isHovered ? _theme.AccentHover : _theme.Accent);
            bgTop = ControlPaint.Light(baseCol, 0.08f);
            bgBottom = ControlPaint.Dark(baseCol, 0.05f);
            fg = Color.White;
            border = ControlPaint.Dark(baseCol, 0.12f);
            sheenColor = Color.FromArgb(_isPressed ? 20 : 68, Color.White);
        }
        else if (Variant == ModernButtonVariant.Danger)
        {
            Color baseCol = _isPressed
                ? ControlPaint.Dark(_theme.DangerHover, 0.08f)
                : (_isHovered ? _theme.DangerHover : _theme.Danger);
            bgTop = ControlPaint.Light(baseCol, 0.08f);
            bgBottom = ControlPaint.Dark(baseCol, 0.06f);
            fg = Color.White;
            border = ControlPaint.Dark(baseCol, 0.14f);
            sheenColor = Color.FromArgb(_isPressed ? 20 : 60, Color.White);
        }
        else if (Variant == ModernButtonVariant.Ai)
        {
            Color cTop = _isPressed
                ? Color.FromArgb(79, 70, 229)
                : (_isHovered ? Color.FromArgb(124, 58, 237) : Color.FromArgb(99, 102, 241));
            Color cBot = _isPressed
                ? Color.FromArgb(14, 116, 144)
                : (_isHovered ? Color.FromArgb(6, 182, 212) : Color.FromArgb(37, 99, 235));
            bgTop = cTop;
            bgBottom = cBot;
            fg = Color.White;
            border = Color.FromArgb(_isHovered ? 190 : 120, 56, 189, 248);
            sheenColor = Color.FromArgb(_isPressed ? 24 : 85, Color.White);
        }
        else
        {
            Color baseCol = _isPressed
                ? _theme.SelectedBg
                : (_isHovered ? _theme.HoverBg : _theme.ElevatedBg);
            bgTop = _theme.IsDark ? ControlPaint.Light(baseCol, 0.04f) : baseCol;
            bgBottom = baseCol;
            fg = _theme.TextPrimary;
            border = _isHovered ? Color.FromArgb(_theme.IsDark ? 120 : 180, _theme.Accent) : _theme.Border;
            sheenColor = Color.FromArgb(_theme.IsDark ? (_isHovered ? 38 : 24) : 130, Color.White);
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = DwmHelper.CreateRoundedRect(rect, CornerRadius);
        using (var fill = new LinearGradientBrush(rect, bgTop, bgBottom, LinearGradientMode.Vertical))
        {
            g.FillPath(fill, path);
        }

        // Fluent top-edge specular highlight
        if (sheenColor.A > 0 && Width > CornerRadius * 2 + 4)
        {
            using var sheenPen = new Pen(sheenColor, 1f);
            int inset = CornerRadius;
            g.DrawLine(sheenPen, inset, 1, Width - 1 - inset, 1);
        }

        using (var pen = new Pen(border, 1f))
        {
            g.DrawPath(pen, path);
        }

        int pressY = _isPressed ? 1 : 0;
        bool hasIcon = IconKind != ButtonIcon.None;
        bool hasText = !string.IsNullOrEmpty(Text);

        if (hasIcon && !hasText)
        {
            float iconSz = 15f;
            var iconRect = new RectangleF(
                (Width - iconSz) / 2f,
                (Height - iconSz) / 2f + pressY,
                iconSz,
                iconSz);
            DrawVectorIcon(g, IconKind, iconRect, fg);
        }
        else if (hasIcon && hasText)
        {
            float iconSz = 15f;
            int gap = 7;
            var textSize = TextRenderer.MeasureText(
                Text, Font, new Size(Width, Height),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

            float totalW = iconSz + gap + textSize.Width;
            float startX = Math.Max(10f, (Width - totalW) / 2f);

            var iconRect = new RectangleF(
                startX,
                (Height - iconSz) / 2f + pressY,
                iconSz,
                iconSz);
            DrawVectorIcon(g, IconKind, iconRect, fg);

            var textRect = new Rectangle(
                (int)Math.Round(startX + iconSz + gap),
                pressY,
                Math.Max(10, Width - (int)Math.Round(startX + iconSz + gap) - 6),
                Height);
            TextRenderer.DrawText(
                g, Text, Font, textRect, fg,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
        else if (hasText)
        {
            var textRect = new Rectangle(0, pressY, Width, Height);
            TextRenderer.DrawText(
                g, Text, Font, textRect, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    private static void DrawVectorIcon(Graphics g, ButtonIcon kind, RectangleF r, Color color)
    {
        float x = r.X;
        float y = r.Y;
        float w = r.Width;
        float h = r.Height;

        switch (kind)
        {
            case ButtonIcon.FolderOpen:
            {
                using var pen = new Pen(color, 1.45f)
                {
                    LineJoin = LineJoin.Round,
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                using var gp = new GraphicsPath();
                // Clean folder silhouette
                gp.AddLine(x + 1.2f, y + 3.0f, x + 5.4f, y + 3.0f);
                gp.AddLine(x + 5.4f, y + 3.0f, x + 7.0f, y + 4.8f);
                gp.AddLine(x + 7.0f, y + 4.8f, x + w - 1.2f, y + 4.8f);
                gp.AddLine(x + w - 1.2f, y + 4.8f, x + w - 1.2f, y + h - 2.0f);
                gp.AddLine(x + w - 1.2f, y + h - 2.0f, x + 1.2f, y + h - 2.0f);
                gp.CloseFigure();
                g.DrawPath(pen, gp);
                break;
            }
            case ButtonIcon.Refresh:
            {
                using var pen = new Pen(color, 1.55f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round,
                    LineJoin = LineJoin.Round
                };
                var arcRect = new RectangleF(x + 1.8f, y + 1.8f, w - 3.6f, h - 3.6f);
                g.DrawArc(pen, arcRect, -55f, 295f);

                // Arrowhead at top-right of the arc
                float ax = x + w - 2.4f;
                float ay = y + 4.2f;
                g.DrawLines(pen, new[]
                {
                    new PointF(ax - 3.6f, ay + 0.4f),
                    new PointF(ax, ay + 0.8f),
                    new PointF(ax - 0.5f, ay - 3.0f)
                });
                break;
            }
            case ButtonIcon.Stop:
            {
                var sq = new Rectangle(
                    (int)Math.Round(x + 3.0f),
                    (int)Math.Round(y + 3.0f),
                    (int)Math.Round(w - 6.0f),
                    (int)Math.Round(h - 6.0f));
                using var gp = DwmHelper.CreateRoundedRect(sq, 2);
                using var brush = new SolidBrush(color);
                g.FillPath(brush, gp);
                break;
            }
            case ButtonIcon.Sun:
            {
                float cx = x + w / 2f;
                float cy = y + h / 2f;
                float cr = 3.1f;
                using var pen = new Pen(color, 1.45f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                g.DrawEllipse(pen, cx - cr, cy - cr, cr * 2f, cr * 2f);

                float r1 = 5.1f;
                float r2 = 6.9f;
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4.0;
                    float cos = (float)Math.Cos(ang);
                    float sin = (float)Math.Sin(ang);
                    g.DrawLine(pen, cx + cos * r1, cy + sin * r1, cx + cos * r2, cy + sin * r2);
                }
                break;
            }
            case ButtonIcon.Moon:
            {
                float cx = x + w / 2f;
                float cy = y + h / 2f;
                float rad = 5.8f;
                using var gp = new GraphicsPath();
                gp.AddArc(cx - rad, cy - rad, rad * 2f, rad * 2f, -65f, 240f);
                gp.AddArc(cx - rad * 0.35f, cy - rad * 1.15f, rad * 1.65f, rad * 1.65f, 145f, -155f);
                gp.CloseFigure();
                using var pen = new Pen(color, 1.45f) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, gp);
                break;
            }
            case ButtonIcon.Shield:
            {
                float cx = x + w / 2f;
                using var gp = new GraphicsPath();
                gp.AddLine(cx, y + 1.2f, x + w - 2.2f, y + 3.4f);
                gp.AddLine(x + w - 2.2f, y + 3.4f, x + w - 2.2f, y + h * 0.56f);
                gp.AddBezier(
                    x + w - 2.2f, y + h * 0.56f,
                    x + w - 2.2f, y + h * 0.84f,
                    cx + 1.8f, y + h - 1.6f,
                    cx, y + h - 1.1f);
                gp.AddBezier(
                    cx, y + h - 1.1f,
                    cx - 1.8f, y + h - 1.6f,
                    x + 2.2f, y + h * 0.84f,
                    x + 2.2f, y + h * 0.56f);
                gp.AddLine(x + 2.2f, y + h * 0.56f, x + 2.2f, y + 3.4f);
                gp.CloseFigure();

                using var pen = new Pen(color, 1.45f) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, gp);

                // Subtle lightning/check accent inside shield
                g.DrawLine(pen, cx - 2.2f, y + h * 0.52f, cx - 0.3f, y + h * 0.66f);
                g.DrawLine(pen, cx - 0.3f, y + h * 0.66f, cx + 2.8f, y + h * 0.36f);
                break;
            }
            case ButtonIcon.Menu:
            {
                using var pen = new Pen(color, 1.55f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                float left = x + 1.8f;
                float right = x + w - 1.8f;
                float cy = y + h / 2f;
                g.DrawLine(pen, left, cy - 4.2f, right, cy - 4.2f);
                g.DrawLine(pen, left, cy, right, cy);
                g.DrawLine(pen, left, cy + 4.2f, right, cy + 4.2f);
                break;
            }
            case ButtonIcon.Sparkle:
            {
                // Crisp 4-point AI star + tiny accent sparkle
                float cx = x + w * 0.44f;
                float cy = y + h * 0.52f;
                float rOuter = w * 0.38f;
                float rInner = w * 0.12f;

                PointF[] star =
                {
                    new(cx, cy - rOuter),
                    new(cx + rInner, cy - rInner),
                    new(cx + rOuter, cy),
                    new(cx + rInner, cy + rInner),
                    new(cx, cy + rOuter),
                    new(cx - rInner, cy + rInner),
                    new(cx - rOuter, cy),
                    new(cx - rInner, cy - rInner)
                };
                using var brush = new SolidBrush(color);
                g.FillPolygon(brush, star);

                // Tiny companion sparkle top-right
                float sx = x + w * 0.80f;
                float sy = y + h * 0.22f;
                float sr = w * 0.14f;
                float si = w * 0.05f;
                PointF[] mini =
                {
                    new(sx, sy - sr),
                    new(sx + si, sy - si),
                    new(sx + sr, sy),
                    new(sx + si, sy + si),
                    new(sx, sy + sr),
                    new(sx - si, sy + si),
                    new(sx - sr, sy),
                    new(sx - si, sy - si)
                };
                g.FillPolygon(brush, mini);
                break;
            }
            case ButtonIcon.Settings:
            {
                float cx = x + w / 2f;
                float cy = y + h / 2f;
                using var pen = new Pen(color, 1.45f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                // Inner hub circle
                float innerR = 2.4f;
                g.DrawEllipse(pen, cx - innerR, cy - innerR, innerR * 2f, innerR * 2f);
                // Outer gear ring
                float ringR = 5.0f;
                g.DrawEllipse(pen, cx - ringR, cy - ringR, ringR * 2f, ringR * 2f);
                // 8 gear teeth
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4.0;
                    float cos = (float)Math.Cos(ang);
                    float sin = (float)Math.Sin(ang);
                    g.DrawLine(pen, cx + cos * 5.0f, cy + sin * 5.0f, cx + cos * 6.8f, cy + sin * 6.8f);
                }
                break;
            }
            case ButtonIcon.Speed:
            {
                // Crisp speedometer gauge arc + needle
                using var pen = new Pen(color, 1.5f)
                {
                    StartCap = LineCap.Round,
                    EndCap = LineCap.Round
                };
                var arcRect = new RectangleF(x + 1.6f, y + 2.2f, w - 3.2f, h - 3.2f);
                g.DrawArc(pen, arcRect, 150f, 240f);
                float cx = x + w / 2f;
                float cy = y + h * 0.62f;
                g.DrawLine(pen, cx, cy, cx + 3.6f, cy - 3.6f);
                using var dot = new SolidBrush(color);
                g.FillEllipse(dot, cx - 1.5f, cy - 1.5f, 3f, 3f);
                break;
            }
        }
    }
}

public sealed class ModernSearchBox : Control
{
    private readonly TextBox _inner = new();
    private readonly Label _clearBtn = new();
    private ThemePalette _theme = ThemePalette.Dark;
    private bool _focused;

    public string Placeholder
    {
        get => _inner.PlaceholderText;
        set => _inner.PlaceholderText = value;
    }

    [AllowNull]
    public override string Text
    {
        get => _inner.Text;
        set => _inner.Text = value ?? string.Empty;
    }

    public new event EventHandler? TextChanged;

    public ModernSearchBox()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);

        Size = new Size(220, 32);
        Padding = new Padding(28, 6, 26, 5);

        _inner.BorderStyle = BorderStyle.None;
        _inner.Font = new Font("Segoe UI", 9.5F);
        _inner.Location = new Point(28, 7);
        _inner.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        _inner.Width = Width - 54;
        _inner.GotFocus += (_, _) => { _focused = true; Invalidate(); };
        _inner.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        _inner.TextChanged += (_, e) =>
        {
            _clearBtn.Visible = !string.IsNullOrEmpty(_inner.Text);
            TextChanged?.Invoke(this, e);
        };

        _clearBtn.Text = "✕";
        _clearBtn.Font = new Font("Segoe UI", 8.5F);
        _clearBtn.AutoSize = false;
        _clearBtn.Size = new Size(22, 22);
        _clearBtn.TextAlign = ContentAlignment.MiddleCenter;
        _clearBtn.Cursor = Cursors.Hand;
        _clearBtn.Visible = false;
        _clearBtn.Click += (_, _) => { _inner.Clear(); _inner.Focus(); };

        Controls.Add(_inner);
        Controls.Add(_clearBtn);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        _inner.Location = new Point(28, Math.Max(4, (Height - _inner.Height) / 2));
        _inner.Width = Math.Max(40, Width - 54);
        _clearBtn.Location = new Point(Width - 25, (Height - _clearBtn.Height) / 2);
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        _inner.BackColor = theme.ElevatedBg;
        _inner.ForeColor = theme.TextPrimary;
        _clearBtn.BackColor = theme.ElevatedBg;
        _clearBtn.ForeColor = theme.TextSecondary;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using (var pbg = new SolidBrush(Parent?.BackColor ?? _theme.SurfaceBg))
        {
            g.FillRectangle(pbg, ClientRectangle);
        }

        var rect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = DwmHelper.CreateRoundedRect(rect, 6);
        using var fill = new SolidBrush(_theme.ElevatedBg);
        using var pen = new Pen(_focused ? _theme.Accent : _theme.Border, _focused ? 1.5f : 1f);

        g.FillPath(fill, path);
        g.DrawPath(pen, path);

        // Draw crisp vector magnifying glass
        using var iconPen = new Pen(_theme.TextSecondary, 1.5f);
        int cy = Height / 2;
        g.DrawEllipse(iconPen, 9, cy - 6, 9, 9);
        g.DrawLine(iconPen, 17, cy + 2, 21, cy + 6);
    }
}

public sealed class ModernTabStrip : Control
{
    private readonly List<string> _tabs = new();
    private int _selectedIndex;
    private int _hoveredIndex = -1;
    private ThemePalette _theme = ThemePalette.Dark;

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (value >= 0 && value < _tabs.Count && value != _selectedIndex)
            {
                _selectedIndex = value;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? SelectedIndexChanged;

    public ModernTabStrip()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Height = 44;
        Font = new Font("Segoe UI Semibold", 8.5F);
        Cursor = Cursors.Hand;
    }

    public void SetTabs(params string[] titles)
    {
        _tabs.Clear();
        _tabs.AddRange(titles);
        _selectedIndex = 0;
        Invalidate();
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        Invalidate();
    }

    private Rectangle[] ComputeTabRects()
    {
        int count = _tabs.Count;
        if (count == 0) return Array.Empty<Rectangle>();

        var rects = new Rectangle[count];
        int trackX = 8;
        int trackY = 6;
        int trackW = Math.Max(40, Width - 16);
        int trackH = Math.Max(20, Height - 12);

        int pad = 3;
        int gap = 3;
        int innerX = trackX + pad;
        int innerW = Math.Max(20, trackW - pad * 2 - gap * (count - 1));
        int tabH = Math.Max(16, trackH - pad * 2);
        int tabY = trackY + pad;

        // Measure natural text widths so longer labels get proportionally more room
        int[] textWidths = new int[count];
        int totalTextW = 0;
        for (int i = 0; i < count; i++)
        {
            textWidths[i] = Math.Max(24, TextRenderer.MeasureText(
                _tabs[i], Font, new Size(int.MaxValue, tabH),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width);
            totalTextW += textWidths[i];
        }

        int extra = innerW - totalTextW;
        int curX = innerX;

        for (int i = 0; i < count; i++)
        {
            int w;
            if (extra >= 0)
            {
                // Distribute leftover width evenly as pill padding
                int bonus = extra / count + (i < extra % count ? 1 : 0);
                w = textWidths[i] + bonus;
            }
            else
            {
                // Narrow panel: scale proportionally so every tab fits without clipping off-screen
                w = Math.Max(28, (int)Math.Round((double)textWidths[i] / Math.Max(1, totalTextW) * innerW));
            }

            // Snap last tab neatly to right edge of track
            if (i == count - 1)
            {
                w = Math.Max(24, (trackX + trackW - pad) - curX);
            }

            rects[i] = new Rectangle(curX, tabY, w, tabH);
            curX += w + gap;
        }

        return rects;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (var bg = new SolidBrush(_theme.SurfaceBg))
        {
            g.FillRectangle(bg, ClientRectangle);
        }

        using (var div = new Pen(_theme.SubtleDivider))
        {
            g.DrawLine(div, 0, Height - 1, Width, Height - 1);
        }

        // Recessed pill track container
        var trackRect = new Rectangle(8, 6, Math.Max(40, Width - 16), Math.Max(20, Height - 12));
        Color trackBg = _theme.IsDark ? Color.FromArgb(18, 21, 28) : Color.FromArgb(232, 238, 246);
        using (var trackPath = DwmHelper.CreateRoundedRect(trackRect, 8))
        using (var tb = new SolidBrush(trackBg))
        using (var tp = new Pen(_theme.SubtleDivider, 1f))
        {
            g.FillPath(tb, trackPath);
            g.DrawPath(tp, trackPath);
        }

        var rects = ComputeTabRects();
        for (int i = 0; i < rects.Length; i++)
        {
            var r = rects[i];
            if (r.Width < 4 || r.Height < 4) continue;

            bool active = i == _selectedIndex;
            bool hovered = i == _hoveredIndex;

            if (active)
            {
                using var pillPath = DwmHelper.CreateRoundedRect(r, 6);
                Color topCol = _theme.IsDark
                    ? Color.FromArgb(52, 66, 94)
                    : Color.White;
                Color botCol = _theme.IsDark
                    ? Color.FromArgb(37, 46, 66)
                    : Color.FromArgb(245, 248, 253);

                using (var fill = new LinearGradientBrush(r, topCol, botCol, LinearGradientMode.Vertical))
                {
                    g.FillPath(fill, pillPath);
                }

                // Fluent top specular highlight
                if (r.Width > 16)
                {
                    using var sheen = new Pen(Color.FromArgb(_theme.IsDark ? 65 : 180, Color.White), 1f);
                    g.DrawLine(sheen, r.X + 6, r.Y + 1, r.Right - 6, r.Y + 1);
                }

                using (var border = new Pen(Color.FromArgb(_theme.IsDark ? 145 : 160, _theme.Accent), 1f))
                {
                    g.DrawPath(border, pillPath);
                }
            }
            else if (hovered)
            {
                using var pillPath = DwmHelper.CreateRoundedRect(r, 6);
                using var hb = new SolidBrush(Color.FromArgb(_theme.IsDark ? 42 : 120, _theme.HoverBg));
                g.FillPath(hb, pillPath);
            }

            Color fg = active
                ? (_theme.IsDark ? Color.White : _theme.Accent)
                : (hovered ? _theme.TextPrimary : _theme.TextSecondary);

            TextRenderer.DrawText(
                g, _tabs[i], Font, r, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = -1;
        var rects = ComputeTabRects();
        for (int i = 0; i < rects.Length; i++)
        {
            if (rects[i].Contains(e.Location))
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
        var rects = ComputeTabRects();
        for (int i = 0; i < rects.Length; i++)
        {
            if (rects[i].Contains(e.Location))
            {
                SelectedIndex = i;
                break;
            }
        }
    }
}

public sealed class ModernStatusBar : Control
{
    private readonly System.Windows.Forms.Timer _animTimer = new() { Interval = 25 };
    private ThemePalette _theme = ThemePalette.Dark;
    private float _animPos;
    private bool _isBusy;

    public string StatusText { get; set; } = L.Get("Hazır", "Ready");
    public string StatsText { get; set; } = string.Empty;

    public bool IsBusy
    {
        get => _isBusy;
        set
        {
            if (_isBusy == value) return;
            _isBusy = value;
            if (_isBusy) _animTimer.Start();
            else _animTimer.Stop();
            Invalidate();
        }
    }

    public ModernStatusBar()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Height = 30;
        Font = new Font("Segoe UI", 8.5F);
        _animTimer.Tick += (_, _) =>
        {
            _animPos += 0.028f;
            if (_animPos > 1.3f) _animPos = -0.3f;
            Invalidate();
        };
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        Invalidate();
    }

    public void UpdateText(string status, string? stats = null)
    {
        StatusText = status;
        if (stats != null) StatsText = stats;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (var bg = new SolidBrush(_theme.WindowBg))
        {
            g.FillRectangle(bg, ClientRectangle);
        }

        using (var border = new Pen(_theme.Border))
        {
            g.DrawLine(border, 0, 0, Width, 0);
        }

        // Thin animated progress bar at top edge when scanning
        if (_isBusy)
        {
            int barW = Math.Max(80, Width / 4);
            int x = (int)(_animPos * Width) - barW / 2;
            using var b = new SolidBrush(_theme.Accent);
            g.FillRectangle(b, x, 0, barW, 3);
        }

        int statsW = string.IsNullOrEmpty(StatsText) ? 0 : TextRenderer.MeasureText(StatsText, Font).Width + 24;
        var leftRect = new Rectangle(12, 2, Math.Max(60, Width - statsW - 24), Height - 2);
        var rightRect = new Rectangle(Width - statsW - 12, 2, statsW, Height - 2);

        TextRenderer.DrawText(
            g, StatusText, Font, leftRect, _theme.TextSecondary,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        if (statsW > 0)
        {
            TextRenderer.DrawText(
                g, StatsText, Font, rightRect, _theme.TextPrimary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _animTimer.Dispose();
        base.Dispose(disposing);
    }
}

public sealed class ModernListView : ListView
{
    private bool _isDark = true;

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string? pszSubIdList);

    public ModernListView()
    {
        DoubleBuffered = true;
    }

    public void ApplyScrollBarTheme(bool dark)
    {
        _isDark = dark;
        if (IsHandleCreated)
        {
            SetWindowTheme(Handle, _isDark ? "DarkMode_Explorer" : "Explorer", null);
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetWindowTheme(Handle, _isDark ? "DarkMode_Explorer" : "Explorer", null);
    }
}

public enum CaptionButtonKind
{
    Minimize,
    MaximizeRestore,
    Close
}

public sealed class WindowCaptionButton : Control
{
    private bool _hovered;
    private bool _pressed;
    private ThemePalette _theme = ThemePalette.Dark;
    private bool _isMaximized;

    public CaptionButtonKind Kind { get; set; } = CaptionButtonKind.Close;

    public bool IsMaximized
    {
        get => _isMaximized;
        set
        {
            if (_isMaximized != value)
            {
                _isMaximized = value;
                Invalidate();
            }
        }
    }

    public WindowCaptionButton()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Size = new Size(46, 48);
        Cursor = Cursors.Default;
    }

    public void ApplyTheme(ThemePalette theme)
    {
        _theme = theme;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        _pressed = false;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _pressed = true;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _pressed = false;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        Color bg = Parent?.BackColor ?? _theme.SurfaceBg;
        Color fg = _theme.TextPrimary;

        if (_hovered || _pressed)
        {
            if (Kind == CaptionButtonKind.Close)
            {
                bg = _pressed ? Color.FromArgb(196, 20, 36) : Color.FromArgb(232, 17, 35);
                fg = Color.White;
            }
            else
            {
                bg = _pressed
                    ? (_theme.IsDark ? Color.FromArgb(52, 58, 72) : Color.FromArgb(215, 222, 232))
                    : (_theme.IsDark ? Color.FromArgb(40, 45, 58) : Color.FromArgb(228, 234, 242));
            }
        }

        using (var b = new SolidBrush(bg))
        {
            g.FillRectangle(b, ClientRectangle);
        }

        float cx = Width / 2f;
        float cy = Height / 2f;
        using var pen = new Pen(fg, 1.15f);

        switch (Kind)
        {
            case CaptionButtonKind.Minimize:
                g.SmoothingMode = SmoothingMode.Default;
                g.DrawLine(pen, cx - 5f, cy, cx + 5f, cy);
                break;

            case CaptionButtonKind.MaximizeRestore:
                g.SmoothingMode = SmoothingMode.Default;
                if (_isMaximized)
                {
                    // Overlapping restore icon
                    g.DrawRectangle(pen, cx - 5f, cy - 3f, 8f, 8f);
                    g.DrawLine(pen, cx - 3f, cy - 5f, cx + 5f, cy - 5f);
                    g.DrawLine(pen, cx + 5f, cy - 5f, cx + 5f, cy + 3f);
                }
                else
                {
                    g.DrawRectangle(pen, cx - 5f, cy - 5f, 10f, 10f);
                }
                break;

            case CaptionButtonKind.Close:
                g.DrawLine(pen, cx - 4.8f, cy - 4.8f, cx + 4.8f, cy + 4.8f);
                g.DrawLine(pen, cx + 4.8f, cy - 4.8f, cx - 4.8f, cy + 4.8f);
                break;
        }
    }
}
