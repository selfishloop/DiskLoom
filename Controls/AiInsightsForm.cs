using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using DiskLoom.Models;
using DiskLoom.Services;
using DiskLoom.Theme;

namespace DiskLoom.Controls;

public sealed class AiInsightsForm : Form
{
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string pszSubAppName, string? pszSubIdList);

    private readonly ThemePalette _theme;
    private readonly Func<Task<SmartInsightsReport?>> _refreshReportAsync;
    private readonly Action<FileSystemNode> _onRevealNode;
    private readonly Func<FileSystemNode, Task<bool>> _onDeleteNodeAsync;
    private readonly Func<IReadOnlyList<FileSystemNode>, Task<int>> _onDeleteBatchAsync;

    private readonly Panel _titleBar = new();
    private readonly Label _lblTitle = new();
    private readonly WindowCaptionButton _btnClose = new() { Kind = CaptionButtonKind.Close };

    private readonly Panel _heroPanel = new();
    private readonly SegmentedControl _filterSeg = new();
    private readonly ModernButton _btnSelectSafe = new();
    private readonly ModernButton _btnBatchClean = new();
    private readonly Panel _cardsHost = new();
    private readonly Panel _footerBar = new();

    private readonly HashSet<InsightItem> _selectedItems = new();
    private readonly Dictionary<InsightItem, CheckBox> _itemCheckboxes = new();

    private SmartInsightsReport? _report;
    private bool _isLoading;
    private int _filterIndex; // 0=All, 1=Safe, 2=Cache, 3=Duplicate, 4=Review

    public AiInsightsForm(
        Task<SmartInsightsReport?> initialReportTask,
        ThemePalette theme,
        Func<Task<SmartInsightsReport?>> refreshReportAsync,
        Action<FileSystemNode> onRevealNode,
        Func<FileSystemNode, Task<bool>> onDeleteNodeAsync,
        Func<IReadOnlyList<FileSystemNode>, Task<int>> onDeleteBatchAsync)
    {
        _theme = theme;
        _refreshReportAsync = refreshReportAsync;
        _onRevealNode = onRevealNode;
        _onDeleteNodeAsync = onDeleteNodeAsync;
        _onDeleteBatchAsync = onDeleteBatchAsync;

        if (initialReportTask.IsCompletedSuccessfully && initialReportTask.Result != null)
        {
            _report = initialReportTask.Result;
            _isLoading = false;
        }
        else
        {
            _isLoading = true;
        }

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(900, 670);
        MinimumSize = new Size(740, 520);
        BackColor = _theme.WindowBg;
        ForeColor = _theme.TextPrimary;
        Font = new Font("Segoe UI", 9F);
        DoubleBuffered = true;
        ShowInTaskbar = false;
        Padding = new Padding(1);

        BuildLayout();
        RenderCards();
        UpdateBatchButton();

        if (_isLoading)
        {
            Shown += async (_, _) => await LoadReportAsync(initialReportTask);
        }
    }

    private async Task LoadReportAsync(Task<SmartInsightsReport?> task)
    {
        _isLoading = true;
        _btnSelectSafe.Enabled = false;
        _heroPanel.Invalidate();
        RenderCards();

        SmartInsightsReport? result = null;
        try
        {
            result = await task;
        }
        catch
        {
            // Ignore cancellation/errors if closed
        }

        if (IsDisposed || !IsHandleCreated) return;

        _report = result;
        _isLoading = false;
        _btnSelectSafe.Enabled = _report != null && _report.Items.Count > 0;
        _heroPanel.Invalidate();
        RenderCards();
        UpdateBatchButton();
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

    private void BuildLayout()
    {
        // Custom frameless title bar
        _titleBar.Dock = DockStyle.Top;
        _titleBar.Height = 46;
        _titleBar.BackColor = _theme.SurfaceBg;
        _titleBar.MouseDown += StartDrag;
        _titleBar.Paint += (_, e) =>
        {
            using var pen = new Pen(_theme.SubtleDivider);
            e.Graphics.DrawLine(pen, 0, _titleBar.Height - 1, _titleBar.Width, _titleBar.Height - 1);

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            float cx = 22f, cy = 23f;
            PointF[] star =
            {
                new(cx, cy - 7f), new(cx + 2.1f, cy - 2.1f),
                new(cx + 7f, cy), new(cx + 2.1f, cy + 2.1f),
                new(cx, cy + 7f), new(cx - 2.1f, cy + 2.1f),
                new(cx - 7f, cy), new(cx - 2.1f, cy - 2.1f)
            };
            using var sb = new SolidBrush(Color.FromArgb(56, 189, 248));
            e.Graphics.FillPolygon(sb, star);
        };

        _lblTitle.Text = L.Get("DiskLoom AI Analiz", "DiskLoom AI Insights");
        _lblTitle.Font = new Font("Segoe UI Semibold", 10.5F);
        _lblTitle.ForeColor = _theme.TextPrimary;
        _lblTitle.AutoSize = true;
        _lblTitle.Location = new Point(38, 13);
        _lblTitle.BackColor = Color.Transparent;
        _lblTitle.MouseDown += StartDrag;

        _btnClose.Dock = DockStyle.Right;
        _btnClose.Width = 46;
        _btnClose.ApplyTheme(_theme);
        _btnClose.Click += (_, _) => Close();

        _titleBar.Controls.Add(_lblTitle);
        _titleBar.Controls.Add(_btnClose);

        // Hero summary banner + filter pills + batch cleanup buttons
        _heroPanel.Dock = DockStyle.Top;
        _heroPanel.Height = 138;
        _heroPanel.BackColor = _theme.WindowBg;
        _heroPanel.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var cardRect = new Rectangle(16, 12, _heroPanel.Width - 32, 78);
            using var path = DwmHelper.CreateRoundedRect(cardRect, 10);

            Color c1 = _theme.IsDark ? Color.FromArgb(30, 41, 68) : Color.FromArgb(234, 242, 255);
            Color c2 = _theme.IsDark ? Color.FromArgb(26, 31, 48) : Color.FromArgb(245, 248, 255);
            using (var bg = new LinearGradientBrush(cardRect, c1, c2, 135f))
            {
                g.FillPath(bg, path);
            }

            using (var border = new Pen(Color.FromArgb(_theme.IsDark ? 115 : 140, 56, 189, 248), 1f))
            {
                g.DrawPath(border, path);
            }

            string headline;
            string subtext;
            if (_isLoading)
            {
                headline = L.Get("Akıllı analiz hazırlanıyor...", "Preparing smart analysis...");
                subtext = L.Get(
                    "Önbellekler, büyük dosyalar ve olası kopyalar arka planda taranıyor. Lütfen bekleyin...",
                    "Scanning caches, large files, and duplicate candidates in the background. Please wait...");
            }
            else if (_report == null)
            {
                headline = L.Get("Disk oldukça temiz görünüyor!", "Your disk looks clean!");
                subtext = L.Get(
                    "Önemli bir gereksiz dosya veya şişmiş önbellek tespit edilmedi.",
                    "No significant junk files or bloated caches were detected.");
            }
            else
            {
                string bigNum = SizeFormatter.FormatAuto(_report.TotalReclaimableBytes);
                headline = _report.Items.Count > 0
                    ? L.Get(
                        $"{bigNum} kazanılabilir alan bulundu ({_report.Items.Count} öneri)",
                        $"{bigNum} reclaimable space found ({_report.Items.Count} suggestions)")
                    : L.Get("Disk oldukça temiz görünüyor!", "Your disk looks clean!");
                subtext = _report.SummaryText;
            }

            using var headFont = new Font("Segoe UI Semibold", 12F);
            using var subFont = new Font("Segoe UI", 8.8F);

            var headRect = new Rectangle(cardRect.X + 16, cardRect.Y + 9, cardRect.Width - 32, 24);
            TextRenderer.DrawText(g, headline, headFont, headRect,
                _theme.IsDark ? Color.FromArgb(125, 211, 252) : Color.FromArgb(29, 78, 216),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            var subRect = new Rectangle(cardRect.X + 16, cardRect.Y + 35, cardRect.Width - 32, 36);
            TextRenderer.DrawText(g, subtext, subFont, subRect, _theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };

        _filterSeg.SetItems(
            L.Get("Tümü", "All"),
            L.Get("Güvenli", "Safe"),
            L.Get("Önbellek", "Cache"),
            L.Get("Kopyalar", "Duplicates"),
            L.Get("İncele", "Review"));
        _filterSeg.ApplyTheme(_theme);
        _filterSeg.Location = new Point(16, 100);
        _filterSeg.SelectedIndexChanged += (_, _) =>
        {
            _filterIndex = _filterSeg.SelectedIndex;
            RenderCards();
        };

        _btnSelectSafe.Text = L.Get("Güvenlileri Seç", "Select Safe");
        _btnSelectSafe.Variant = ModernButtonVariant.Secondary;
        _btnSelectSafe.Size = new Size(116, 30);
        _btnSelectSafe.ApplyTheme(_theme);
        _btnSelectSafe.Click += (_, _) => SelectAllSafeItems();

        _btnBatchClean.Text = L.Get("Seçilenleri Temizle", "Clean Selected");
        _btnBatchClean.Variant = ModernButtonVariant.Danger;
        _btnBatchClean.Size = new Size(168, 30);
        _btnBatchClean.Enabled = false;
        _btnBatchClean.ApplyTheme(_theme);
        _btnBatchClean.Click += (_, _) => ExecuteBatchClean();

        void LayoutHeroControls()
        {
            _btnBatchClean.Size = new Size(_btnBatchClean.CalculatePreferredWidth(150), 30);
            _btnBatchClean.Location = new Point(_heroPanel.Width - _btnBatchClean.Width - 16, 99);
            _btnSelectSafe.Size = new Size(_btnSelectSafe.CalculatePreferredWidth(112), 30);
            _btnSelectSafe.Location = new Point(_btnBatchClean.Left - _btnSelectSafe.Width - 8, 99);
        }

        _heroPanel.Controls.AddRange(new Control[] { _filterSeg, _btnSelectSafe, _btnBatchClean });
        _heroPanel.Resize += (_, _) => LayoutHeroControls();
        LayoutHeroControls();

        // Scrollable card container with dark Windows 11 scrollbar
        _cardsHost.Dock = DockStyle.Fill;
        _cardsHost.AutoScroll = true;
        _cardsHost.BackColor = _theme.WindowBg;
        _cardsHost.Padding = new Padding(16, 4, 16, 16);
        _cardsHost.HandleCreated += (_, _) =>
        {
            SetWindowTheme(_cardsHost.Handle, _theme.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        };
        _cardsHost.Resize += (_, _) => LayoutCards();

        // Subtle privacy footer note
        _footerBar.Dock = DockStyle.Bottom;
        _footerBar.Height = 32;
        _footerBar.BackColor = _theme.SurfaceBg;
        _footerBar.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using var divPen = new Pen(_theme.SubtleDivider);
            g.DrawLine(divPen, 0, 0, _footerBar.Width, 0);

            // Subtle green privacy shield dot
            using var dotBrush = new SolidBrush(Color.FromArgb(34, 197, 94));
            g.FillEllipse(dotBrush, 16, 12, 7, 7);

            string note = L.Get(
                "Tüm analizler cihazınızda yerel olarak çalışır; hiçbir dosya adı veya veri dışarıya gönderilmez.",
                "All analysis runs locally on your device; no file names or data are ever sent externally.");
            using var noteFont = new Font("Segoe UI", 8.2F);
            var textRect = new Rectangle(30, 0, _footerBar.Width - 44, _footerBar.Height);
            TextRenderer.DrawText(g, note, noteFont, textRect, _theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };

        Controls.Add(_cardsHost);
        Controls.Add(_heroPanel);
        Controls.Add(_titleBar);
        Controls.Add(_footerBar);
    }

    private void SelectAllSafeItems()
    {
        if (_report == null || _isLoading) return;
        bool allSafeSelected = _report.Items
            .Where(i => i.Risk == InsightRisk.Safe && i.CanDirectDelete)
            .All(i => _selectedItems.Contains(i));

        foreach (var item in _report.Items.Where(i => i.Risk == InsightRisk.Safe && i.CanDirectDelete))
        {
            if (allSafeSelected) _selectedItems.Remove(item);
            else _selectedItems.Add(item);

            if (_itemCheckboxes.TryGetValue(item, out var cb))
            {
                cb.Checked = !allSafeSelected;
            }
        }
        UpdateBatchButton();
    }

    private void UpdateBatchButton()
    {
        int count = _selectedItems.Count;
        long totalBytes = _selectedItems.Sum(i => i.SizeBytes);

        _btnBatchClean.Enabled = count > 0;
        _btnBatchClean.Text = count > 0
            ? L.Get(
                $"Seçilenleri Temizle ({SizeFormatter.FormatAuto(totalBytes)})",
                $"Clean Selected ({SizeFormatter.FormatAuto(totalBytes)})")
            : L.Get("Seçilenleri Temizle", "Clean Selected");

        _btnBatchClean.Size = new Size(_btnBatchClean.CalculatePreferredWidth(150), 30);
        _btnBatchClean.Location = new Point(_heroPanel.Width - _btnBatchClean.Width - 16, 99);
        _btnSelectSafe.Location = new Point(_btnBatchClean.Left - _btnSelectSafe.Width - 8, 99);
    }

    private void RemoveItemsFromCurrentReport(IEnumerable<InsightItem> removed)
    {
        if (_report == null) return;
        var removedSet = new HashSet<InsightItem>(removed);
        var remaining = _report.Items.Where(i => !removedSet.Contains(i)).ToList();
        _report = SmartInsightsAnalyzer.BuildReport(_report.RootPath, _report.TotalRootBytes, remaining);
        _btnSelectSafe.Enabled = _report.Items.Count > 0;
        _heroPanel.Invalidate();
        RenderCards();
        UpdateBatchButton();
    }

    private async void ExecuteBatchClean()
    {
        var selectedCopy = _selectedItems.ToList();
        var targets = selectedCopy.Select(i => i.PrimaryTarget).ToList();
        if (targets.Count == 0) return;

        _btnBatchClean.Enabled = false;
        _btnSelectSafe.Enabled = false;
        UseWaitCursor = true;
        try
        {
            int deleted = await _onDeleteBatchAsync(targets);
            if (IsDisposed) return;
            if (deleted > 0)
            {
                _selectedItems.Clear();
                RemoveItemsFromCurrentReport(selectedCopy);
            }
            else
            {
                _btnSelectSafe.Enabled = _report != null && _report.Items.Count > 0;
                UpdateBatchButton();
            }
        }
        finally
        {
            if (!IsDisposed) UseWaitCursor = false;
        }
    }

    private void RenderCards()
    {
        _cardsHost.SuspendLayout();
        _cardsHost.AutoScrollPosition = Point.Empty;
        while (_cardsHost.Controls.Count > 0)
        {
            var old = _cardsHost.Controls[0];
            _cardsHost.Controls.RemoveAt(0);
            old.Dispose();
        }
        _itemCheckboxes.Clear();

        if (_isLoading)
        {
            int skelW = Math.Max(460, _cardsHost.ClientSize.Width - 28);
            var skeleton = new InsightsSkeletonView(_theme)
            {
                Location = new Point(16, 4),
                Size = new Size(skelW, 470)
            };
            _cardsHost.Controls.Add(skeleton);
            _cardsHost.ResumeLayout(true);
            _cardsHost.Invalidate(true);
            return;
        }

        if (_report == null)
        {
            _cardsHost.ResumeLayout(true);
            _cardsHost.Invalidate(true);
            return;
        }

        IEnumerable<InsightItem> filtered = _filterIndex switch
        {
            1 => _report.Items.Where(i => i.Risk == InsightRisk.Safe),
            2 => _report.Items.Where(i => i.Risk == InsightRisk.Cache),
            3 => _report.Items.Where(i => i.Risk == InsightRisk.Duplicate),
            4 => _report.Items.Where(i => i.Risk == InsightRisk.Review),
            _ => _report.Items
        };

        var list = filtered.ToList();
        if (list.Count == 0)
        {
            var empty = new Label
            {
                Text = L.Get("Bu kategoride gösterilecek bir öneri bulunamadı.", "No suggestions found in this category."),
                ForeColor = _theme.TextSecondary,
                Font = new Font("Segoe UI", 9.5F),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Height = 120,
                Width = Math.Max(300, _cardsHost.ClientSize.Width - 40),
                Location = new Point(16, 20)
            };
            _cardsHost.Controls.Add(empty);
            _cardsHost.ResumeLayout();
            return;
        }

        int y = 4;
        int cardW = Math.Max(460, _cardsHost.ClientSize.Width - 28);

        foreach (var item in list)
        {
            var card = CreateInsightCard(item, cardW);
            card.Location = new Point(16, y);
            _cardsHost.Controls.Add(card);
            y += card.Height + 10;
        }

        _cardsHost.ResumeLayout(true);
        LayoutCards();
        _cardsHost.Invalidate(true);
    }

    private void LayoutCards()
    {
        int cardW = Math.Max(460, _cardsHost.ClientSize.Width - 28);
        foreach (Control c in _cardsHost.Controls)
        {
            c.Width = cardW;
            c.Invalidate();
        }
    }

    private Panel CreateInsightCard(InsightItem item, int width)
    {
        bool hasTip = !string.IsNullOrEmpty(item.SystemTip);
        int cardH = hasTip ? 132 : 112;

        Color accent = item.Risk switch
        {
            InsightRisk.Safe => Color.FromArgb(34, 197, 94),
            InsightRisk.Cache => Color.FromArgb(245, 158, 11),
            InsightRisk.Duplicate => Color.FromArgb(167, 139, 250),
            _ => Color.FromArgb(56, 189, 248)
        };

        string badgeLabel = item.Risk switch
        {
            InsightRisk.Safe => L.Get("GÜVENLİ", "SAFE"),
            InsightRisk.Cache => L.Get("ÖNBELLEK", "CACHE"),
            InsightRisk.Duplicate => L.Get("KOPYA", "DUPLICATE"),
            _ => L.Get("İNCELE", "REVIEW")
        };

        int contentLeft = item.CanDirectDelete ? 38 : 14;

        var card = new Panel
        {
            Size = new Size(width, cardH),
            BackColor = _theme.WindowBg
        };

        if (item.CanDirectDelete)
        {
            var cb = new CheckBox
            {
                AutoSize = true,
                Location = new Point(14, 14),
                BackColor = _theme.CardBg,
                Checked = _selectedItems.Contains(item),
                Cursor = Cursors.Hand
            };
            cb.CheckedChanged += (_, _) =>
            {
                if (cb.Checked) _selectedItems.Add(item);
                else _selectedItems.Remove(item);
                UpdateBatchButton();
            };
            _itemCheckboxes[item] = cb;
            card.Controls.Add(cb);
        }

        var btnShow = new ModernButton
        {
            Text = L.Get("Ağaçta Göster", "Show in Tree"),
            Variant = ModernButtonVariant.Secondary,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        btnShow.ApplyTheme(_theme);
        btnShow.Size = new Size(btnShow.CalculatePreferredWidth(116), 30);
        btnShow.Click += (_, _) => _onRevealNode(item.PrimaryTarget);

        ModernButton? btnClean = null;
        if (item.CanDirectDelete)
        {
            btnClean = new ModernButton
            {
                Text = L.Get("Temizle", "Clean"),
                Variant = ModernButtonVariant.Danger,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnClean.ApplyTheme(_theme);
            btnClean.Size = new Size(btnClean.CalculatePreferredWidth(84), 30);
        }

        int buttonsReservedW = item.CanDirectDelete
            ? btnShow.Width + btnClean!.Width + 30
            : btnShow.Width + 22;

        card.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var r = new Rectangle(0, 0, card.Width - 1, card.Height - 1);
            using var path = DwmHelper.CreateRoundedRect(r, 9);
            using (var bg = new SolidBrush(_theme.CardBg))
            {
                g.FillPath(bg, path);
            }
            using (var border = new Pen(_theme.Border, 1f))
            {
                g.DrawPath(border, path);
            }

            var accentRect = new Rectangle(1, 10, 3, card.Height - 20);
            using (var ab = new SolidBrush(accent))
            {
                g.FillRectangle(ab, accentRect);
            }

            using var badgeFont = new Font("Segoe UI Semibold", 7.2F);
            var bSz = TextRenderer.MeasureText(badgeLabel, badgeFont);
            var badgeRect = new Rectangle(contentLeft, 12, bSz.Width + 10, 19);
            using (var bp = DwmHelper.CreateRoundedRect(badgeRect, 9))
            using (var bb = new SolidBrush(Color.FromArgb(_theme.IsDark ? 45 : 32, accent)))
            {
                g.FillPath(bb, bp);
            }
            TextRenderer.DrawText(g, badgeLabel, badgeFont, badgeRect, accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            string sizeStr = SizeFormatter.FormatAuto(item.SizeBytes);
            using var sizeFont = new Font("Segoe UI Semibold", 10.5F);
            var sizeSz = TextRenderer.MeasureText(sizeStr, sizeFont);
            var sizeRect = new Rectangle(card.Width - sizeSz.Width - 16, 10, sizeSz.Width + 4, 22);
            TextRenderer.DrawText(g, sizeStr, sizeFont, sizeRect, _theme.TextPrimary,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            using var titleFont = new Font("Segoe UI Semibold", 9.5F);
            int titleX = badgeRect.Right + 8;
            var titleRect = new Rectangle(titleX, 11, Math.Max(40, sizeRect.Left - titleX - 10), 21);
            TextRenderer.DrawText(g, item.Title, titleFont, titleRect, _theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            using var descFont = new Font("Segoe UI", 8.6F);
            var descRect = new Rectangle(contentLeft, 36, Math.Max(120, card.Width - buttonsReservedW - contentLeft - 14), 36);
            TextRenderer.DrawText(g, item.Description, descFont, descRect, _theme.TextSecondary,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            using var pathFont = new Font("Segoe UI", 8F);
            var pathRect = new Rectangle(contentLeft, 76, Math.Max(120, card.Width - buttonsReservedW - contentLeft - 14), 18);
            TextRenderer.DrawText(g, item.PrimaryTarget.FullPath, pathFont, pathRect,
                Color.FromArgb(145, _theme.TextSecondary),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.PathEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

            if (hasTip)
            {
                var tipRect = new Rectangle(contentLeft, 98, card.Width - contentLeft - 16, 26);
                TextRenderer.DrawText(g, item.SystemTip!, pathFont, tipRect, accent,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        };

        if (btnClean != null)
        {
            btnClean.Location = new Point(card.Width - btnClean.Width - 14, 44);
            btnShow.Location = new Point(btnClean.Left - btnShow.Width - 8, 44);

            btnClean.Click += async (_, _) =>
            {
                btnClean.Enabled = false;
                UseWaitCursor = true;
                try
                {
                    if (await _onDeleteNodeAsync(item.PrimaryTarget))
                    {
                        if (IsDisposed) return;
                        _selectedItems.Remove(item);
                        RemoveItemsFromCurrentReport(new[] { item });
                    }
                    else if (!btnClean.IsDisposed)
                    {
                        btnClean.Enabled = true;
                    }
                }
                finally
                {
                    if (!IsDisposed) UseWaitCursor = false;
                }
            };

            card.Controls.Add(btnClean);
        }
        else
        {
            btnShow.Location = new Point(card.Width - btnShow.Width - 14, 44);
        }

        card.Controls.Add(btnShow);
        return card;
    }

    private sealed class InsightsSkeletonView : Control
    {
        private readonly ThemePalette _theme;
        private readonly System.Windows.Forms.Timer _timer;
        private float _phase = -0.35f;

        private static readonly float[] TitleWidths = { 0.34f, 0.42f, 0.29f, 0.38f };
        private static readonly float[] Desc1Widths = { 0.62f, 0.56f, 0.66f, 0.52f };
        private static readonly float[] Desc2Widths = { 0.44f, 0.48f, 0.38f, 0.45f };

        public InsightsSkeletonView(ThemePalette theme)
        {
            _theme = theme;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint |
                ControlStyles.ResizeRedraw,
                true);
            BackColor = theme.WindowBg;

            _timer = new System.Windows.Forms.Timer { Interval = 33 };
            _timer.Tick += (_, _) =>
            {
                _phase += 0.038f;
                if (_phase > 1.35f) _phase = -0.35f;
                Invalidate();
            };
            _timer.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(_theme.WindowBg);

            Color boneBase = _theme.IsDark ? Color.FromArgb(44, 50, 62) : Color.FromArgb(226, 232, 240);
            Color boneHighlight = _theme.IsDark ? Color.FromArgb(68, 79, 98) : Color.FromArgb(245, 248, 252);

            int cardH = 104;
            int gap = 10;
            int w = Math.Max(320, Width - 1);

            float shimmerCenter = _phase * w;
            float shimmerHalf = Math.Max(90f, w * 0.22f);

            using var shimmerBrush = new LinearGradientBrush(
                new PointF(shimmerCenter - shimmerHalf, 0),
                new PointF(shimmerCenter + shimmerHalf, 28),
                boneBase,
                boneBase);
            shimmerBrush.InterpolationColors = new ColorBlend
            {
                Colors = new[] { boneBase, boneHighlight, boneBase },
                Positions = new[] { 0f, 0.5f, 1f }
            };

            using var cardBg = new SolidBrush(_theme.CardBg);
            using var cardBorder = new Pen(_theme.Border, 1f);
            using var accentBrush = new SolidBrush(_theme.IsDark ? Color.FromArgb(56, 68, 88) : Color.FromArgb(203, 213, 225));

            void FillBone(int x, int y, int bw, int bh, int radius)
            {
                if (bw <= 4 || bh <= 2) return;
                using var bp = DwmHelper.CreateRoundedRect(new Rectangle(x, y, bw, bh), radius);
                g.FillPath(shimmerBrush, bp);
            }

            for (int i = 0; i < 4; i++)
            {
                int cy = i * (cardH + gap);
                if (cy > Height) break;

                var rect = new Rectangle(0, cy, w, cardH);
                using var path = DwmHelper.CreateRoundedRect(rect, 9);
                g.FillPath(cardBg, path);
                g.DrawPath(cardBorder, path);

                // Left accent bar placeholder
                g.FillRectangle(accentBrush, 1, cy + 10, 3, cardH - 20);

                // Checkbox placeholder
                FillBone(14, cy + 14, 14, 14, 3);

                // Badge pill + Title + Size
                FillBone(38, cy + 12, 62, 19, 9);
                FillBone(108, cy + 13, (int)(w * TitleWidths[i]), 16, 6);
                FillBone(w - 90, cy + 12, 74, 18, 6);

                // Description lines
                int textAreaW = Math.Max(140, w - 240);
                FillBone(38, cy + 40, (int)(textAreaW * Desc1Widths[i]), 11, 5);
                FillBone(38, cy + 57, (int)(textAreaW * Desc2Widths[i]), 11, 5);

                // Path line
                FillBone(38, cy + 78, (int)(textAreaW * 0.52f), 9, 4);

                // Right-aligned button placeholders
                FillBone(w - 90, cy + 42, 74, 28, 7);
                FillBone(w - 196, cy + 42, 98, 28, 7);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Stop();
                _timer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
