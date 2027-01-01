using System.Drawing.Drawing2D;
using System.Text.RegularExpressions;
using DiskLoom.Models;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public sealed class TreeListView : Control
{
    private sealed class ColumnDef
    {
        public string Title { get; set; } = string.Empty;
        public SortColumn SortKey { get; init; }
        public int Width { get; set; }
        public bool RightAlign { get; init; }
    }

    private readonly struct VisibleRow
    {
        public FileSystemNode Node { get; init; }
        public int Depth { get; init; }
    }

    private readonly ColumnDef[] _columns =
    {
        new() { Title = "Ad", SortKey = SortColumn.Name, Width = 310, RightAlign = false },
        new() { Title = "Boyut", SortKey = SortColumn.Size, Width = 108, RightAlign = true },
        new() { Title = "Ayrılan", SortKey = SortColumn.AllocatedSize, Width = 108, RightAlign = true },
        new() { Title = "Yüzde", SortKey = SortColumn.Percent, Width = 148, RightAlign = false },
        new() { Title = "Dosya", SortKey = SortColumn.FileCount, Width = 98, RightAlign = true },
        new() { Title = "Klasör", SortKey = SortColumn.FolderCount, Width = 88, RightAlign = true },
        new() { Title = "Son Değişiklik", SortKey = SortColumn.LastModified, Width = 142, RightAlign = false }
    };

    private readonly List<VisibleRow> _visibleRows = new();

    private FileSystemNode? _rootNode;
    private FileSystemNode? _selectedNode;
    private int _hoveredRowIndex = -1;
    private string _filterText = string.Empty;
    private Regex? _filterRegex;

    private int _resizingColIndex = -1;
    private int _resizeStartX;
    private int _resizeStartWidth;

    // Sleek custom Fluent scrollbars
    private int _vScrollValue;
    private int _hScrollValue;
    private bool _vScrollVisible;
    private bool _hScrollVisible;
    private bool _draggingVThumb;
    private bool _draggingHThumb;
    private int _dragStartMouse;
    private int _dragStartScroll;
    private bool _hoverVThumb;
    private bool _hoverHThumb;

    private const int ScrollBarThickness = 11;
    private const int HeaderHeight = 34;
    private const int RowHeight = 28;
    private const int IndentWidth = 20;

    public SortColumn CurrentSortColumn { get; private set; } = SortColumn.Size;
    public bool SortAscending { get; private set; } = false;
    public SizeUnit SizeUnit { get; set; } = SizeUnit.Auto;
    public bool ShowInlineBars { get; set; } = true;
    public bool PercentRelativeToRoot { get; set; } = false;
    public bool IsDarkTheme { get; set; } = false;

    public FileSystemNode? RootNode => _rootNode;
    public FileSystemNode? SelectedNode => _selectedNode;

    public event EventHandler<FileSystemNode?>? SelectedNodeChanged;
    public event EventHandler<FileSystemNode>? NodeDoubleClicked;
    public event EventHandler<FileSystemNode>? DeleteRequested;
    public event EventHandler<(SortColumn Column, bool Ascending)>? SortChanged;

    public TreeListView()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.UserPaint |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);

        Font = new Font("Segoe UI", 9F);
    }

    public void ApplyLanguage()
    {
        _columns[0].Title = L.Get("Ad", "Name");
        _columns[1].Title = L.Get("Boyut", "Size");
        _columns[2].Title = L.Get("Ayrılan", "Allocated");
        _columns[3].Title = L.Get("Yüzde", "Percent");
        _columns[4].Title = L.Get("Dosya", "Files");
        _columns[5].Title = L.Get("Klasör", "Folders");
        _columns[6].Title = L.Get("Son Değişiklik", "Last Modified");
        Invalidate();
    }

    public void SetRootNode(FileSystemNode? root)
    {
        _rootNode = root;
        _selectedNode = root;
        _vScrollValue = 0;
        _hScrollValue = 0;
        RebuildVisibleRows();
        SelectedNodeChanged?.Invoke(this, _selectedNode);
    }

    public void SetFilter(string filterText)
    {
        _filterText = filterText.Trim();
        if (string.IsNullOrEmpty(_filterText))
        {
            _filterRegex = null;
        }
        else if (_filterText.Contains('*') || _filterText.Contains('?'))
        {
            string pattern = "^" + Regex.Escape(_filterText).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            _filterRegex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
        else
        {
            _filterRegex = null;
        }

        RebuildVisibleRows();
    }

    public void SortBy(SortColumn column, bool? ascending = null)
    {
        if (ascending.HasValue)
        {
            CurrentSortColumn = column;
            SortAscending = ascending.Value;
        }
        else if (CurrentSortColumn == column)
        {
            SortAscending = !SortAscending;
        }
        else
        {
            CurrentSortColumn = column;
            SortAscending = column == SortColumn.Name;
        }

        _rootNode?.SortTreeParallel(CurrentSortColumn, SortAscending);
        RebuildVisibleRows();
        SortChanged?.Invoke(this, (CurrentSortColumn, SortAscending));
    }

    public void ExpandToLevel(int level)
    {
        if (_rootNode == null) return;
        _rootNode.ExpandToLevel(level);
        RebuildVisibleRows();
    }

    public void SelectAndRevealNode(FileSystemNode target)
    {
        if (_rootNode == null) return;

        var curr = target.Parent;
        while (curr != null)
        {
            curr.IsExpanded = true;
            curr = curr.Parent;
        }

        _selectedNode = target;
        RebuildVisibleRows();

        int idx = _visibleRows.FindIndex(r =>
            ReferenceEquals(r.Node, target) ||
            (!target.IsDirectory && !r.Node.IsDirectory &&
             ReferenceEquals(r.Node.Parent, target.Parent) &&
             string.Equals(r.Node.Name, target.Name, StringComparison.OrdinalIgnoreCase)));
        if (idx >= 0)
        {
            _selectedNode = _visibleRows[idx].Node;
            EnsureRowVisible(idx);
        }

        Invalidate();
        SelectedNodeChanged?.Invoke(this, _selectedNode);
    }

    public void RefreshTree()
    {
        RebuildVisibleRows();
        Invalidate();
    }

    public void RebuildVisibleRows()
    {
        _visibleRows.Clear();
        if (_rootNode != null)
        {
            if (string.IsNullOrEmpty(_filterText))
            {
                CollectVisible(_rootNode, 0);
            }
            else
            {
                CollectFiltered(_rootNode, 0);
            }
        }

        UpdateScrollBars();
        Invalidate();
    }

    private void CollectVisible(FileSystemNode node, int depth)
    {
        _visibleRows.Add(new VisibleRow { Node = node, Depth = depth });
        if (node.IsDirectory && node.IsExpanded && node.HasChildren)
        {
            var children = node.GetChildren(CurrentSortColumn, SortAscending);
            for (int i = 0; i < children.Count; i++)
            {
                CollectVisible(children[i], depth + 1);
            }
        }
    }

    private bool CollectFiltered(FileSystemNode node, int depth)
    {
        bool selfMatch = MatchesFilter(node.Name);
        int insertIndex = _visibleRows.Count;
        bool childMatch = false;

        if (node.IsDirectory)
        {
            _visibleRows.Add(new VisibleRow { Node = node, Depth = depth });

            var subDirs = node.SubDirs;
            for (int i = 0; i < subDirs.Count; i++)
            {
                if (CollectFiltered(subDirs[i], depth + 1))
                {
                    childMatch = true;
                }
            }

            var files = node.Files;
            for (int i = 0; i < files.Length; i++)
            {
                if (MatchesFilter(files[i].Name))
                {
                    _visibleRows.Add(new VisibleRow { Node = node.CreateFileNode(in files[i]), Depth = depth + 1 });
                    childMatch = true;
                }
            }

            if (!selfMatch && !childMatch)
            {
                _visibleRows.RemoveAt(insertIndex);
                return false;
            }

            return true;
        }

        if (selfMatch)
        {
            _visibleRows.Add(new VisibleRow { Node = node, Depth = depth });
            return true;
        }

        return false;
    }

    private bool MatchesFilter(string name)
    {
        if (_filterRegex != null)
        {
            return _filterRegex.IsMatch(name);
        }
        return name.Contains(_filterText, StringComparison.OrdinalIgnoreCase);
    }

    private int ContentWidth => Width - (_vScrollVisible ? ScrollBarThickness : 0);
    private int ContentHeight => Height - (_hScrollVisible ? ScrollBarThickness : 0);
    private int TotalColumnsWidth => _columns.Sum(c => c.Width);

    private int MaxVScroll => Math.Max(0, _visibleRows.Count * RowHeight - Math.Max(1, ContentHeight - HeaderHeight));
    private int MaxHScroll => Math.Max(0, TotalColumnsWidth - Math.Max(1, ContentWidth));

    private Rectangle GetVTrackRect() => new(Width - ScrollBarThickness, HeaderHeight, ScrollBarThickness, Math.Max(1, ContentHeight - HeaderHeight));
    private Rectangle GetHTrackRect() => new(0, Height - ScrollBarThickness, Math.Max(1, ContentWidth), ScrollBarThickness);

    private Rectangle GetVThumbRect()
    {
        var track = GetVTrackRect();
        int totalH = Math.Max(1, _visibleRows.Count * RowHeight);
        int viewH = Math.Max(1, ContentHeight - HeaderHeight);
        int thumbH = Math.Clamp((int)((double)viewH / totalH * track.Height), 28, track.Height);
        int maxScroll = MaxVScroll;
        int thumbY = maxScroll > 0
            ? track.Y + (int)((double)_vScrollValue / maxScroll * (track.Height - thumbH))
            : track.Y;
        return new Rectangle(track.X + 2, thumbY + 1, ScrollBarThickness - 4, Math.Max(16, thumbH - 2));
    }

    private Rectangle GetHThumbRect()
    {
        var track = GetHTrackRect();
        int totalW = Math.Max(1, TotalColumnsWidth);
        int viewW = Math.Max(1, ContentWidth);
        int thumbW = Math.Clamp((int)((double)viewW / totalW * track.Width), 32, track.Width);
        int maxScroll = MaxHScroll;
        int thumbX = maxScroll > 0
            ? track.X + (int)((double)_hScrollValue / maxScroll * (track.Width - thumbW))
            : track.X;
        return new Rectangle(thumbX + 1, track.Y + 2, Math.Max(16, thumbW - 2), ScrollBarThickness - 4);
    }

    private void UpdateScrollBars()
    {
        int totalHeight = _visibleRows.Count * RowHeight;
        int viewHeight = Math.Max(1, Height - HeaderHeight);
        _vScrollVisible = totalHeight > viewHeight;

        int totalWidth = TotalColumnsWidth;
        int viewWidth = Math.Max(1, Width - (_vScrollVisible ? ScrollBarThickness : 0));
        _hScrollVisible = totalWidth > viewWidth;

        // Re-check vertical visibility if horizontal scrollbar reduced height
        if (_hScrollVisible)
        {
            _vScrollVisible = totalHeight > Math.Max(1, Height - HeaderHeight - ScrollBarThickness);
        }

        _vScrollValue = _vScrollVisible ? Math.Clamp(_vScrollValue, 0, MaxVScroll) : 0;
        _hScrollValue = _hScrollVisible ? Math.Clamp(_hScrollValue, 0, MaxHScroll) : 0;
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        UpdateScrollBars();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var theme = IsDarkTheme ? ThemePalette.Dark : ThemePalette.Light;

        Color bgColor = theme.CardBg;
        Color altRowColor = IsDarkTheme ? Color.FromArgb(34, 38, 47) : Color.FromArgb(248, 250, 252);
        Color headerBg = theme.SurfaceBg;
        Color headerBorder = theme.Border;
        Color textColor = theme.TextPrimary;
        Color mutedText = theme.TextSecondary;
        Color selectBg = theme.SelectedBg;
        Color hoverBg = theme.HoverBg;
        Color gridLine = theme.SubtleDivider;

        using var bgBrush = new SolidBrush(bgColor);
        g.FillRectangle(bgBrush, ClientRectangle);

        int hOffset = _hScrollVisible ? _hScrollValue : 0;
        int vOffset = _vScrollVisible ? _vScrollValue : 0;
        int clipWidth = ContentWidth;
        int clipHeight = ContentHeight;

        // Draw rows
        if (_visibleRows.Count > 0)
        {
            int firstIndex = Math.Max(0, vOffset / RowHeight);
            int lastIndex = Math.Min(_visibleRows.Count - 1, (vOffset + clipHeight - HeaderHeight) / RowHeight + 1);
            long rootSize = _rootNode?.Size ?? 0;
            int pctTextWidth = TextRenderer.MeasureText(
                g, "100.0%", Font, new Size(int.MaxValue, RowHeight),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width + 4;

            g.SetClip(new Rectangle(0, HeaderHeight, clipWidth, Math.Max(0, clipHeight - HeaderHeight)));

            for (int i = firstIndex; i <= lastIndex; i++)
            {
                var row = _visibleRows[i];
                var node = row.Node;
                int y = HeaderHeight + i * RowHeight - vOffset;
                var rowRect = new Rectangle(0, y, clipWidth, RowHeight);

                bool isSelected = ReferenceEquals(node, _selectedNode);
                bool isHovered = i == _hoveredRowIndex;

                Color rowBg = isSelected ? selectBg : (isHovered ? hoverBg : (i % 2 == 1 ? altRowColor : bgColor));
                using (var rb = new SolidBrush(rowBg))
                {
                    g.FillRectangle(rb, rowRect);
                }

                // Bottom separator
                using (var pen = new Pen(gridLine))
                {
                    g.DrawLine(pen, 0, y + RowHeight - 1, clipWidth, y + RowHeight - 1);
                }

                double pct = PercentRelativeToRoot ? node.PercentOfRoot(rootSize) : node.PercentOfParent;

                int x = -hOffset;
                for (int c = 0; c < _columns.Length; c++)
                {
                    int colW = _columns[c].Width;
                    var cellRect = new Rectangle(x, y, colW, RowHeight);
                    x += colW;

                    if (cellRect.Right < 0 || cellRect.Left > clipWidth) continue;

                    switch (c)
                    {
                        case 0: // Name + Tree hierarchy + TreeSize inline bar
                            DrawNameCell(g, node, row.Depth, cellRect, pct, isSelected, textColor, mutedText);
                            break;
                        case 1: // Size
                            DrawTextCell(g, SizeFormatter.Format(node.Size, SizeUnit, pct), cellRect, true, textColor, isBold: node.IsDirectory && row.Depth <= 1);
                            break;
                        case 2: // Allocated
                            DrawTextCell(g, SizeFormatter.Format(node.AllocatedSize, SizeUnit == SizeUnit.Percent ? SizeUnit.Auto : SizeUnit), cellRect, true, mutedText, false);
                            break;
                        case 3: // Percent bar
                            DrawPercentCell(g, pct, cellRect, textColor, pctTextWidth);
                            break;
                        case 4: // File count
                            DrawTextCell(g, node.IsDirectory ? node.FileCount.ToString("N0") : "-", cellRect, true, mutedText, false);
                            break;
                        case 5: // Folder count
                            DrawTextCell(g, node.IsDirectory ? node.FolderCount.ToString("N0") : "-", cellRect, true, mutedText, false);
                            break;
                        case 6: // Last modified
                            string dateStr = node.LastModified == DateTime.MinValue ? "-" : node.LastModified.ToString("dd.MM.yyyy HH:mm");
                            DrawTextCell(g, dateStr, cellRect, false, mutedText, false);
                            break;
                    }
                }
            }

            g.ResetClip();
        }
        else
        {
            string emptyMsg = _rootNode == null
                ? L.Get("Taramak için yukarıdan bir sürücü veya klasör seçin.", "Select a drive or folder above to start scanning.")
                : L.Get("Filtreyle eşleşen dosya veya klasör bulunamadı.", "No files or folders match the current filter.");
            TextRenderer.DrawText(
                g, emptyMsg, Font,
                new Rectangle(0, HeaderHeight + 24, clipWidth, 40),
                mutedText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // Draw Header
        DrawHeader(g, hOffset, Width, headerBg, headerBorder, textColor);

        // Draw Sleek Fluent Rounded Scrollbars
        DrawCustomScrollBars(g, theme);
    }

    private void DrawCustomScrollBars(Graphics g, ThemePalette theme)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_vScrollVisible)
        {
            var track = GetVTrackRect();
            using (var tb = new SolidBrush(theme.CardBg))
            {
                g.FillRectangle(tb, track);
            }

            var thumb = GetVThumbRect();
            Color thumbColor = _draggingVThumb
                ? theme.Accent
                : (_hoverVThumb ? theme.TextSecondary : Color.FromArgb(120, theme.TextSecondary));
            using var path = DwmHelper.CreateRoundedRect(thumb, 3);
            using var b = new SolidBrush(thumbColor);
            g.FillPath(b, path);
        }

        if (_hScrollVisible)
        {
            var track = GetHTrackRect();
            using (var tb = new SolidBrush(theme.CardBg))
            {
                g.FillRectangle(tb, track);
            }

            var thumb = GetHThumbRect();
            Color thumbColor = _draggingHThumb
                ? theme.Accent
                : (_hoverHThumb ? theme.TextSecondary : Color.FromArgb(120, theme.TextSecondary));
            using var path = DwmHelper.CreateRoundedRect(thumb, 3);
            using var b = new SolidBrush(thumbColor);
            g.FillPath(b, path);
        }

        g.SmoothingMode = SmoothingMode.Default;
    }

    private void DrawHeader(Graphics g, int hOffset, int clipWidth, Color headerBg, Color headerBorder, Color textColor)
    {
        using var hb = new SolidBrush(headerBg);
        g.FillRectangle(hb, 0, 0, clipWidth, HeaderHeight);

        using var borderPen = new Pen(headerBorder);
        g.DrawLine(borderPen, 0, HeaderHeight - 1, clipWidth, HeaderHeight - 1);

        int x = -hOffset;
        using var boldFont = new Font(Font, FontStyle.Bold);

        for (int i = 0; i < _columns.Length; i++)
        {
            var col = _columns[i];
            var rect = new Rectangle(x, 0, col.Width, HeaderHeight);
            x += col.Width;

            if (rect.Right < 0 || rect.Left > clipWidth) continue;

            string title = col.Title;
            if (col.SortKey == CurrentSortColumn)
            {
                title += SortAscending ? " ▲" : " ▼";
            }

            var textRect = new Rectangle(rect.X + 6, rect.Y, rect.Width - 12, rect.Height);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                        (col.RightAlign ? TextFormatFlags.Right : TextFormatFlags.Left);

            TextRenderer.DrawText(g, title, boldFont, textRect, textColor, flags);
            g.DrawLine(borderPen, rect.Right - 1, 4, rect.Right - 1, HeaderHeight - 5);
        }
    }

    private void DrawNameCell(Graphics g, FileSystemNode node, int depth, Rectangle cellRect, double pct, bool isSelected, Color textColor, Color mutedText)
    {
        // TreeSize-style inline horizontal gradient bar behind the name cell
        if (ShowInlineBars && pct > 0.3)
        {
            int maxBarW = Math.Max(0, cellRect.Width - 6);
            int barW = Math.Max(3, (int)(maxBarW * (pct / 100.0)));
            var barRect = new Rectangle(cellRect.X + 2, cellRect.Y + 2, barW, cellRect.Height - 5);

            Color c1, c2;
            if (IsDarkTheme)
            {
                c1 = isSelected ? Color.FromArgb(95, 210, 145, 55) : Color.FromArgb(65, 224, 155, 58);
                c2 = isSelected ? Color.FromArgb(55, 210, 145, 55) : Color.FromArgb(30, 224, 155, 58);
            }
            else
            {
                c1 = isSelected ? Color.FromArgb(120, 255, 198, 92) : Color.FromArgb(145, 255, 214, 118);
                c2 = isSelected ? Color.FromArgb(70, 255, 226, 150) : Color.FromArgb(80, 255, 236, 178);
            }

            using var lgb = new LinearGradientBrush(barRect, c1, c2, LinearGradientMode.Horizontal);
            g.FillRectangle(lgb, barRect);
        }

        int curX = cellRect.X + 6 + depth * IndentWidth;
        int midY = cellRect.Y + cellRect.Height / 2;

        // Expand/collapse chevron for directories with children
        if (node.IsDirectory && node.HasChildren)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var chevronBrush = new SolidBrush(mutedText);
            PointF[] tri;
            if (node.IsExpanded)
            {
                tri = new[]
                {
                    new PointF(curX + 2, midY - 2),
                    new PointF(curX + 10, midY - 2),
                    new PointF(curX + 6, midY + 3)
                };
            }
            else
            {
                tri = new[]
                {
                    new PointF(curX + 4, midY - 4),
                    new PointF(curX + 9, midY),
                    new PointF(curX + 4, midY + 4)
                };
            }
            g.FillPolygon(chevronBrush, tri);
            g.SmoothingMode = SmoothingMode.Default;
        }

        curX += 15;

        // Icon
        var icon = ShellHelper.GetSmallIcon(node.FullPath, node.IsDirectory, node.Extension);
        if (icon != null && curX + 16 < cellRect.Right)
        {
            g.DrawImage(icon, curX, cellRect.Y + (cellRect.Height - 16) / 2, 16, 16);
        }
        curX += 20;

        // Name text
        int availW = cellRect.Right - curX - 4;
        if (availW > 8)
        {
            string label = node.IsAccessDenied ? $"{node.Name} {L.Get("[Erişim Engellendi]", "[Access Denied]")}" : node.Name;
            Color fg = node.IsAccessDenied ? Color.FromArgb(205, 85, 85) : textColor;
            var textRect = new Rectangle(curX, cellRect.Y, availW, cellRect.Height);
            TextRenderer.DrawText(
                g, label, Font, textRect, fg,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    private void DrawTextCell(Graphics g, string text, Rectangle cellRect, bool rightAlign, Color color, bool isBold)
    {
        var textRect = new Rectangle(cellRect.X + 6, cellRect.Y, cellRect.Width - 12, cellRect.Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    (rightAlign ? TextFormatFlags.Right : TextFormatFlags.Left);

        if (isBold)
        {
            using var boldFont = new Font(Font, FontStyle.Bold);
            TextRenderer.DrawText(g, text, boldFont, textRect, color, flags);
        }
        else
        {
            TextRenderer.DrawText(g, text, Font, textRect, color, flags);
        }
    }

    private void DrawPercentCell(Graphics g, double pct, Rectangle cellRect, Color textColor, int pctTextWidth)
    {
        const int leftPad = 8;
        const int rightPad = 8;
        const int gap = 8;

        int barW = cellRect.Width - (leftPad + gap + pctTextWidth + rightPad);
        int textX;

        if (barW >= 18)
        {
            int barH = 8;
            var trackRect = new Rectangle(cellRect.X + leftPad, cellRect.Y + (cellRect.Height - barH) / 2, barW, barH);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color trackBg = IsDarkTheme ? ThemePalette.Dark.BarTrack : ThemePalette.Light.BarTrack;
            using (var trackPath = DwmHelper.CreateRoundedRect(trackRect, 4))
            using (var tb = new SolidBrush(trackBg))
            {
                g.FillPath(tb, trackPath);
            }

            int fillW = (int)Math.Round(trackRect.Width * (pct / 100.0));
            if (fillW >= 3)
            {
                Color barColor = pct >= 50
                    ? Color.FromArgb(239, 68, 68)
                    : pct >= 20
                        ? Color.FromArgb(245, 158, 11)
                        : Color.FromArgb(59, 130, 246);

                var fillRect = new Rectangle(trackRect.X, trackRect.Y, fillW, trackRect.Height);
                using var fillPath = DwmHelper.CreateRoundedRect(fillRect, 4);
                using var fb = new SolidBrush(barColor);
                g.FillPath(fb, fillPath);
            }
            g.SmoothingMode = SmoothingMode.Default;

            textX = trackRect.Right + gap;
        }
        else
        {
            textX = cellRect.X + 4;
        }

        int textW = Math.Max(0, cellRect.Right - rightPad - textX);
        if (textW > 6)
        {
            var textRect = new Rectangle(textX, cellRect.Y, textW, cellRect.Height);
            TextRenderer.DrawText(
                g, $"{pct:F1}%", Font, textRect, textColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        // Check custom vertical scrollbar hit
        if (e.Button == MouseButtons.Left && _vScrollVisible && GetVTrackRect().Contains(e.Location))
        {
            var thumb = GetVThumbRect();
            if (thumb.Contains(e.Location))
            {
                _draggingVThumb = true;
                _dragStartMouse = e.Y;
                _dragStartScroll = _vScrollValue;
            }
            else
            {
                var track = GetVTrackRect();
                double ratio = Math.Clamp((double)(e.Y - track.Y) / Math.Max(1, track.Height), 0, 1);
                _vScrollValue = (int)(ratio * MaxVScroll);
            }
            Invalidate();
            return;
        }

        // Check custom horizontal scrollbar hit
        if (e.Button == MouseButtons.Left && _hScrollVisible && GetHTrackRect().Contains(e.Location))
        {
            var thumb = GetHThumbRect();
            if (thumb.Contains(e.Location))
            {
                _draggingHThumb = true;
                _dragStartMouse = e.X;
                _dragStartScroll = _hScrollValue;
            }
            else
            {
                var track = GetHTrackRect();
                double ratio = Math.Clamp((double)(e.X - track.X) / Math.Max(1, track.Width), 0, 1);
                _hScrollValue = (int)(ratio * MaxHScroll);
            }
            Invalidate();
            return;
        }

        int hOffset = _hScrollVisible ? _hScrollValue : 0;

        // Header click or resize
        if (e.Y < HeaderHeight)
        {
            int x = -hOffset;
            for (int i = 0; i < _columns.Length; i++)
            {
                x += _columns[i].Width;
                if (Math.Abs(e.X - x) <= 5)
                {
                    _resizingColIndex = i;
                    _resizeStartX = e.X;
                    _resizeStartWidth = _columns[i].Width;
                    return;
                }
            }

            if (e.Button == MouseButtons.Left)
            {
                x = -hOffset;
                for (int i = 0; i < _columns.Length; i++)
                {
                    if (e.X >= x && e.X < x + _columns[i].Width)
                    {
                        SortBy(_columns[i].SortKey);
                        return;
                    }
                    x += _columns[i].Width;
                }
            }
            return;
        }

        int rowIndex = GetRowIndexAt(e.Y);
        if (rowIndex < 0 || rowIndex >= _visibleRows.Count) return;

        var row = _visibleRows[rowIndex];
        var node = row.Node;

        // Check chevron hit
        if (e.Button == MouseButtons.Left && node.IsDirectory && node.HasChildren)
        {
            int chevronX = -hOffset + 6 + row.Depth * IndentWidth;
            if (e.X >= chevronX - 2 && e.X <= chevronX + 16)
            {
                node.IsExpanded = !node.IsExpanded;
                RebuildVisibleRows();
                return;
            }
        }

        if (!ReferenceEquals(_selectedNode, node))
        {
            _selectedNode = node;
            Invalidate();
            SelectedNodeChanged?.Invoke(this, _selectedNode);
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left || e.Y < HeaderHeight) return;

        int rowIndex = GetRowIndexAt(e.Y);
        if (rowIndex < 0 || rowIndex >= _visibleRows.Count) return;

        var node = _visibleRows[rowIndex].Node;
        if (node.IsDirectory && node.HasChildren)
        {
            node.IsExpanded = !node.IsExpanded;
            RebuildVisibleRows();
        }
        else
        {
            NodeDoubleClicked?.Invoke(this, node);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_draggingVThumb)
        {
            var track = GetVTrackRect();
            var thumb = GetVThumbRect();
            int avail = Math.Max(1, track.Height - thumb.Height);
            int delta = e.Y - _dragStartMouse;
            _vScrollValue = Math.Clamp(_dragStartScroll + (int)((double)delta / avail * MaxVScroll), 0, MaxVScroll);
            Invalidate();
            return;
        }

        if (_draggingHThumb)
        {
            var track = GetHTrackRect();
            var thumb = GetHThumbRect();
            int avail = Math.Max(1, track.Width - thumb.Width);
            int delta = e.X - _dragStartMouse;
            _hScrollValue = Math.Clamp(_dragStartScroll + (int)((double)delta / avail * MaxHScroll), 0, MaxHScroll);
            Invalidate();
            return;
        }

        bool newHoverV = _vScrollVisible && GetVTrackRect().Contains(e.Location);
        bool newHoverH = _hScrollVisible && GetHTrackRect().Contains(e.Location);
        if (newHoverV != _hoverVThumb || newHoverH != _hoverHThumb)
        {
            _hoverVThumb = newHoverV;
            _hoverHThumb = newHoverH;
            Invalidate();
        }
        if (newHoverV || newHoverH)
        {
            Cursor = Cursors.Default;
            return;
        }

        if (_resizingColIndex >= 0)
        {
            int newW = Math.Max(45, _resizeStartWidth + (e.X - _resizeStartX));
            _columns[_resizingColIndex].Width = newW;
            UpdateScrollBars();
            Invalidate();
            return;
        }

        if (e.Y < HeaderHeight)
        {
            int hOffset = _hScrollVisible ? _hScrollValue : 0;
            int x = -hOffset;
            bool onDivider = false;
            for (int i = 0; i < _columns.Length; i++)
            {
                x += _columns[i].Width;
                if (Math.Abs(e.X - x) <= 5)
                {
                    onDivider = true;
                    break;
                }
            }
            Cursor = onDivider ? Cursors.VSplit : Cursors.Default;
            if (_hoveredRowIndex != -1)
            {
                _hoveredRowIndex = -1;
                Invalidate();
            }
            return;
        }

        Cursor = Cursors.Default;
        int rowIndex = GetRowIndexAt(e.Y);
        if (rowIndex != _hoveredRowIndex)
        {
            _hoveredRowIndex = rowIndex;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _resizingColIndex = -1;
        if (_draggingVThumb || _draggingHThumb)
        {
            _draggingVThumb = false;
            _draggingHThumb = false;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        bool dirty = false;
        if (_hoveredRowIndex != -1) { _hoveredRowIndex = -1; dirty = true; }
        if (_hoverVThumb) { _hoverVThumb = false; dirty = true; }
        if (_hoverHThumb) { _hoverHThumb = false; dirty = true; }
        if (dirty) Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!_vScrollVisible) return;

        int delta = -e.Delta / 120 * RowHeight * 3;
        _vScrollValue = Math.Clamp(_vScrollValue + delta, 0, MaxVScroll);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        return keyData is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown or Keys.Enter
            || base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_visibleRows.Count == 0) return;

        int idx = _selectedNode == null ? -1 : _visibleRows.FindIndex(r => ReferenceEquals(r.Node, _selectedNode));

        if (e.Control && e.KeyCode == Keys.C && _selectedNode != null)
        {
            Clipboard.SetText(_selectedNode.FullPath);
            e.Handled = true;
            return;
        }

        switch (e.KeyCode)
        {
            case Keys.Down:
                SelectIndex(Math.Min(_visibleRows.Count - 1, idx + 1));
                e.Handled = true;
                break;
            case Keys.Up:
                SelectIndex(Math.Max(0, idx - 1));
                e.Handled = true;
                break;
            case Keys.PageDown:
                SelectIndex(Math.Min(_visibleRows.Count - 1, idx + Math.Max(1, (ContentHeight - HeaderHeight) / RowHeight - 1)));
                e.Handled = true;
                break;
            case Keys.PageUp:
                SelectIndex(Math.Max(0, idx - Math.Max(1, (ContentHeight - HeaderHeight) / RowHeight - 1)));
                e.Handled = true;
                break;
            case Keys.Home:
                SelectIndex(0);
                e.Handled = true;
                break;
            case Keys.End:
                SelectIndex(_visibleRows.Count - 1);
                e.Handled = true;
                break;
            case Keys.Right:
                if (_selectedNode != null && _selectedNode.IsDirectory && _selectedNode.HasChildren)
                {
                    if (!_selectedNode.IsExpanded)
                    {
                        _selectedNode.IsExpanded = true;
                        RebuildVisibleRows();
                    }
                    else if (idx + 1 < _visibleRows.Count)
                    {
                        SelectIndex(idx + 1);
                    }
                }
                e.Handled = true;
                break;
            case Keys.Left:
                if (_selectedNode != null)
                {
                    if (_selectedNode.IsDirectory && _selectedNode.IsExpanded)
                    {
                        _selectedNode.IsExpanded = false;
                        RebuildVisibleRows();
                    }
                    else if (_selectedNode.Parent != null)
                    {
                        SelectAndRevealNode(_selectedNode.Parent);
                    }
                }
                e.Handled = true;
                break;
            case Keys.Enter:
                if (_selectedNode != null)
                {
                    if (_selectedNode.IsDirectory && _selectedNode.HasChildren)
                    {
                        _selectedNode.IsExpanded = !_selectedNode.IsExpanded;
                        RebuildVisibleRows();
                    }
                    else
                    {
                        NodeDoubleClicked?.Invoke(this, _selectedNode);
                    }
                }
                e.Handled = true;
                break;
            case Keys.Delete:
                if (_selectedNode != null)
                {
                    DeleteRequested?.Invoke(this, _selectedNode);
                }
                e.Handled = true;
                break;
        }
    }

    private void SelectIndex(int index)
    {
        if (index < 0 || index >= _visibleRows.Count) return;
        _selectedNode = _visibleRows[index].Node;
        EnsureRowVisible(index);
        Invalidate();
        SelectedNodeChanged?.Invoke(this, _selectedNode);
    }

    private void EnsureRowVisible(int rowIndex)
    {
        if (!_vScrollVisible) return;

        int rowTop = rowIndex * RowHeight;
        int rowBottom = rowTop + RowHeight;
        int viewHeight = Math.Max(RowHeight, ContentHeight - HeaderHeight);

        if (rowTop < _vScrollValue)
        {
            _vScrollValue = Math.Clamp(rowTop, 0, MaxVScroll);
        }
        else if (rowBottom > _vScrollValue + viewHeight)
        {
            _vScrollValue = Math.Clamp(rowBottom - viewHeight, 0, MaxVScroll);
        }
    }

    private int GetRowIndexAt(int y)
    {
        if (y < HeaderHeight) return -1;
        int vOffset = _vScrollVisible ? _vScrollValue : 0;
        int idx = (y - HeaderHeight + vOffset) / RowHeight;
        return idx >= 0 && idx < _visibleRows.Count ? idx : -1;
    }
}
