using System.Drawing.Drawing2D;
using DiskLoom.Models;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public sealed class PieChartControl : Control
{
    private sealed class Slice
    {
        public string Label { get; init; } = string.Empty;
        public long Size { get; init; }
        public double Percent { get; init; }
        public float StartAngle { get; init; }
        public float SweepAngle { get; init; }
        public Color StartColor { get; init; }
        public Color EndColor { get; init; }
        public FileSystemNode? Node { get; init; }
        public Rectangle LegendBounds { get; set; }
    }

    private static readonly (Color Start, Color End)[] NeonPalette =
    {
        (Color.FromArgb(56, 189, 248), Color.FromArgb(37, 99, 235)),   // Electric Sky -> Cobalt Blue
        (Color.FromArgb(251, 113, 133), Color.FromArgb(225, 29, 72)),  // Coral Rose -> Crimson
        (Color.FromArgb(45, 212, 191), Color.FromArgb(13, 148, 136)),  // Luminous Cyan -> Teal
        (Color.FromArgb(167, 139, 250), Color.FromArgb(109, 40, 217)), // Lavender -> Neon Violet
        (Color.FromArgb(251, 191, 36), Color.FromArgb(217, 119, 6)),   // Golden Amber -> Ochre
        (Color.FromArgb(52, 211, 153), Color.FromArgb(5, 150, 105)),   // Mint Emerald -> Forest
        (Color.FromArgb(129, 140, 248), Color.FromArgb(67, 56, 202)),  // Periwinkle -> Indigo
        (Color.FromArgb(232, 121, 249), Color.FromArgb(162, 28, 175)), // Neon Fuchsia -> Magenta
        (Color.FromArgb(251, 146, 60), Color.FromArgb(234, 88, 12)),   // Tangerine -> Rust
        (Color.FromArgb(148, 163, 184), Color.FromArgb(71, 85, 105))   // Slate Silver (Other)
    };

    private readonly List<Slice> _slices = new();
    private FileSystemNode? _rootNode;
    private int _hoveredIndex = -1;
    private RectangleF _donutBounds;
    private float _innerRadius;
    private float _outerRadius;

    public bool IsDarkTheme { get; set; } = true;

    public event EventHandler<FileSystemNode>? SliceClicked;
    public event EventHandler<FileSystemNode>? SliceDoubleClicked;

    public PieChartControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);
        Font = new Font("Segoe UI", 9F);
    }

    public void SetNode(FileSystemNode? node)
    {
        _rootNode = node;
        _hoveredIndex = -1;
        BuildSlices();
        Invalidate();
    }

    private void BuildSlices()
    {
        _slices.Clear();
        if (_rootNode == null || _rootNode.Size <= 0) return;

        var children = _rootNode.IsDirectory
            ? _rootNode.GetChildren(SortColumn.Size, false).Where(c => c.Size > 0).ToList()
            : new List<FileSystemNode> { _rootNode };

        if (children.Count == 0) return;

        long total = children.Sum(c => c.Size);
        if (total <= 0) return;

        const int maxDirectSlices = 9;
        float currentAngle = -90f;

        for (int i = 0; i < Math.Min(maxDirectSlices, children.Count); i++)
        {
            var c = children[i];
            double pct = (double)c.Size / total * 100.0;
            float sweep = (float)(360.0 * c.Size / total);
            var (c1, c2) = NeonPalette[i % (NeonPalette.Length - 1)];

            _slices.Add(new Slice
            {
                Label = c.Name,
                Size = c.Size,
                Percent = pct,
                StartAngle = currentAngle,
                SweepAngle = sweep,
                StartColor = c1,
                EndColor = c2,
                Node = c
            });
            currentAngle += sweep;
        }

        if (children.Count > maxDirectSlices)
        {
            long otherSize = children.Skip(maxDirectSlices).Sum(c => c.Size);
            if (otherSize > 0)
            {
                double pct = (double)otherSize / total * 100.0;
                float sweep = (float)(360.0 * otherSize / total);
                var (c1, c2) = NeonPalette[^1];
                int restCount = children.Count - maxDirectSlices;
                string otherLabel = L.Get($"Diğer ({restCount} öğe)", $"Other ({restCount} items)");

                _slices.Add(new Slice
                {
                    Label = otherLabel,
                    Size = otherSize,
                    Percent = pct,
                    StartAngle = currentAngle,
                    SweepAngle = sweep,
                    StartColor = c1,
                    EndColor = c2,
                    Node = null
                });
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        Color canvasBg = IsDarkTheme ? Color.FromArgb(20, 23, 31) : Color.FromArgb(242, 245, 250);
        Color textPrimary = IsDarkTheme ? Color.FromArgb(241, 245, 249) : Color.FromArgb(15, 23, 42);
        Color textMuted = IsDarkTheme ? Color.FromArgb(148, 163, 184) : Color.FromArgb(100, 116, 139);
        Color cardHover = IsDarkTheme ? Color.FromArgb(35, 42, 56) : Color.FromArgb(228, 235, 245);
        g.Clear(canvasBg);

        if (_slices.Count == 0 || _rootNode == null)
        {
            TextRenderer.DrawText(
                g, L.Get("Grafiği görmek için bir klasör tarayın.", "Scan a folder to view the storage chart."),
                Font, ClientRectangle, textMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        int legendRowH = 26;
        int legendHeight = _slices.Count * legendRowH + 16;
        int availChartH = Math.Max(150, Height - legendHeight - 26);
        int diameter = Math.Max(130, Math.Min(Width - 52, availChartH));

        float cx = Width / 2f;
        float cy = 18 + diameter / 2f;
        _outerRadius = diameter / 2f;
        _innerRadius = _outerRadius * 0.54f;
        _donutBounds = new RectangleF(cx - _outerRadius, cy - _outerRadius, diameter, diameter);

        // Soft ambient glow ring behind the donut
        using (var trackPen = new Pen(IsDarkTheme ? Color.FromArgb(32, 38, 50) : Color.FromArgb(220, 228, 238), _outerRadius - _innerRadius))
        {
            float midR = (_outerRadius + _innerRadius) / 2f;
            g.DrawEllipse(trackPen, cx - midR, cy - midR, midR * 2f, midR * 2f);
        }

        bool anyHover = _hoveredIndex >= 0 && _hoveredIndex < _slices.Count;

        // Draw slices (non-hovered first, then hovered on top with pop-out glow)
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < _slices.Count; i++)
            {
                bool isHovered = i == _hoveredIndex;
                if ((pass == 0 && isHovered) || (pass == 1 && !isHovered)) continue;

                var slice = _slices[i];
                if (slice.SweepAngle < 0.15f) continue;

                float popOffset = isHovered ? 7f : 0f;
                double midRad = (slice.StartAngle + slice.SweepAngle / 2.0) * Math.PI / 180.0;
                float ox = (float)(Math.Cos(midRad) * popOffset);
                float oy = (float)(Math.Sin(midRad) * popOffset);

                var shiftedOuter = new RectangleF(
                    _donutBounds.X + ox, _donutBounds.Y + oy,
                    _donutBounds.Width, _donutBounds.Height);
                var shiftedInner = new RectangleF(
                    cx - _innerRadius + ox, cy - _innerRadius + oy,
                    _innerRadius * 2f, _innerRadius * 2f);

                using var slicePath = CreateDonutSlicePath(shiftedOuter, shiftedInner, slice.StartAngle, slice.SweepAngle);

                // Subtle neon outer glow when hovered
                if (isHovered)
                {
                    using var glowPen = new Pen(Color.FromArgb(95, slice.StartColor), 5f) { LineJoin = LineJoin.Round };
                    g.DrawPath(glowPen, slicePath);
                }

                int alpha = (!anyHover || isHovered) ? 255 : 185;
                Color c1 = Color.FromArgb(alpha, isHovered ? ControlPaint.Light(slice.StartColor, 0.15f) : slice.StartColor);
                Color c2 = Color.FromArgb(alpha, slice.EndColor);

                using (var lgb = new LinearGradientBrush(shiftedOuter, c1, c2, 135f))
                {
                    g.FillPath(lgb, slicePath);
                }

                // Clean canvas-colored gap separator (no harsh black lines)
                if (_slices.Count > 1)
                {
                    using var gapPen = new Pen(isHovered ? Color.FromArgb(220, Color.White) : canvasBg, isHovered ? 1.5f : 2.2f)
                    {
                        LineJoin = LineJoin.Round
                    };
                    g.DrawPath(gapPen, slicePath);
                }
            }
        }

        // Center hub circle with subtle glass border
        var hubRect = new RectangleF(cx - _innerRadius + 2, cy - _innerRadius + 2, (_innerRadius - 2) * 2f, (_innerRadius - 2) * 2f);
        using (var hubBrush = new SolidBrush(canvasBg))
        {
            g.FillEllipse(hubBrush, hubRect);
        }
        Color hubRingColor = anyHover
            ? Color.FromArgb(130, _slices[_hoveredIndex].StartColor)
            : (IsDarkTheme ? Color.FromArgb(48, 56, 72) : Color.FromArgb(203, 213, 225));
        using (var hubPen = new Pen(hubRingColor, 1.3f))
        {
            g.DrawEllipse(hubPen, hubRect);
        }

        // Dynamic center readout (hovered slice OR root summary)
        int hubTextW = (int)(_innerRadius * 1.65f);
        int hubTextX = (int)(cx - hubTextW / 2f);

        using var labelFont = new Font("Segoe UI Semibold", 8.5F);
        using var bigSizeFont = new Font("Segoe UI Semibold", 11.5F);
        using var subFont = new Font("Segoe UI", 8.2F);

        if (anyHover)
        {
            var hs = _slices[_hoveredIndex];
            TextRenderer.DrawText(g, hs.Label, labelFont,
                new Rectangle(hubTextX, (int)(cy - 28), hubTextW, 18),
                hs.StartColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            TextRenderer.DrawText(g, SizeFormatter.FormatAuto(hs.Size), bigSizeFont,
                new Rectangle(hubTextX, (int)(cy - 9), hubTextW, 22),
                textPrimary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            TextRenderer.DrawText(g, $"{hs.Percent:F1}%", subFont,
                new Rectangle(hubTextX, (int)(cy + 14), hubTextW, 16),
                textMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        else
        {
            TextRenderer.DrawText(g, _rootNode.Name, labelFont,
                new Rectangle(hubTextX, (int)(cy - 26), hubTextW, 18),
                textMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            TextRenderer.DrawText(g, SizeFormatter.FormatAuto(_rootNode.Size), bigSizeFont,
                new Rectangle(hubTextX, (int)(cy - 7), hubTextW, 22),
                textPrimary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            string countLabel = L.Get($"{_slices.Count} grup", $"{_slices.Count} groups");
            TextRenderer.DrawText(g, countLabel, subFont,
                new Rectangle(hubTextX, (int)(cy + 15), hubTextW, 16),
                textMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        // Interactive Legend List
        int ly = (int)_donutBounds.Bottom + 18;
        int lx = 14;
        int lw = Math.Max(120, Width - 28);

        using var legNameFont = new Font("Segoe UI", 8.8F);
        using var legBoldFont = new Font("Segoe UI Semibold", 8.8F);
        using var legValFont = new Font("Segoe UI", 8.5F);

        for (int i = 0; i < _slices.Count; i++)
        {
            if (ly + legendRowH > Height - 4) break;

            var s = _slices[i];
            bool isHovered = i == _hoveredIndex;
            var rowRect = new Rectangle(lx, ly, lw, legendRowH - 2);
            s.LegendBounds = rowRect;

            if (isHovered)
            {
                using var rp = DwmHelper.CreateRoundedRect(rowRect, 6);
                using var rb = new SolidBrush(cardHover);
                g.FillPath(rb, rp);
                using var rpen = new Pen(Color.FromArgb(110, s.StartColor), 1f);
                g.DrawPath(rpen, rp);
            }

            // Rounded neon dot
            using (var dotBrush = new LinearGradientBrush(
                new Rectangle(rowRect.X + 8, rowRect.Y + 7, 10, 10),
                s.StartColor, s.EndColor, 135f))
            {
                g.FillEllipse(dotBrush, rowRect.X + 8, rowRect.Y + 7, 10, 10);
            }

            string valText = $"{SizeFormatter.FormatAuto(s.Size)}  ({s.Percent:F1}%)";
            int valW = TextRenderer.MeasureText(valText, legValFont).Width + 8;

            var nameRect = new Rectangle(rowRect.X + 24, rowRect.Y, Math.Max(40, rowRect.Width - valW - 34), rowRect.Height);
            TextRenderer.DrawText(g, s.Label, isHovered ? legBoldFont : legNameFont, nameRect,
                isHovered ? textPrimary : (IsDarkTheme ? Color.FromArgb(220, 228, 240) : textPrimary),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            var valRect = new Rectangle(rowRect.Right - valW - 8, rowRect.Y, valW, rowRect.Height);
            TextRenderer.DrawText(g, valText, legValFont, valRect,
                isHovered ? s.StartColor : textMuted,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            ly += legendRowH;
        }
    }

    private static GraphicsPath CreateDonutSlicePath(RectangleF outer, RectangleF inner, float startAngle, float sweepAngle)
    {
        var path = new GraphicsPath();
        if (sweepAngle >= 359.8f)
        {
            path.AddEllipse(outer);
            path.AddEllipse(inner);
            path.FillMode = FillMode.Alternate;
            return path;
        }

        path.AddArc(outer, startAngle, sweepAngle);
        path.AddArc(inner, startAngle + sweepAngle, -sweepAngle);
        path.CloseFigure();
        return path;
    }

    private int HitTest(Point pt)
    {
        // 1. Check legend rows
        for (int i = 0; i < _slices.Count; i++)
        {
            if (_slices[i].LegendBounds.Contains(pt))
            {
                return i;
            }
        }

        // 2. Check donut ring
        if (_slices.Count == 0 || _outerRadius <= 0) return -1;
        float cx = _donutBounds.X + _outerRadius;
        float cy = _donutBounds.Y + _outerRadius;
        float dx = pt.X - cx;
        float dy = pt.Y - cy;
        float dist = MathF.Sqrt(dx * dx + dy * dy);

        if (dist >= _innerRadius && dist <= _outerRadius + 8f)
        {
            float angle = MathF.Atan2(dy, dx) * 180f / MathF.PI; // -180..180
            // Normalize to match StartAngle (-90..270)
            if (angle < -90f) angle += 360f;

            for (int i = 0; i < _slices.Count; i++)
            {
                var s = _slices[i];
                if (angle >= s.StartAngle && angle <= s.StartAngle + s.SweepAngle)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.Location);
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Cursor = hit >= 0 && _slices[hit].Node != null ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        int hit = HitTest(e.Location);
        if (hit >= 0 && _slices[hit].Node is { } node)
        {
            SliceClicked?.Invoke(this, node);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        int hit = HitTest(e.Location);
        if (hit >= 0 && _slices[hit].Node is { } node)
        {
            SliceDoubleClicked?.Invoke(this, node);
        }
    }
}
