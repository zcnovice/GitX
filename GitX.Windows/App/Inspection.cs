using GitX.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private void ShowDiffInPreview(string title, DiffLine[] lines)
    {
        if (topMode == "workspace" && workspaceTab == "history")
        {
            commitPreview?.Cancel();
            commitPreview = null;
            CommitDiffScroll.ChangeView(0, 0, null, true);
            CommitDiffTitle.Text = title;
            CommitDiffHint.Text = lines.Length == 0 ? T("没有可预览的差异", "No diff available") : "";
            CommitDiffLines.ItemsSource = lines.Select(line => new LineItem(line)).ToArray();
            UpdateBackToSplitVisibility();
            return;
        }
        SetTopMode("workspace", refresh: false);
        SetWorkspaceTab("changes", refresh: false);
        if (snapshot != null) RenderChangesList();
        preview?.Cancel();
        preview = null;
        DiffScroll.ChangeView(0, 0, null, true);
        PreviewTitle.Text = title;
        PreviewHint.Text = lines.Length == 0 ? T("没有可预览的差异", "No diff available") : "";
        Lines.ItemsSource = lines.Select(line => new LineItem(line)).ToArray();
    }

    private void InspectionMenu()
    {
        var menu = Menu(T("追溯", "Inspect"));
        Entry(menu, T("文件历史 (--follow)…", "File history (--follow)…"), async () =>
        {
            var path = await PickInspectPath();
            if (path != null) await OpenFileHistory(path);
        });
        Entry(menu, T("逐行追溯 (Blame)…", "Git Blame…"), async () =>
        {
            var path = await PickInspectPath();
            if (path != null) await OpenBlame(path);
        });
        Entry(menu, T("历史完整文件树…", "Historical file tree…"), async () =>
        {
            var rev = showingHistory && History.SelectedItem is LogItem row ? row.Value.Hash : "HEAD";
            await OpenHistoricalTree(rev);
        });
    }

    private async Task<string?> PickInspectPath()
    {
        if (!showingHistory && selectedChange != null) return selectedChange.Path;
        var entries = await repo!.Tree("HEAD", lifetime.Token);
        if (entries.Length == 0) { Notice.Text = T("HEAD 没有可追溯文件", "No tracked files in HEAD"); return null; }
        var query = new TextBox { PlaceholderText = T("搜索文件路径", "Filter file paths") };
        var list = new ListView { Height = 260 };
        void Fill()
        {
            list.Items.Clear();
            var q = query.Text.Trim();
            foreach (var entry in entries.Where(e => q.Length == 0 || e.Path.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(400))
                list.Items.Add(new ListViewItem { Content = entry.Path, Tag = entry.Path });
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        query.TextChanged += (_, _) => Fill();
        Fill();
        var accepted = await Ask(T("选择要追溯的文件", "Choose a file to inspect"), Form(query, list), T("打开", "Open"));
        var selected = accepted && list.SelectedItem is ListViewItem { Tag: string s } ? s : null;
        list.Items.Clear();
        ScheduleMemoryTrim();
        return selected;
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.0} KB",
        _ => $"{bytes / (1024.0 * 1024.0):0.0} MB"
    };

    private async Task OpenHistoricalSource(string revision, string filePath)
    {
        var file = await repo!.ReadFileAt(revision, filePath, token: lifetime.Token);
        string meta = $"{revision[..Math.Min(10, revision.Length)]}  ·  {filePath}  ·  {FormatBytes(file.ByteSize)}";
        if (file.IsBinary)
        {
            await Ask(T("源码预览", "Source preview"), Note(meta + T("\n二进制文件，无法作为文本预览。", "\nBinary file cannot be previewed as text.")));
            return;
        }
        var header = file.IsTruncated
            ? meta + T("  ·  已截断显示前 1.5 MB", "  ·  Truncated to first 1.5 MB")
            : meta;
        var text = new TextBlock
        {
            Text = file.Text, FontFamily = GitXPalette.MonoFont,
            FontSize = 12, IsTextSelectionEnabled = true
        };
        var scroller = new ScrollViewer
        {
            MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, Content = text
        };
        await Ask(T("历史源码", "Historical source"), Form(Note(header), scroller), T("关闭", "Close"));
        ScheduleMemoryTrim();
    }

    private async Task ConfirmRestoreFile(string revision, string filePath)
    {
        var shortRev = revision[..Math.Min(10, revision.Length)];
        if (!await Ask(T("恢复此版本到工作区？", "Restore this revision to working tree?"),
            Note($"{filePath}\n← {shortRev}\n" + T("将覆盖工作区中的当前文件。", "This overwrites the file in your working tree.")),
            T("恢复", "Restore"))) return;
        await RunGit(() => repo!.RestoreFile(filePath, revision, token: lifetime.Token));
        Notice.Text = T($"已恢复 {filePath} 至 {shortRev}", $"Restored {filePath} from {shortRev}");
    }

    private ContentDialog CreateWideDialog(out double sheetW, out double sheetH)
    {
        double dialogW = Math.Clamp(Shell.ActualWidth - 72, 760, 1100);
        sheetW = Math.Clamp(Shell.ActualWidth - 120, 710, 1050);
        sheetH = Math.Clamp(Shell.ActualHeight - 170, 440, 650);
        var dialog = new ContentDialog
        {
            XamlRoot = Shell.XamlRoot,
            RequestedTheme = Shell.RequestedTheme
        };
        dialog.Resources["ContentDialogMaxWidth"] = dialogW;
        dialog.Resources["ContentDialogMinWidth"] = dialogW;
        dialog.Resources["ContentDialogPadding"] = new Thickness(16, 14, 16, 14);
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                dialog.Hide();
            }
        };
        return dialog;
    }

    private static ItemsRepeater CreateDiffRepeater() => new()
    {
        ItemTemplate = (DataTemplate)Application.Current.Resources["GitXDiffLineTemplate"]
    };

    private static LineItem[] SourceLinesToItems(string text, int maxLines = 4000) =>
        text.Split('\n').Take(maxLines)
            .Select((t, i) => new LineItem(new DiffLine("context", t.TrimEnd('\r'), i + 1, i + 1)))
            .ToArray();

    private Button CreateDialogCloseButton(ContentDialog dialog, bool dark)
    {
        var btn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 12 },
            Width = 30, Height = 30, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(0),
            Background = GitXPalette.PillBrush(dark), VerticalAlignment = VerticalAlignment.Center
        };
        btn.Click += (_, _) => dialog.Hide();
        return btn;
    }

    private async Task OpenFileHistory(string filePath, string? revision = null)
    {
        var currentRepo = repo!;
        var entries = await currentRepo.FileHistory(filePath, revision, follow: true, token: lifetime.Token);
        if (entries.Length == 0) { Notice.Text = T("没有找到文件历史", "No file history found"); return; }

        var dark = IsDark;
        var dialog = CreateWideDialog(out double sheetW, out double sheetH);
        var root = new Grid { Width = sheetW, Height = sheetH, RowSpacing = 10 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerGrid = new Grid { ColumnSpacing = 10 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.Children.Add(SheetHeader(
            T("文件历史 (--follow)", "File History (--follow)"),
            filePath + (revision != null ? $"  @  {revision[..Math.Min(10, revision.Length)]}" : ""),
            "\uE81C", Color.FromArgb(255, 0x3B, 0x82, 0xF6),
            GitXPalette.CreatePillBadge(T($"{entries.Length} 条提交", $"{entries.Length} commits"),
                GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 10.5)));
        var closeBtn = CreateDialogCloseButton(dialog, dark);
        Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(closeBtn);
        root.Children.Add(headerGrid);

        var body = new Grid { ColumnSpacing = 12 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10)
        };
        var leftGrid = new Grid { RowSpacing = 8 };
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var filterBox = new TextBox { PlaceholderText = T("筛选摘要、作者或路径…", "Filter subject, author or path…"), CornerRadius = new CornerRadius(8), FontSize = 12 };
        var listHost = new StackPanel { Spacing = 4, Padding = new Thickness(0, 0, 4, 6) };
        var listScroll = new ScrollViewer { Content = listHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(listScroll, 1);
        leftGrid.Children.Add(filterBox);
        leftGrid.Children.Add(listScroll);
        leftCard.Child = leftGrid;
        body.Children.Add(leftCard);

        var rightCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10)
        };
        var rightGrid = new Grid { RowSpacing = 8 };
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var rightTop = new Grid { ColumnSpacing = 8 };
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var detailTitle = new TextBlock { FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var jumpBtn = new Button { Content = T("定位提交", "Jump"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0) };
        var blameBtn = new Button { Content = "Blame", CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0) };
        var restoreBtn = new Button { Content = T("恢复此版本", "Restore"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.AccentSoftBrush(dark), Foreground = GitXPalette.AccentBrush(dark), BorderThickness = new Thickness(0) };
        rightTop.Children.Add(detailTitle);
        Grid.SetColumn(jumpBtn, 1);
        Grid.SetColumn(blameBtn, 2);
        Grid.SetColumn(restoreBtn, 3);
        rightTop.Children.Add(jumpBtn);
        rightTop.Children.Add(blameBtn);
        rightTop.Children.Add(restoreBtn);
        rightGrid.Children.Add(rightTop);

        var modeHost = new ContentControl();
        Grid.SetRow(modeHost, 1);
        rightGrid.Children.Add(modeHost);

        var hintText = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = GitXPalette.TextSecondary(dark), FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        var repeater = CreateDiffRepeater();
        var viewerScroll = new ScrollViewer { Content = repeater, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled };
        Grid.SetRow(hintText, 2);
        Grid.SetRow(viewerScroll, 2);
        rightGrid.Children.Add(hintText);
        rightGrid.Children.Add(viewerScroll);
        rightCard.Child = rightGrid;
        Grid.SetColumn(rightCard, 1);
        body.Children.Add(rightCard);

        Grid.SetRow(body, 1);
        root.Children.Add(body);
        dialog.Content = root;

        FileHistoryEntry? selected = entries.FirstOrDefault();
        string viewMode = "diff"; // "diff" | "source"
        bool closed = false;
        CancellationTokenSource? previewCts = null;
        Func<Task>? pendingAction = null;

        async Task LoadPreviewAsync()
        {
            previewCts?.Cancel();
            previewCts?.Dispose();
            previewCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = previewCts.Token;

            repeater.ItemsSource = null;
            viewerScroll.ChangeView(0, 0, null, true);
            jumpBtn.IsEnabled = blameBtn.IsEnabled = restoreBtn.IsEnabled = selected != null;
            modeHost.Content = SheetSegmentedControl(
                [("diff", T("与工作区对比", "Diff vs Working")), ("source", T("历史源码", "Source"))],
                viewMode,
                next => { if (viewMode == next) return; viewMode = next; _ = LoadPreviewAsync(); },
                fullWidth: false);

            if (selected == null)
            {
                detailTitle.Text = "";
                hintText.Text = T("选择左侧提交以预览", "Select a commit to preview");
                hintText.Visibility = Visibility.Visible;
                return;
            }
            var entry = selected;
            detailTitle.Text = $"{entry.ShortHash}  {entry.Subject}";
            hintText.Text = T("正在加载…", "Loading…");
            hintText.Visibility = Visibility.Visible;
            try
            {
                if (viewMode == "diff")
                {
                    var lines = await currentRepo.FileDiff(filePath, entry.Hash, entry.Path, token: token);
                    if (closed || token.IsCancellationRequested) return;
                    if (lines.Length == 0)
                    {
                        hintText.Text = T("与当前工作区没有差异", "No differences vs working tree");
                        return;
                    }
                    hintText.Visibility = Visibility.Collapsed;
                    repeater.ItemsSource = lines.Select(l => new LineItem(l)).ToArray();
                }
                else
                {
                    var blob = await currentRepo.ReadFileAt(entry.Hash, entry.Path, token: token);
                    if (closed || token.IsCancellationRequested) return;
                    if (blob.IsBinary)
                    {
                        hintText.Text = T("二进制文件，无法预览源码", "Binary file cannot be previewed");
                        return;
                    }
                    var items = SourceLinesToItems(blob.Text);
                    if (items.Length == 0)
                    {
                        hintText.Text = T("空文件", "Empty file");
                        return;
                    }
                    hintText.Visibility = Visibility.Collapsed;
                    repeater.ItemsSource = items;
                }
            }
            catch (OperationCanceledException) when (closed || token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!closed && !token.IsCancellationRequested)
                    hintText.Text = ex.Message;
            }
        }

        void RenderList()
        {
            listHost.Children.Clear();
            var q = filterBox.Text.Trim();
            var matched = entries.Where(e => q.Length == 0
                || e.Subject.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.ShortHash.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Path.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (var entry in matched)
            {
                bool active = selected == entry;
                var code = entry.Status.Length > 0 ? entry.Status[0] : 'M';
                var date = DateTimeOffset.FromUnixTimeSeconds(entry.Timestamp).ToLocalTime().ToString("yyyy-MM-dd");
                var stack = new StackPanel { Spacing = 2 };
                var topLine = new Grid { ColumnSpacing = 6 };
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                topLine.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var badge = GitXPalette.CreatePillBadge(entry.Status, GitXPalette.ChangeColor(code, dark), GitXPalette.ChangeSoftBrush(code, dark).Color, 9.5);
                badge.Padding = new Thickness(5, 0, 5, 0);
                topLine.Children.Add(badge);
                var subj = new TextBlock { Text = entry.Subject, FontSize = 12, FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal, Foreground = GitXPalette.TextPrimary(dark), TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(subj, 1);
                topLine.Children.Add(subj);
                stack.Children.Add(topLine);
                stack.Children.Add(new TextBlock { Text = $"{entry.ShortHash}  ·  {entry.Author}  ·  {date}", FontSize = 10, Foreground = GitXPalette.TextSecondary(dark), TextTrimming = TextTrimming.CharacterEllipsis });
                if (entry.PreviousPath != null)
                    stack.Children.Add(new TextBlock { Text = $"{entry.PreviousPath} → {entry.Path}", FontSize = 9.5, Foreground = GitXPalette.AccentBrush(dark), TextTrimming = TextTrimming.CharacterEllipsis });

                var picked = entry;
                var btn = new Button
                {
                    Content = stack, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(active ? 1 : 0),
                    BorderBrush = active ? GitXPalette.AccentBrush(dark) : null,
                    Background = active ? GitXPalette.AccentSoftBrush(dark) : GitXPalette.TransparentBrush
                };
                btn.Click += (_, _) =>
                {
                    selected = picked;
                    RenderList();
                    _ = LoadPreviewAsync();
                };
                listHost.Children.Add(btn);
            }
        }

        filterBox.TextChanged += (_, _) => RenderList();
        jumpBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            var targetHash = selected.Hash;
            pendingAction = () => JumpToCommitAsync(targetHash);
            dialog.Hide();
        };
        blameBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            var target = selected;
            pendingAction = () => OpenBlame(target.Path, target.Hash);
            dialog.Hide();
        };
        restoreBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            var target = selected;
            pendingAction = () => ConfirmRestoreFile(target.Hash, target.Path);
            dialog.Hide();
        };

        RenderList();
        _ = LoadPreviewAsync();
        try { await dialog.ShowAsync(); }
        finally
        {
            closed = true;
            previewCts?.Cancel();
            previewCts?.Dispose();
            repeater.ItemsSource = null;
            listHost.Children.Clear();
            ScheduleMemoryTrim();
        }
        if (pendingAction != null) await pendingAction();
    }

    private async Task OpenBlame(string filePath, string? revision = null)
    {
        var currentRepo = repo!;
        var blame = await currentRepo.Blame(filePath, revision, lifetime.Token);
        if (blame.Length == 0) { Notice.Text = T("没有可追溯的 Blame 行", "No blame lines available"); return; }

        var dark = IsDark;
        var dialog = CreateWideDialog(out double sheetW, out double sheetH);
        var root = new Grid { Width = sheetW, Height = sheetH, RowSpacing = 10 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerGrid = new Grid { ColumnSpacing = 10 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.Children.Add(SheetHeader(
            T("逐行追溯 (Blame)", "Git Blame"),
            filePath + (revision != null ? $"  @  {revision[..Math.Min(10, revision.Length)]}" : ""),
            "\uE77B", Color.FromArgb(255, 0x8A, 0x63, 0xF2),
            GitXPalette.CreatePillBadge(T($"{blame.Length} 行", $"{blame.Length} lines"),
                GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 10.5)));
        var closeBtn = CreateDialogCloseButton(dialog, dark);
        Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(closeBtn);
        root.Children.Add(headerGrid);

        var body = new Grid { ColumnSpacing = 12 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10)
        };
        var leftGrid = new Grid { RowSpacing = 8 };
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var filterBox = new TextBox { PlaceholderText = T("筛选作者、哈希或代码内容…", "Filter author, hash or code…"), CornerRadius = new CornerRadius(8), FontSize = 12 };
        var list = new ListView();
        Grid.SetRow(list, 1);
        leftGrid.Children.Add(filterBox);
        leftGrid.Children.Add(list);
        leftCard.Child = leftGrid;
        body.Children.Add(leftCard);

        var rightCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10)
        };
        var rightGrid = new Grid { RowSpacing = 8 };
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var commitTitle = new TextBlock { FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var jumpBtn = new Button { Content = T("定位提交", "Jump to Commit"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false };
        var prevBtn = new Button { Content = T("追溯上一版本", "Blame Previous"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false };
        var mainPreviewBtn = new Button { Content = T("在主界面查看", "Open in Main"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.AccentSoftBrush(dark), Foreground = GitXPalette.AccentBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false };
        actionsRow.Children.Add(jumpBtn);
        actionsRow.Children.Add(prevBtn);
        actionsRow.Children.Add(mainPreviewBtn);
        var metaStack = new StackPanel { Spacing = 6 };
        metaStack.Children.Add(commitTitle);
        metaStack.Children.Add(actionsRow);
        rightGrid.Children.Add(metaStack);

        var hintText = new TextBlock { Text = T("选择左侧代码行以查看所属提交差异", "Select a line to inspect its commit diff"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = GitXPalette.TextSecondary(dark), FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var repeater = CreateDiffRepeater();
        var diffScroll = new ScrollViewer { Content = repeater, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled };
        Grid.SetRow(hintText, 2);
        Grid.SetRow(diffScroll, 2);
        rightGrid.Children.Add(hintText);
        rightGrid.Children.Add(diffScroll);
        rightCard.Child = rightGrid;
        Grid.SetColumn(rightCard, 1);
        body.Children.Add(rightCard);

        Grid.SetRow(body, 1);
        root.Children.Add(body);
        dialog.Content = root;

        bool closed = false;
        CancellationTokenSource? diffCts = null;
        DiffLine[]? loadedDiff = null;
        BlameLine? selectedLine = null;
        Func<Task>? pendingAction = null;

        async Task LoadCommitDiffAsync(BlameLine? line)
        {
            diffCts?.Cancel();
            diffCts?.Dispose();
            diffCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = diffCts.Token;

            selectedLine = line;
            loadedDiff = null;
            repeater.ItemsSource = null;
            jumpBtn.IsEnabled = line != null && !line.Uncommitted;
            prevBtn.IsEnabled = line?.PreviousHash != null;
            mainPreviewBtn.IsEnabled = false;
            if (line == null)
            {
                commitTitle.Text = "";
                hintText.Text = T("选择左侧代码行以查看所属提交差异", "Select a line to inspect its commit diff");
                hintText.Visibility = Visibility.Visible;
                return;
            }
            if (line.Uncommitted)
            {
                commitTitle.Text = T("未提交的工作区改动 (WIP)", "Uncommitted working tree line (WIP)");
                hintText.Text = T("该行尚未提交，暂无提交差异可预览", "Line is uncommitted");
                hintText.Visibility = Visibility.Visible;
                return;
            }
            commitTitle.Text = $"{line.ShortHash}  ·  {line.Author}  —  {line.Summary}";
            hintText.Text = T("正在加载提交差异…", "Loading commit diff…");
            hintText.Visibility = Visibility.Visible;
            try
            {
                var diff = await currentRepo.Preview(new Commit(line.Hash, line.ShortHash, line.Summary,
                    line.Author, line.Timestamp, 0, 0, [], [], []), token);
                if (closed || token.IsCancellationRequested) return;
                loadedDiff = diff;
                mainPreviewBtn.IsEnabled = true;
                if (diff.Length == 0)
                {
                    hintText.Text = T("该提交没有文本差异", "No textual diff");
                    return;
                }
                hintText.Visibility = Visibility.Collapsed;
                repeater.ItemsSource = diff.Select(l => new LineItem(l)).ToArray();
            }
            catch (OperationCanceledException) when (closed || token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!closed && !token.IsCancellationRequested)
                    hintText.Text = ex.Message;
            }
        }

        void Fill()
        {
            list.Items.Clear();
            var q = filterBox.Text.Trim();
            foreach (var line in blame)
            {
                var date = line.Uncommitted ? "WIP" : DateTimeOffset.FromUnixTimeSeconds(line.Timestamp).ToLocalTime().ToString("yyyy-MM-dd");
                var mark = line.BlockStart ? "│ " : "  ";
                var text = $"{line.FinalLine,5}  {mark}{line.ShortHash,-7}  {date,-10}  {line.Author,-10}  {line.Content}";
                if (q.Length == 0 || text.Contains(q, StringComparison.OrdinalIgnoreCase) || line.Summary.Contains(q, StringComparison.OrdinalIgnoreCase))
                    list.Items.Add(new ListViewItem
                    {
                        Content = new TextBlock { Text = text, FontFamily = GitXPalette.MonoFont, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis },
                        Tag = line, Padding = new Thickness(6, 2, 6, 2), MinHeight = 24
                    });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }

        filterBox.TextChanged += (_, _) => Fill();
        list.SelectionChanged += (_, _) =>
        {
            var line = list.SelectedItem is ListViewItem { Tag: BlameLine b } ? b : null;
            _ = LoadCommitDiffAsync(line);
        };
        jumpBtn.Click += (_, _) =>
        {
            if (selectedLine == null || selectedLine.Uncommitted) return;
            var targetHash = selectedLine.Hash;
            pendingAction = () => JumpToCommitAsync(targetHash);
            dialog.Hide();
        };
        prevBtn.Click += (_, _) =>
        {
            if (selectedLine?.PreviousHash == null) return;
            var pPath = selectedLine.PreviousPath ?? selectedLine.FilePath;
            var pHash = selectedLine.PreviousHash;
            pendingAction = () => OpenBlame(pPath, pHash);
            dialog.Hide();
        };
        mainPreviewBtn.Click += (_, _) =>
        {
            if (selectedLine == null || loadedDiff == null) return;
            var titleText = $"{selectedLine.ShortHash}  {selectedLine.Summary}";
            var lines = loadedDiff;
            pendingAction = () => { ShowDiffInPreview(titleText, lines); return Task.CompletedTask; };
            dialog.Hide();
        };

        Fill();
        try { await dialog.ShowAsync(); }
        finally
        {
            closed = true;
            diffCts?.Cancel();
            diffCts?.Dispose();
            list.Items.Clear();
            repeater.ItemsSource = null;
            loadedDiff = null;
            ScheduleMemoryTrim();
        }
        if (pendingAction != null) await pendingAction();
    }

    private async Task OpenHistoricalTree(string revision)
    {
        var currentRepo = repo!;
        var entries = await currentRepo.Tree(revision, lifetime.Token);
        if (entries.Length == 0) { Notice.Text = T("该提交没有文件树记录", "No files in commit tree"); return; }

        var shortRev = revision[..Math.Min(10, revision.Length)];
        var dark = IsDark;
        var dialog = CreateWideDialog(out double sheetW, out double sheetH);
        var root = new Grid { Width = sheetW, Height = sheetH, RowSpacing = 10 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerGrid = new Grid { ColumnSpacing = 10 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.Children.Add(SheetHeader(
            T($"历史文件树 · {shortRev}", $"File Tree · {shortRev}"),
            T("浏览该提交快照中的完整文件并实时预览源码或差异", "Browse snapshot files and preview source or diff vs working tree"),
            "\uE8B7", Color.FromArgb(255, 0x10, 0xB9, 0x81),
            GitXPalette.CreatePillBadge(T($"{entries.Length} 个文件", $"{entries.Length} files"),
                GitXPalette.ChangeColor('A', dark), GitXPalette.ChangeSoftBrush('A', dark).Color, 10.5)));
        var closeBtn = CreateDialogCloseButton(dialog, dark);
        Grid.SetColumn(closeBtn, 1);
        headerGrid.Children.Add(closeBtn);
        root.Children.Add(headerGrid);

        var body = new Grid { ColumnSpacing = 12 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(320) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var leftCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10)
        };
        var leftGrid = new Grid { RowSpacing = 8 };
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var filterBox = new TextBox { PlaceholderText = T("筛选文件路径…", "Filter file paths…"), CornerRadius = new CornerRadius(8), FontSize = 12 };
        var list = new ListView();
        Grid.SetRow(list, 1);
        leftGrid.Children.Add(filterBox);
        leftGrid.Children.Add(list);
        leftCard.Child = leftGrid;
        body.Children.Add(leftCard);

        var rightCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 12, 10)
        };
        var rightGrid = new Grid { RowSpacing = 8 };
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var rightTop = new Grid { ColumnSpacing = 6 };
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightTop.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var fileTitle = new TextBlock { FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var histBtn = new Button { Content = T("历史", "History"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false };
        var blameBtn = new Button { Content = "Blame", CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false };
        var restoreBtn = new Button { Content = T("恢复", "Restore"), CornerRadius = new CornerRadius(7), Padding = new Thickness(9, 4, 9, 4), FontSize = 11, Background = GitXPalette.AccentSoftBrush(dark), Foreground = GitXPalette.AccentBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false };
        rightTop.Children.Add(fileTitle);
        Grid.SetColumn(histBtn, 1);
        Grid.SetColumn(blameBtn, 2);
        Grid.SetColumn(restoreBtn, 3);
        rightTop.Children.Add(histBtn);
        rightTop.Children.Add(blameBtn);
        rightTop.Children.Add(restoreBtn);
        rightGrid.Children.Add(rightTop);

        var modeHost = new ContentControl();
        Grid.SetRow(modeHost, 1);
        rightGrid.Children.Add(modeHost);

        var hintText = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Foreground = GitXPalette.TextSecondary(dark), FontSize = 12.5 };
        var repeater = CreateDiffRepeater();
        var viewerScroll = new ScrollViewer { Content = repeater, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled };
        Grid.SetRow(hintText, 2);
        Grid.SetRow(viewerScroll, 2);
        rightGrid.Children.Add(hintText);
        rightGrid.Children.Add(viewerScroll);
        rightCard.Child = rightGrid;
        Grid.SetColumn(rightCard, 1);
        body.Children.Add(rightCard);

        Grid.SetRow(body, 1);
        root.Children.Add(body);
        dialog.Content = root;

        string viewMode = "source"; // "source" | "diff"
        TreeEntry? selected = null;
        bool closed = false;
        CancellationTokenSource? previewCts = null;
        Func<Task>? pendingAction = null;

        async Task LoadPreviewAsync()
        {
            previewCts?.Cancel();
            previewCts?.Dispose();
            previewCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = previewCts.Token;

            repeater.ItemsSource = null;
            viewerScroll.ChangeView(0, 0, null, true);
            histBtn.IsEnabled = blameBtn.IsEnabled = restoreBtn.IsEnabled = selected != null;
            modeHost.Content = SheetSegmentedControl(
                [("source", T("历史源码", "Source")), ("diff", T("与工作区对比", "Diff vs Working"))],
                viewMode,
                next => { if (viewMode == next) return; viewMode = next; _ = LoadPreviewAsync(); },
                fullWidth: false);

            if (selected == null)
            {
                fileTitle.Text = "";
                hintText.Text = T("选择左侧文件以预览", "Select a file to preview");
                hintText.Visibility = Visibility.Visible;
                return;
            }
            var entry = selected;
            fileTitle.Text = entry.Path;
            hintText.Text = T("正在加载…", "Loading…");
            hintText.Visibility = Visibility.Visible;
            try
            {
                if (viewMode == "source")
                {
                    var blob = await currentRepo.ReadFileAt(revision, entry.Path, token: token);
                    if (closed || token.IsCancellationRequested) return;
                    fileTitle.Text = $"{entry.Path}  ({FormatBytes(blob.ByteSize)})";
                    if (blob.IsBinary)
                    {
                        hintText.Text = T("二进制文件，无法作为文本预览", "Binary file");
                        return;
                    }
                    var items = SourceLinesToItems(blob.Text);
                    if (items.Length == 0)
                    {
                        hintText.Text = T("空文件", "Empty file");
                        return;
                    }
                    hintText.Visibility = Visibility.Collapsed;
                    repeater.ItemsSource = items;
                }
                else
                {
                    var diff = await currentRepo.FileDiff(entry.Path, revision, token: token);
                    if (closed || token.IsCancellationRequested) return;
                    if (diff.Length == 0)
                    {
                        hintText.Text = T("与当前工作区没有差异", "No differences vs working tree");
                        return;
                    }
                    hintText.Visibility = Visibility.Collapsed;
                    repeater.ItemsSource = diff.Select(l => new LineItem(l)).ToArray();
                }
            }
            catch (OperationCanceledException) when (closed || token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!closed && !token.IsCancellationRequested)
                    hintText.Text = ex.Message;
            }
        }

        void Fill()
        {
            list.Items.Clear();
            var q = filterBox.Text.Trim();
            foreach (var entry in entries.Where(e => q.Length == 0 || e.Path.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(500))
            {
                var size = entry.Size.HasValue ? $"  ({FormatBytes(entry.Size.Value)})" : "";
                list.Items.Add(new ListViewItem
                {
                    Content = new TextBlock { Text = entry.Path + size, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis },
                    Tag = entry, Padding = new Thickness(6, 3, 6, 3), MinHeight = 26
                });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }

        filterBox.TextChanged += (_, _) => Fill();
        list.SelectionChanged += (_, _) =>
        {
            selected = list.SelectedItem is ListViewItem { Tag: TreeEntry t } ? t : null;
            _ = LoadPreviewAsync();
        };
        histBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            var path = selected.Path;
            pendingAction = () => OpenFileHistory(path, revision);
            dialog.Hide();
        };
        blameBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            var path = selected.Path;
            pendingAction = () => OpenBlame(path, revision);
            dialog.Hide();
        };
        restoreBtn.Click += (_, _) =>
        {
            if (selected == null) return;
            var path = selected.Path;
            pendingAction = () => ConfirmRestoreFile(revision, path);
            dialog.Hide();
        };

        Fill();
        try { await dialog.ShowAsync(); }
        finally
        {
            closed = true;
            previewCts?.Cancel();
            previewCts?.Dispose();
            list.Items.Clear();
            repeater.ItemsSource = null;
            ScheduleMemoryTrim();
        }
        if (pendingAction != null) await pendingAction();
    }
}
