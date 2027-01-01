using System.Drawing.Drawing2D;
using DiskLoom.Models;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public sealed class TreemapControl : Control
{
    private sealed class Tile
    {
        public required FileSystemNode Node { get; init; }
        public RectangleF Bounds { get; init; }
        public Color PrimaryColor { get; init; }
        public Color SecondaryColor { get; init; }
        public bool IsGroupHeader { get; init; }
        public int Depth { get; init; }
    }

    // DiskLoom neon glassmorphism palette (start -> end diagonal gradient pairs)
    private static readonly (Color Start, Color End)[] NeonPalette =
    {
        (Color.FromArgb(56, 189, 248), Color.FromArgb(37, 99, 235)),   // Electric Sky -> Cobalt Blue
        (Color.FromArgb(45, 212, 191), Color.FromArgb(13, 148, 136)),  // Luminous Cyan -> Deep Teal
        (Color.FromArgb(167, 139, 250), Color.FromArgb(109, 40, 217)), // Soft Lavender -> Neon Violet
        (Color.FromArgb(129, 140, 248), Color.FromArgb(67, 56, 202)),  // Periwinkle -> Indigo
        (Color.FromArgb(251, 113, 133), Color.FromArgb(190, 18, 60)),  // Coral Rose -> Crimson
        (Color.FromArgb(251, 191, 36), Color.FromArgb(217, 119, 6)),   // Golden Amber -> Deep Ochre
        (Color.FromArgb(52, 211, 153), Color.FromArgb(5, 150, 105)),   // Mint Emerald -> Forest
        (Color.FromArgb(232, 121, 249), Color.FromArgb(162, 28, 175))  // Neon Fuchsia -> Magenta
    };

    private readonly List<Tile> _tiles = new();
    private readonly ToolTip _toolTip = new() { AutoPopDelay = 10000, InitialDelay = 200, ReshowDelay = 100 };

    private FileSystemNode? _rootNode;
    private Tile? _hoveredTile;
    private Tile? _selectedTile;

    public bool IsDarkTheme { get; set; } = true;
    public FileSystemNode? HoveredNode => _hoveredTile?.Node;
    public FileSystemNode? SelectedNode => _selectedTile?.Node;

    public event EventHandler<FileSystemNode>? TileClicked;
    public event EventHandler<FileSystemNode>? TileDoubleClicked;

    public TreemapControl()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw,
            true);

        Font = new Font("Segoe UI", 8.5F);
        Cursor = Cursors.Hand;
    }

    public void SetNode(FileSystemNode? node)
    {
        _rootNode = node;
        _hoveredTile = null;
        _selectedTile = null;
        RecalculateLayout();
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        RecalculateLayout();
    }

    private void RecalculateLayout()
    {
        _tiles.Clear();
        if (_rootNode == null || _rootNode.Size <= 0 || Width < 24 || Height < 24) return;

        var area = new RectangleF(8, 8, Width - 16, Height - 16);
        var items = _rootNode.IsDirectory
            ? _rootNode.GetChildren(SortColumn.Size, false).Where(c => c.Size > 0).Take(120).ToList()
            : new List<FileSystemNode> { _rootNode };

        if (items.Count == 0) return;

        LayoutSquarified(items, area, depth: 0);
    }

    private void LayoutSquarified(List<FileSystemNode> nodes, RectangleF rect, int depth)
    {
        if (nodes.Count == 0 || rect.Width < 4 || rect.Height < 4) return;

        double totalSize = nodes.Sum(n => (double)n.Size);
        if (totalSize <= 0) return;

        var remaining = new List<FileSystemNode>(nodes);
        var currentRect = rect;

        while (remaining.Count > 0 && currentRect.Width >= 3 && currentRect.Height >= 3)
        {
            bool horizontal = currentRect.Width >= currentRect.Height;
            double shortSide = horizontal ? currentRect.Height : currentRect.Width;
            double remTotal = remaining.Sum(n => (double)n.Size);
            if (remTotal <= 0) break;

            double scale = (currentRect.Width * currentRect.Height) / remTotal;

            var row = new List<FileSystemNode>();
            double rowArea = 0;

            foreach (var item in remaining)
            {
                double itemArea = item.Size * scale;
                if (row.Count == 0)
                {
                    row.Add(item);
                    rowArea = itemArea;
                }
                else
                {
                    double worstBefore = WorstAspect(row, rowArea, shortSide, scale);
                    row.Add(item);
                    double worstAfter = WorstAspect(row, rowArea + itemArea, shortSide, scale);
                    if (worstAfter <= worstBefore)
                    {
                        rowArea += itemArea;
                    }
                    else
                    {
                        row.RemoveAt(row.Count - 1);
                        break;
                    }
                }
            }

            double stripThickness = shortSide > 0 ? rowArea / shortSide : 0;
            float offset = 0;

            foreach (var item in row)
            {
                double itemArea = item.Size * scale;
                float itemLength = stripThickness > 0 ? (float)(itemArea / stripThickness) : 0;

                RectangleF tileRect = horizontal
                    ? new RectangleF(currentRect.X, currentRect.Y + offset, (float)stripThickness, itemLength)
                    : new RectangleF(currentRect.X + offset, currentRect.Y, itemLength, (float)stripThickness);

                offset += itemLength;

                if (tileRect.Width >= 3 && tileRect.Height >= 3)
                {
                    var (c1, c2) = GetNodeGradient(item, depth);
                    bool canSubdivide = depth == 0 && item.IsDirectory && item.HasChildren &&
                                        tileRect.Width >= 78 && tileRect.Height >= 58;

                    if (canSubdivide)
                    {
                        _tiles.Add(new Tile
                        {
                            Node = item,
                            Bounds = tileRect,
                            PrimaryColor = c1,
                            SecondaryColor = c2,
                            IsGroupHeader = true,
                            Depth = depth
                        });

                        var innerRect = new RectangleF(
                            tileRect.X + 6,
                            tileRect.Y + 26,
                            tileRect.Width - 12,
                            tileRect.Height - 32);

                        var subItems = item.GetChildren(SortColumn.Size, false).Where(c => c.Size > 0).Take(40).ToList();
                        if (subItems.Count > 0 && innerRect.Width > 8 && innerRect.Height > 8)
                        {
                            LayoutSquarified(subItems, innerRect, depth + 1);
                        }
                    }
                    else
                    {
                        _tiles.Add(new Tile
                        {
                            Node = item,
                            Bounds = tileRect,
                            PrimaryColor = c1,
                            SecondaryColor = c2,
                            IsGroupHeader = false,
                            Depth = depth
                        });
                    }
                }
            }

            remaining.RemoveRange(0, row.Count);

            if (horizontal)
            {
                currentRect = new RectangleF(
                    currentRect.X + (float)stripThickness,
                    currentRect.Y,
                    Math.Max(0, currentRect.Width - (float)stripThickness),
                    currentRect.Height);
            }
            else
            {
                currentRect = new RectangleF(
                    currentRect.X,
                    currentRect.Y + (float)stripThickness,
                    currentRect.Width,
                    Math.Max(0, currentRect.Height - (float)stripThickness));
            }
        }
    }

    private static double WorstAspect(List<FileSystemNode> row, double rowArea, double shortSide, double scale)
    {
        if (row.Count == 0 || rowArea <= 0 || shortSide <= 0) return double.MaxValue;
        double s2 = shortSide * shortSide;
        double a2 = rowArea * rowArea;
        double minA = double.MaxValue;
        double maxA = 0;

        foreach (var item in row)
        {
            double a = item.Size * scale;
            if (a < minA) minA = a;
            if (a > maxA) maxA = a;
        }

        if (minA <= 0) return double.MaxValue;
        return Math.Max((s2 * maxA) / a2, a2 / (s2 * minA));
    }

    private static (Color Start, Color End) GetNodeGradient(FileSystemNode node, int depth)
    {
        if (node.IsDirectory)
        {
            int hash = Math.Abs(StringComparer.OrdinalIgnoreCase.GetHashCode(node.Name));
            var pair = NeonPalette[hash % NeonPalette.Length];
            if (depth > 0)
            {
                // Shift slightly for child directories so they contrast cleanly inside parent cards
                var alt = NeonPalette[(hash + 2) % NeonPalette.Length];
                return alt;
            }
            return pair;
        }

        Color baseCol = FileCategoryHelper.GetColorForNode(node);
        return (ControlPaint.Light(baseCol, 0.22f), ControlPaint.Dark(baseCol, 0.16f));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        Color canvasBg = IsDarkTheme ? Color.FromArgb(20, 23, 31) : Color.FromArgb(238, 242, 248);
        g.Clear(canvasBg);

        if (_tiles.Count == 0)
        {
            Color muted = IsDarkTheme ? Color.FromArgb(148, 163, 184) : Color.FromArgb(100, 116, 139);
            TextRenderer.DrawText(
                g, L.Get("Ağaç haritasını görmek için bir klasör tarayın.", "Scan a folder to view the interactive Treemap."), Font, ClientRectangle, muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }

        long rootSize = Math.Max(1, _rootNode?.Size ?? 1);

        using var groupTitleFont = new Font("Segoe UI Semibold", 8.5F);
        using var groupSizeFont = new Font("Segoe UI", 8F);
        using var tileTitleBigFont = new Font("Segoe UI Semibold", 10F);
        using var tileTitleMedFont = new Font("Segoe UI Semibold", 8.5F);
        using var tileSizeFont = new Font("Segoe UI", 8.5F);
        using var badgeFont = new Font("Segoe UI Semibold", 7.5F);

        foreach (var tile in _tiles)
        {
            // Breathing gap between tiles
            float inset = tile.IsGroupHeader ? 2.5f : 2f;
            var r = new Rectangle(
                (int)Math.Round(tile.Bounds.X + inset),
                (int)Math.Round(tile.Bounds.Y + inset),
                (int)Math.Round(tile.Bounds.Width - inset * 2),
                (int)Math.Round(tile.Bounds.Height - inset * 2));

            if (r.Width < 3 || r.Height < 3) continue;

            bool isHovered = ReferenceEquals(tile, _hoveredTile);
            bool isSelected = ReferenceEquals(tile, _selectedTile);
            int radius = Math.Min(tile.IsGroupHeader ? 9 : 7, Math.Min(r.Width, r.Height) / 3);
            radius = Math.Max(2, radius);

            if (tile.IsGroupHeader)
            {
                DrawGroupCard(g, tile, r, radius, isHovered, isSelected, groupTitleFont, groupSizeFont);
            }
            else
            {
                DrawGlassTile(g, tile, r, radius, isHovered, isSelected, rootSize,
                    tileTitleBigFont, tileTitleMedFont, tileSizeFont, badgeFont);
            }
        }
    }

    private void DrawGroupCard(
        Graphics g, Tile tile, Rectangle r, int radius,
        bool isHovered, bool isSelected, Font titleFont, Font sizeFont)
    {
        using var path = DwmHelper.CreateRoundedRect(r, radius);

        // Dark frosted-glass card subtly tinted with the folder's neon hue
        Color baseBg = IsDarkTheme ? Color.FromArgb(27, 32, 44) : Color.FromArgb(248, 250, 253);
        Color tintTop = Blend(baseBg, tile.PrimaryColor, IsDarkTheme ? (isHovered ? 0.24f : 0.16f) : 0.14f);
        Color tintBot = Blend(baseBg, tile.SecondaryColor, IsDarkTheme ? 0.08f : 0.05f);

        using (var bgBrush = new LinearGradientBrush(r, tintTop, tintBot, LinearGradientMode.Vertical))
        {
            g.FillPath(bgBrush, path);
        }

        // Subtle glowing border
        Color borderCol = isSelected
            ? Color.FromArgb(230, 56, 189, 248)
            : isHovered
                ? Color.FromArgb(210, tile.PrimaryColor)
                : Color.FromArgb(IsDarkTheme ? 90 : 120, tile.PrimaryColor);

        using (var borderPen = new Pen(borderCol, isSelected || isHovered ? 1.6f : 1f))
        {
            g.DrawPath(borderPen, path);
        }

        // Top glass specular line
        if (r.Width > radius * 2 + 6)
        {
            using var sheen = new Pen(Color.FromArgb(IsDarkTheme ? 48 : 140, Color.White), 1f);
            g.DrawLine(sheen, r.X + radius, r.Y + 1, r.Right - radius, r.Y + 1);
        }

        // Neon accent dot + folder name + size
        int dotSize = 7;
        var dotRect = new RectangleF(r.X + 8, r.Y + 9, dotSize, dotSize);
        using (var dotBrush = new SolidBrush(tile.PrimaryColor))
        {
            g.FillEllipse(dotBrush, dotRect);
        }

        string sizeText = SizeFormatter.FormatAuto(tile.Node.Size);
        var sizeMeasure = TextRenderer.MeasureText(sizeText, sizeFont, new Size(r.Width, 20), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        bool showSizeSeparately = r.Width >= sizeMeasure.Width + 68;

        Color titleColor = IsDarkTheme ? Color.FromArgb(241, 245, 249) : Color.FromArgb(15, 23, 42);
        Color sizeColor = IsDarkTheme ? Color.FromArgb(180, 203, 224) : Color.FromArgb(71, 85, 105);

        int nameRight = showSizeSeparately ? r.Right - sizeMeasure.Width - 10 : r.Right - 6;
        var nameRect = new Rectangle(r.X + 20, r.Y + 3, Math.Max(10, nameRight - (r.X + 20)), 20);
        TextRenderer.DrawText(
            g, tile.Node.Name, titleFont, nameRect, titleColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        if (showSizeSeparately)
        {
            var sizeRect = new Rectangle(nameRight + 2, r.Y + 3, sizeMeasure.Width + 4, 20);
            TextRenderer.DrawText(
                g, sizeText, sizeFont, sizeRect, sizeColor,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    private void DrawGlassTile(
        Graphics g, Tile tile, Rectangle r, int radius,
        bool isHovered, bool isSelected, long rootSize,
        Font bigFont, Font medFont, Font sizeFont, Font badgeFont)
    {
        using var path = DwmHelper.CreateRoundedRect(r, radius);

        // Rich translucent neon-glass diagonal gradient
        Color c1 = isHovered ? Blend(tile.PrimaryColor, Color.White, 0.16f) : tile.PrimaryColor;
        Color c2 = isHovered ? Blend(tile.SecondaryColor, tile.PrimaryColor, 0.25f) : tile.SecondaryColor;

        // Slightly deepen in dark mode for glassy sophistication
        if (IsDarkTheme && !isHovered)
        {
            c1 = Blend(c1, Color.FromArgb(18, 22, 32), 0.12f);
            c2 = Blend(c2, Color.FromArgb(14, 18, 28), 0.22f);
        }

        using (var lgb = new LinearGradientBrush(r, c1, c2, 125f))
        {
            g.FillPath(lgb, path);
        }

        // Upper frosted-glass sheen overlay for authentic Glassmorphism depth
        if (r.Height >= 22 && r.Width >= 22)
        {
            var savedClip = g.Clip;
            g.SetClip(path, CombineMode.Intersect);
            var sheenRect = new Rectangle(r.X, r.Y, r.Width, Math.Max(8, (int)(r.Height * 0.42f)));
            using (var sheenBrush = new LinearGradientBrush(
                sheenRect,
                Color.FromArgb(isHovered ? 52 : 34, Color.White),
                Color.FromArgb(0, Color.White),
                LinearGradientMode.Vertical))
            {
                g.FillRectangle(sheenBrush, sheenRect);
            }
            g.Clip = savedClip;
        }

        // Top specular glass highlight edge
        if (r.Width > radius * 2 + 6 && r.Height >= 10)
        {
            using var topEdge = new Pen(Color.FromArgb(isHovered ? 150 : 95, Color.White), 1f);
            g.DrawLine(topEdge, r.X + radius, r.Y + 1, r.Right - radius, r.Y + 1);
        }

        // Crisp neon/glass rim border
        if (isSelected || isHovered)
        {
            Color glowCol = isSelected ? Color.FromArgb(240, 255, 255, 255) : Color.FromArgb(220, 255, 255, 255);
            using var glowPen = new Pen(Color.FromArgb(95, tile.PrimaryColor), 3.2f);
            g.DrawPath(glowPen, path);
            using var hiPen = new Pen(glowCol, 1.5f);
            g.DrawPath(hiPen, path);
        }
        else
        {
            using var rimPen = new Pen(Color.FromArgb(IsDarkTheme ? 58 : 75, Color.White), 1f);
            g.DrawPath(rimPen, path);
        }

        // Typography inside tile
        if (r.Width >= 48 && r.Height >= 24)
        {
            bool isLarge = r.Width >= 130 && r.Height >= 64;
            Font titleFont = isLarge ? bigFont : medFont;
            int padX = isLarge ? 10 : 6;
            int padY = isLarge ? 8 : 4;

            double pct = (double)tile.Node.Size / rootSize * 100.0;
            bool showBadge = isLarge && r.Width >= 145 && r.Height >= 76 && pct >= 0.5;
            int badgeW = 0;

            if (showBadge)
            {
                string pctStr = $"{pct:F1}%";
                var bSize = TextRenderer.MeasureText(pctStr, badgeFont, new Size(80, 20), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                badgeW = bSize.Width + 10;
                var badgeRect = new Rectangle(r.Right - badgeW - padX, r.Y + padY, badgeW, 18);
                using var bp = DwmHelper.CreateRoundedRect(badgeRect, 9);
                using var bb = new SolidBrush(Color.FromArgb(72, 0, 0, 0));
                g.FillPath(bb, bp);
                TextRenderer.DrawText(
                    g, pctStr, badgeFont, badgeRect, Color.FromArgb(240, Color.White),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            int titleAvailW = Math.Max(12, r.Width - padX * 2 - (showBadge ? badgeW + 6 : 0));
            var titleRect = new Rectangle(r.X + padX, r.Y + padY, titleAvailW, isLarge ? 22 : 18);

            // Subtle dark shadow behind white text for effortless legibility
            var shadowRect = new Rectangle(titleRect.X, titleRect.Y + 1, titleRect.Width, titleRect.Height);
            TextRenderer.DrawText(
                g, tile.Node.Name, titleFont, shadowRect, Color.FromArgb(90, 0, 0, 0),
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(
                g, tile.Node.Name, titleFont, titleRect, Color.White,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            if (r.Height >= 40)
            {
                string sizeStr = SizeFormatter.FormatAuto(tile.Node.Size);
                var sizeRect = new Rectangle(r.X + padX, titleRect.Bottom + 1, Math.Max(12, r.Width - padX * 2), 18);
                TextRenderer.DrawText(
                    g, sizeStr, sizeFont, sizeRect, Color.FromArgb(225, 241, 245, 249),
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    private static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    private Tile? HitTest(Point pt)
    {
        for (int i = _tiles.Count - 1; i >= 0; i--)
        {
            if (_tiles[i].Bounds.Contains(pt))
            {
                return _tiles[i];
            }
        }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = HitTest(e.Location);
        if (!ReferenceEquals(hit, _hoveredTile))
        {
            _hoveredTile = hit;
            Invalidate();

            if (hit != null && _rootNode != null)
            {
                double pct = _rootNode.Size > 0 ? (double)hit.Node.Size / _rootNode.Size * 100.0 : 0;
                string tip = $"{hit.Node.Name}\n{L.Get("Boyut", "Size")}: {SizeFormatter.FormatAuto(hit.Node.Size)} ({pct:F1}%)\n{L.Get("Yol", "Path")}: {hit.Node.FullPath}";
                _toolTip.SetToolTip(this, tip);
            }
            else
            {
                _toolTip.SetToolTip(this, string.Empty);
            }
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredTile != null)
        {
            _hoveredTile = null;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var hit = HitTest(e.Location);
        if (hit != null)
        {
            _selectedTile = hit;
            Invalidate();
            TileClicked?.Invoke(this, hit.Node);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left) return;
        var hit = HitTest(e.Location);
        if (hit != null)
        {
            TileDoubleClicked?.Invoke(this, hit.Node);
        }
    }
}
