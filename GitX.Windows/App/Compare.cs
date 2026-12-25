using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private CompareEndpoint? pinnedCompareBase;

    private void CompareMenu()
    {
        var menu = Menu(T("对比", "Compare"));
        Entry(menu, T("统一版本对比…", "Compare revisions…"), OpenComparePicker);
        Entry(menu, T("对比当前提交与工作区", "Compare selected commit vs working tree"), async () =>
        {
            var commit = showingHistory && History.SelectedItem is LogItem row ? row.Value : null;
            if (commit == null) throw new InvalidOperationException(T("请先在提交历史中选择提交。", "Select a commit in History first."));
            var baseEnd = new CompareEndpoint("commit", commit.Hash, $"{commit.ShortHash}  {commit.Subject}");
            await ShowCompareResult(baseEnd, CompareEndpoint.WorkingTree(T("当前工作区", "Working tree")), false);
        });
        Entry(menu, T("固定当前提交为对比基准", "Pin selected commit as compare base"), () =>
        {
            var commit = showingHistory && History.SelectedItem is LogItem row ? row.Value : null;
            if (commit == null) throw new InvalidOperationException(T("请先在提交历史中选择提交。", "Select a commit in History first."));
            pinnedCompareBase = new CompareEndpoint("commit", commit.Hash, $"{commit.ShortHash}  {commit.Subject}");
            BuildToolbar();
            Notice.Text = T($"已固定对比基准：{commit.ShortHash}", $"Pinned compare base: {commit.ShortHash}");
            return Task.CompletedTask;
        });
        if (pinnedCompareBase != null)
        {
            var shortLabel = pinnedCompareBase.Ref[..Math.Min(7, pinnedCompareBase.Ref.Length)];
            Entry(menu, T($"与固定基准 ({shortLabel}) 对比", $"Compare with pinned ({shortLabel})"), async () =>
            {
                var target = showingHistory && History.SelectedItem is LogItem row && row.Value.Hash != pinnedCompareBase.Ref
                    ? new CompareEndpoint("commit", row.Value.Hash, $"{row.Value.ShortHash}  {row.Value.Subject}")
                    : CompareEndpoint.WorkingTree(T("当前工作区", "Working tree"));
                await ShowCompareResult(pinnedCompareBase, target, false);
            });
            Entry(menu, T($"清除固定基准 ({shortLabel})", $"Clear pinned base ({shortLabel})"), () =>
            {
                pinnedCompareBase = null;
                BuildToolbar();
                Notice.Text = T("已清除固定对比基准", "Cleared pinned compare base");
                return Task.CompletedTask;
            });
        }
    }

    private async Task<CompareEndpoint[]> LoadCompareEndpoints()
    {
        var list = new List<CompareEndpoint>
        {
            CompareEndpoint.WorkingTree(T("当前工作区", "Working tree"))
        };
        foreach (var b in await repo!.Names("local", lifetime.Token))
            list.Add(new("branch", b, T($"[本地] {b}", $"[Branch] {b}")));
        foreach (var r in await repo.Names("tracking", lifetime.Token))
            list.Add(new("remote", r, T($"[远程] {r}", $"[Remote] {r}")));
        foreach (var t in await repo.Names("tag", lifetime.Token))
            list.Add(new("tag", t, T($"[标签] {t}", $"[Tag] {t}")));
        foreach (var s in await repo.Names("stash", lifetime.Token))
        {
            var refName = s.Split(' ')[0];
            list.Add(new("stash", refName, $"[Stash] {s}"));
        }
        foreach (var c in commits.Take(100))
            list.Add(new("commit", c.Hash, $"{c.ShortHash}  {c.Subject}"));
        return list.ToArray();
    }

    private Task OpenComparePicker() => ShowCompareSheetAsync(null, null, false);

    private Task ShowCompareResult(CompareEndpoint baseEnd, CompareEndpoint targetEnd, bool threeDot) =>
        ShowCompareSheetAsync(baseEnd, targetEnd, threeDot);

    private async Task ShowCompareSheetAsync(CompareEndpoint? initialBase, CompareEndpoint? initialTarget, bool initialThreeDot)
    {
        if (repo == null) return;
        var endpoints = (await LoadCompareEndpoints()).ToList();
        if (endpoints.Count < 2)
        {
            Notice.Text = T("没有足够的对比端点", "Not enough revisions to compare");
            return;
        }

        int EnsureEndpoint(CompareEndpoint? candidate, int fallbackIndex)
        {
            if (candidate == null) return Math.Clamp(fallbackIndex, 0, endpoints.Count - 1);
            int idx = endpoints.FindIndex(e => e.Kind == candidate.Kind && e.Ref == candidate.Ref);
            if (idx >= 0) return idx;
            endpoints.Insert(0, candidate);
            return 0;
        }

        int defaultBranchIdx = endpoints.FindIndex(e => e.Kind == "branch" && e.Ref == snapshot?.Branch);
        int baseIdx = EnsureEndpoint(initialBase, defaultBranchIdx >= 0 ? defaultBranchIdx : 0);
        int targetIdx = EnsureEndpoint(initialTarget, 0);
        if (initialTarget == null && baseIdx == targetIdx && endpoints.Count > 1)
            targetIdx = baseIdx == 0 ? 1 : 0;

        var dark = IsDark;
        double dialogW = Math.Clamp(Shell.ActualWidth - 72, 760, 1120);
        double sheetW = Math.Clamp(Shell.ActualWidth - 120, 710, 1070);
        double sheetH = Math.Clamp(Shell.ActualHeight - 170, 440, 660);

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

        var root = new Grid { Width = sheetW, Height = sheetH, RowSpacing = 10 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // State
        bool threeDot = initialThreeDot;
        bool suppressing = false;
        bool commitMode = false;
        bool closed = false;
        CompareSummary? currentSummary = null;
        CompareFile? selectedFile = null;
        CompareCommit? selectedCommit = null;
        CancellationTokenSource? compareCts = null;
        CancellationTokenSource? diffCts = null;
        Func<Task>? pendingInspect = null;

        // 1. Header bar
        var header = new Grid { ColumnSpacing = 10 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var headerIcon = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(10),
            Background = GitXPalette.HeroGradient(isStats: true),
            Child = new FontIcon
            {
                Glyph = "\uE8AB", FontSize = 15, Foreground = GitXPalette.WhiteBrush,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        header.Children.Add(headerIcon);

        var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        titleStack.Children.Add(new TextBlock
        {
            Text = T("版本对比", "Compare Revisions"),
            FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = GitXPalette.TextPrimary(dark)
        });
        var subtitleText = new TextBlock
        {
            FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        titleStack.Children.Add(subtitleText);
        Grid.SetColumn(titleStack, 1);
        header.Children.Add(titleStack);

        var statsPills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(statsPills, 2);
        header.Children.Add(statsPills);

        var closeBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 12 },
            Width = 30, Height = 30, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(0),
            Background = GitXPalette.PillBrush(dark), VerticalAlignment = VerticalAlignment.Center
        };
        closeBtn.Click += (_, _) => dialog.Hide();
        Grid.SetColumn(closeBtn, 3);
        header.Children.Add(closeBtn);
        root.Children.Add(header);

        // 2. Control bar
        var controlCard = new Border
        {
            Background = GitXPalette.PillBrush(dark),
            BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(8, 6, 8, 6)
        };
        var controls = new Grid { ColumnSpacing = 8 };
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        controls.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        ComboBox MakeEndpointCombo(int idx)
        {
            var cb = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, FontSize = 12, CornerRadius = new CornerRadius(8) };
            foreach (var e in endpoints) cb.Items.Add(e.Label);
            cb.SelectedIndex = idx;
            return cb;
        }
        var baseCombo = MakeEndpointCombo(baseIdx);
        var swapBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE8AB", FontSize = 12 },
            Width = 32, Height = 32, Padding = new Thickness(0),
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            BorderBrush = GitXPalette.BorderBrush(dark), Background = GitXPalette.CardBrush(dark)
        };
        ToolTipService.SetToolTip(swapBtn, T("互换基准与目标", "Swap base and target"));
        var targetCombo = MakeEndpointCombo(targetIdx);

        var modeSegBorder = new Border
        {
            Background = GitXPalette.CardBrush(dark),
            BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(2)
        };
        var modeSeg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var twoDotBtn = new Button { Content = T("直接对比 (A..B)", "Direct (A..B)"), CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5, BorderThickness = new Thickness(0) };
        var threeDotBtn = new Button { Content = T("分支增量 (A...B)", "Merge Base (A...B)"), CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5, BorderThickness = new Thickness(0) };
        modeSeg.Children.Add(twoDotBtn);
        modeSeg.Children.Add(threeDotBtn);
        modeSegBorder.Child = modeSeg;

        controls.Children.Add(baseCombo);
        Grid.SetColumn(swapBtn, 1);
        controls.Children.Add(swapBtn);
        Grid.SetColumn(targetCombo, 2);
        controls.Children.Add(targetCombo);
        Grid.SetColumn(modeSegBorder, 3);
        controls.Children.Add(modeSegBorder);
        controlCard.Child = controls;
        Grid.SetRow(controlCard, 1);
        root.Children.Add(controlCard);

        // 3. Dual pane body
        var body = new Grid { ColumnSpacing = 12 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(330) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Left pane
        var leftCard = new Border
        {
            Background = GitXPalette.CardBrush(dark),
            BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10)
        };
        var leftGrid = new Grid { RowSpacing = 8 };
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var leftSegBorder = new Border
        {
            Background = GitXPalette.PillBrush(dark), CornerRadius = new CornerRadius(9),
            Padding = new Thickness(3), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var leftSeg = new Grid { ColumnSpacing = 2 };
        leftSeg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        leftSeg.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var filesTabBtn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 4, 8, 4), FontSize = 11.5, BorderThickness = new Thickness(0) };
        var commitsTabBtn = new Button { HorizontalAlignment = HorizontalAlignment.Stretch, CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 4, 8, 4), FontSize = 11.5, BorderThickness = new Thickness(0) };
        Grid.SetColumn(commitsTabBtn, 1);
        leftSeg.Children.Add(filesTabBtn);
        leftSeg.Children.Add(commitsTabBtn);
        leftSegBorder.Child = leftSeg;
        leftGrid.Children.Add(leftSegBorder);

        var filterBox = new TextBox
        {
            PlaceholderText = T("过滤差异文件或提交…", "Filter files or commits…"),
            CornerRadius = new CornerRadius(8), FontSize = 12
        };
        Grid.SetRow(filterBox, 1);
        leftGrid.Children.Add(filterBox);

        var leftListHost = new StackPanel { Spacing = 3, Padding = new Thickness(0, 0, 4, 6) };
        var leftScroll = new ScrollViewer { Content = leftListHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(leftScroll, 2);
        leftGrid.Children.Add(leftScroll);
        leftCard.Child = leftGrid;
        body.Children.Add(leftCard);

        // Right pane
        var rightCard = new Border
        {
            Background = GitXPalette.CardBrush(dark),
            BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12, 10, 12, 10)
        };
        var rightGrid = new Grid { RowSpacing = 8 };
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var rightHeader = new Grid { ColumnSpacing = 8 };
        rightHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rightHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rightHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var diffFileTitle = new TextBlock
        {
            FontSize = 12.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = GitXPalette.TextPrimary(dark), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var diffStatPills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var historyBtn = new Button
        {
            Content = T("历史", "History"), CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 4, 9, 4), FontSize = 11,
            Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false
        };
        var blameBtn = new Button
        {
            Content = "Blame", CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 4, 9, 4), FontSize = 11,
            Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), IsEnabled = false
        };
        var jumpCommitBtn = new Button
        {
            Content = T("定位提交", "Jump to Commit"), CornerRadius = new CornerRadius(7),
            Padding = new Thickness(9, 4, 9, 4), FontSize = 11,
            Background = GitXPalette.AccentSoftBrush(dark), Foreground = GitXPalette.AccentBrush(dark),
            BorderThickness = new Thickness(0), IsEnabled = false, Visibility = Visibility.Collapsed
        };
        rightHeader.Children.Add(diffFileTitle);
        Grid.SetColumn(diffStatPills, 1);
        rightHeader.Children.Add(diffStatPills);
        Grid.SetColumn(historyBtn, 2);
        rightHeader.Children.Add(historyBtn);
        Grid.SetColumn(blameBtn, 3);
        rightHeader.Children.Add(blameBtn);
        Grid.SetColumn(jumpCommitBtn, 4);
        rightHeader.Children.Add(jumpCommitBtn);
        rightGrid.Children.Add(rightHeader);

        var diffHint = new TextBlock
        {
            Text = T("正在加载对比数据…", "Loading comparison…"),
            Foreground = GitXPalette.TextSecondary(dark), FontSize = 12.5,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        };
        var diffRepeater = new ItemsRepeater
        {
            ItemTemplate = (DataTemplate)Application.Current.Resources["GitXDiffLineTemplate"]
        };
        var diffScroll = new ScrollViewer
        {
            Content = diffRepeater,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled
        };
        Grid.SetRow(diffHint, 1);
        Grid.SetRow(diffScroll, 1);
        rightGrid.Children.Add(diffHint);
        rightGrid.Children.Add(diffScroll);
        rightCard.Child = rightGrid;
        Grid.SetColumn(rightCard, 1);
        body.Children.Add(rightCard);

        Grid.SetRow(body, 2);
        root.Children.Add(body);
        dialog.Content = root;

        CompareEndpoint CurrentBase() => endpoints[Math.Clamp(baseCombo.SelectedIndex, 0, endpoints.Count - 1)];
        CompareEndpoint CurrentTarget() => endpoints[Math.Clamp(targetCombo.SelectedIndex, 0, endpoints.Count - 1)];

        void StyleModeButtons()
        {
            void Apply(Button b, bool active)
            {
                b.Background = active ? GitXPalette.AccentBrush(dark) : GitXPalette.TransparentBrush;
                b.Foreground = active ? GitXPalette.WhiteBrush : GitXPalette.TextSecondary(dark);
                b.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            }
            Apply(twoDotBtn, !threeDot);
            Apply(threeDotBtn, threeDot);

            void ApplyLeftTab(Button b, bool active)
            {
                b.Background = active ? GitXPalette.CardBrush(dark) : GitXPalette.TransparentBrush;
                b.Foreground = active ? GitXPalette.TextPrimary(dark) : GitXPalette.TextSecondary(dark);
                b.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
            }
            ApplyLeftTab(filesTabBtn, !commitMode);
            ApplyLeftTab(commitsTabBtn, commitMode);
        }

        void RenderDiffLines(DiffLine[] lines, string emptyText)
        {
            diffScroll.ChangeView(0, 0, null, true);
            if (lines.Length == 0)
            {
                diffRepeater.ItemsSource = null;
                diffHint.Text = emptyText;
                diffHint.Visibility = Visibility.Visible;
                return;
            }
            diffHint.Visibility = Visibility.Collapsed;
            diffRepeater.ItemsSource = lines.Select(raw => new LineItem(raw)).ToArray();
        }

        async Task LoadSelectedDiffAsync()
        {
            diffCts?.Cancel();
            diffCts?.Dispose();
            diffCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = diffCts.Token;

            diffStatPills.Children.Clear();
            diffRepeater.ItemsSource = null;
            historyBtn.IsEnabled = blameBtn.IsEnabled = false;
            jumpCommitBtn.IsEnabled = false;

            if (commitMode)
            {
                historyBtn.Visibility = blameBtn.Visibility = Visibility.Collapsed;
                jumpCommitBtn.Visibility = Visibility.Visible;
                jumpCommitBtn.IsEnabled = selectedCommit != null;
                if (selectedCommit == null)
                {
                    diffFileTitle.Text = T("差异提交", "Commits");
                    diffHint.Text = T("选择左侧提交以查看完整差异", "Select a commit to preview");
                    diffHint.Visibility = Visibility.Visible;
                    return;
                }
                var c = selectedCommit;
                diffFileTitle.Text = $"{c.ShortHash}  {c.Subject}";
                diffHint.Text = T("正在加载提交差异…", "Loading commit diff…");
                diffHint.Visibility = Visibility.Visible;
                try
                {
                    var commitObj = new Commit(c.Hash, c.ShortHash, c.Subject, c.Author, c.Timestamp, 0, 0, [], [], []);
                    var lines = await repo.Preview(commitObj, token);
                    if (closed || token.IsCancellationRequested) return;
                    RenderDiffLines(lines, T("该提交没有文本差异", "No textual diff"));
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested || closed) { }
                catch (Exception ex)
                {
                    if (!closed && !token.IsCancellationRequested)
                    {
                        diffHint.Text = ex.Message;
                        diffHint.Visibility = Visibility.Visible;
                    }
                }
                return;
            }

            historyBtn.Visibility = blameBtn.Visibility = Visibility.Visible;
            jumpCommitBtn.Visibility = Visibility.Collapsed;

            if (selectedFile == null)
            {
                diffFileTitle.Text = T("差异预览", "Diff preview");
                diffHint.Text = T("选择左侧文件以查看差异", "Select a file to view diff");
                diffHint.Visibility = Visibility.Visible;
                return;
            }

            var f = selectedFile;
            diffFileTitle.Text = f.OldPath != null ? $"{f.OldPath} → {f.Path}" : f.Path;
            if (f.IsBinary)
                diffStatPills.Children.Add(GitXPalette.CreatePillBadge("Bin", GitXPalette.TextSecondary(dark).Color, GitXPalette.PillBrush(dark).Color, 10));
            else
            {
                if (f.Additions > 0)
                    diffStatPills.Children.Add(GitXPalette.CreatePillBadge($"+{f.Additions}",
                        GitXPalette.ChangeColor('A', dark), Color.FromArgb(26, 0x10, 0xB9, 0x81), 10));
                if (f.Deletions > 0)
                    diffStatPills.Children.Add(GitXPalette.CreatePillBadge($"-{f.Deletions}",
                        Color.FromArgb(255, 0xDC, 0x26, 0x26), Color.FromArgb(26, 0xEF, 0x44, 0x44), 10));
            }
            historyBtn.IsEnabled = blameBtn.IsEnabled = true;
            diffHint.Text = T("正在加载差异…", "Loading diff…");
            diffHint.Visibility = Visibility.Visible;
            try
            {
                var diff = await repo.CompareFileDiff(CurrentBase(), CurrentTarget(), threeDot, f.Path, f.OldPath, token);
                if (closed || token.IsCancellationRequested) return;
                RenderDiffLines(diff, f.IsBinary ? T("二进制文件无法预览文本差异", "Binary file") : T("没有文本差异", "No textual diff"));
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested || closed) { }
            catch (Exception ex)
            {
                if (!closed && !token.IsCancellationRequested)
                {
                    diffHint.Text = ex.Message;
                    diffHint.Visibility = Visibility.Visible;
                }
            }
        }

        void RenderLeftList()
        {
            leftListHost.Children.Clear();
            StyleModeButtons();
            if (currentSummary == null) return;
            var q = filterBox.Text.Trim();

            if (!commitMode)
            {
                var files = currentSummary.Files.Where(f =>
                {
                    var full = f.OldPath != null ? $"{f.OldPath} {f.Path}" : f.Path;
                    return q.Length == 0 || full.Contains(q, StringComparison.OrdinalIgnoreCase);
                }).ToArray();
                if (files.Length == 0)
                {
                    leftListHost.Children.Add(new TextBlock
                    {
                        Text = q.Length > 0 ? T("无匹配文件", "No matching files") : T("两个版本没有文件差异", "No file differences"),
                        FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark),
                        HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0)
                    });
                    return;
                }
                foreach (var f in files)
                {
                    bool active = selectedFile == f;
                    var code = f.Status.Length > 0 ? f.Status[0] : 'M';
                    var (name, dir) = SplitFilePath(f.Path);
                    var row = new Grid { ColumnSpacing = 7 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.Children.Add(new Border
                    {
                        Width = 20, Height = 20, CornerRadius = new CornerRadius(5),
                        Background = GitXPalette.ChangeSoftBrush(code, dark),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = f.Status, FontFamily = GitXPalette.MonoFont,
                            FontSize = 10, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                            Foreground = GitXPalette.ChangeBrush(code, dark),
                            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                        }
                    });
                    var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
                    textStack.Children.Add(new TextBlock
                    {
                        Text = name, FontSize = 12,
                        FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                        Foreground = GitXPalette.TextPrimary(dark), TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    var sub = f.OldPath != null ? $"{f.OldPath} →" : dir;
                    if (sub.Length > 0)
                        textStack.Children.Add(new TextBlock
                        {
                            Text = sub, FontSize = 10, Foreground = GitXPalette.TextSecondary(dark),
                            TextTrimming = TextTrimming.CharacterEllipsis
                        });
                    Grid.SetColumn(textStack, 1);
                    row.Children.Add(textStack);

                    var statPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
                    if (f.IsBinary)
                        statPanel.Children.Add(new TextBlock { Text = "Bin", FontSize = 10, FontFamily = GitXPalette.MonoFont, Foreground = GitXPalette.TextSecondary(dark) });
                    else
                    {
                        if (f.Additions > 0)
                            statPanel.Children.Add(new TextBlock { Text = $"+{f.Additions}", FontSize = 10.5, FontFamily = GitXPalette.MonoFont, Foreground = GitXPalette.ChangeBrush('A', dark) });
                        if (f.Deletions > 0)
                            statPanel.Children.Add(new TextBlock { Text = $"-{f.Deletions}", FontSize = 10.5, FontFamily = GitXPalette.MonoFont, Foreground = GitXPalette.GetBrush(Color.FromArgb(255, 0xDC, 0x26, 0x26)) });
                    }
                    Grid.SetColumn(statPanel, 2);
                    row.Children.Add(statPanel);

                    var btn = new Button
                    {
                        Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(6, 5, 7, 5), CornerRadius = new CornerRadius(7),
                        BorderThickness = new Thickness(active ? 1 : 0),
                        BorderBrush = active ? GitXPalette.AccentBrush(dark) : null,
                        Background = active ? GitXPalette.AccentSoftBrush(dark) : GitXPalette.TransparentBrush
                    };
                    ToolTipService.SetToolTip(btn, f.OldPath != null ? $"{f.OldPath} → {f.Path}" : f.Path);
                    btn.Click += async (_, _) =>
                    {
                        selectedFile = f;
                        RenderLeftList();
                        await LoadSelectedDiffAsync();
                    };
                    leftListHost.Children.Add(btn);
                }
            }
            else
            {
                var list = currentSummary.Ahead.Where(c =>
                    q.Length == 0
                    || c.Subject.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || c.Author.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || c.ShortHash.Contains(q, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (list.Length == 0)
                {
                    leftListHost.Children.Add(new TextBlock
                    {
                        Text = q.Length > 0 ? T("无匹配提交", "No matching commits") : T("目标分支没有领先提交", "No commits ahead"),
                        FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark),
                        HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 0)
                    });
                    return;
                }
                foreach (var c in list)
                {
                    bool active = selectedCommit == c;
                    var stack = new StackPanel { Spacing = 2 };
                    stack.Children.Add(new TextBlock
                    {
                        Text = c.Subject, FontSize = 12,
                        FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                        Foreground = GitXPalette.TextPrimary(dark), TextTrimming = TextTrimming.CharacterEllipsis
                    });
                    var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                    meta.Children.Add(GitXPalette.CreatePillBadge(c.ShortHash, GitXPalette.TextSecondary(dark).Color, GitXPalette.PillBrush(dark).Color, 9.5));
                    meta.Children.Add(new TextBlock
                    {
                        Text = $"{c.Author}  ·  {FormatRelativeCompact(c.Timestamp)}",
                        FontSize = 10, Foreground = GitXPalette.TextSecondary(dark),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                    stack.Children.Add(meta);

                    var btn = new Button
                    {
                        Content = stack, HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch,
                        Padding = new Thickness(8, 6, 8, 6), CornerRadius = new CornerRadius(7),
                        BorderThickness = new Thickness(active ? 1 : 0),
                        BorderBrush = active ? GitXPalette.AccentBrush(dark) : null,
                        Background = active ? GitXPalette.AccentSoftBrush(dark) : GitXPalette.TransparentBrush
                    };
                    btn.Click += async (_, _) =>
                    {
                        selectedCommit = c;
                        RenderLeftList();
                        await LoadSelectedDiffAsync();
                    };
                    leftListHost.Children.Add(btn);
                }
            }
        }

        async Task ReloadCompareAsync()
        {
            compareCts?.Cancel();
            compareCts?.Dispose();
            compareCts = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = compareCts.Token;

            var bEnd = CurrentBase();
            var tEnd = CurrentTarget();
            var sep = threeDot && !bEnd.IsWorkingTree && !tEnd.IsWorkingTree ? "..." : "..";
            subtitleText.Text = $"{bEnd.Label}  {sep}  {tEnd.Label}";
            statsPills.Children.Clear();
            leftListHost.Children.Clear();
            diffRepeater.ItemsSource = null;
            diffHint.Text = T("正在计算版本差异…", "Computing diff…");
            diffHint.Visibility = Visibility.Visible;
            StyleModeButtons();

            try
            {
                var summary = await repo.Compare(bEnd, tEnd, threeDot, token);
                if (closed || token.IsCancellationRequested) return;
                currentSummary = summary;
                filesTabBtn.Content = T($"差异文件 ({summary.Files.Length})", $"Files ({summary.Files.Length})");
                commitsTabBtn.Content = T($"差异提交 ({summary.Ahead.Length})", $"Commits ({summary.Ahead.Length})");

                statsPills.Children.Clear();
                statsPills.Children.Add(GitXPalette.CreatePillBadge(T($"{summary.Files.Length} 个文件", $"{summary.Files.Length} files"),
                    GitXPalette.TextPrimary(dark).Color, GitXPalette.PillBrush(dark).Color, 10.5));
                if (summary.TotalAdditions > 0)
                    statsPills.Children.Add(GitXPalette.CreatePillBadge($"+{summary.TotalAdditions}",
                        GitXPalette.ChangeColor('A', dark), Color.FromArgb(26, 0x10, 0xB9, 0x81), 10.5));
                if (summary.TotalDeletions > 0)
                    statsPills.Children.Add(GitXPalette.CreatePillBadge($"-{summary.TotalDeletions}",
                        Color.FromArgb(255, 0xDC, 0x26, 0x26), Color.FromArgb(26, 0xEF, 0x44, 0x44), 10.5));
                if (!bEnd.IsWorkingTree && !tEnd.IsWorkingTree)
                    statsPills.Children.Add(GitXPalette.CreatePillBadge($"↑{summary.Ahead.Length} ↓{summary.BehindCount}",
                        GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 10.5));

                selectedFile = summary.Files.FirstOrDefault();
                selectedCommit = summary.Ahead.FirstOrDefault();
                RenderLeftList();
                await LoadSelectedDiffAsync();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested || closed) { }
            catch (Exception ex)
            {
                if (!closed && !token.IsCancellationRequested)
                {
                    diffHint.Text = ex.Message;
                    diffHint.Visibility = Visibility.Visible;
                }
            }
        }

        baseCombo.SelectionChanged += (_, _) => { if (!suppressing) _ = ReloadCompareAsync(); };
        targetCombo.SelectionChanged += (_, _) => { if (!suppressing) _ = ReloadCompareAsync(); };
        swapBtn.Click += (_, _) =>
        {
            suppressing = true;
            int tmp = baseCombo.SelectedIndex;
            baseCombo.SelectedIndex = targetCombo.SelectedIndex;
            targetCombo.SelectedIndex = tmp;
            suppressing = false;
            _ = ReloadCompareAsync();
        };
        twoDotBtn.Click += (_, _) => { if (!threeDot) return; threeDot = false; _ = ReloadCompareAsync(); };
        threeDotBtn.Click += (_, _) => { if (threeDot) return; threeDot = true; _ = ReloadCompareAsync(); };
        filesTabBtn.Click += async (_, _) => { if (!commitMode) return; commitMode = false; RenderLeftList(); await LoadSelectedDiffAsync(); };
        commitsTabBtn.Click += async (_, _) => { if (commitMode) return; commitMode = true; RenderLeftList(); await LoadSelectedDiffAsync(); };
        filterBox.TextChanged += (_, _) => RenderLeftList();
        historyBtn.Click += (_, _) =>
        {
            if (selectedFile == null) return;
            var path = selectedFile.Path;
            var rev = CurrentTarget().IsWorkingTree ? null : CurrentTarget().Ref;
            pendingInspect = () => OpenFileHistory(path, rev);
            dialog.Hide();
        };
        blameBtn.Click += (_, _) =>
        {
            if (selectedFile == null) return;
            var path = selectedFile.Path;
            var rev = CurrentTarget().IsWorkingTree ? null : CurrentTarget().Ref;
            pendingInspect = () => OpenBlame(path, rev);
            dialog.Hide();
        };
        jumpCommitBtn.Click += (_, _) =>
        {
            if (selectedCommit == null) return;
            var targetHash = selectedCommit.Hash;
            pendingInspect = () => JumpToCommitAsync(targetHash);
            dialog.Hide();
        };

        filesTabBtn.Content = T("差异文件 (0)", "Files (0)");
        commitsTabBtn.Content = T("差异提交 (0)", "Commits (0)");
        _ = ReloadCompareAsync();

        try
        {
            await dialog.ShowAsync();
        }
        finally
        {
            closed = true;
            compareCts?.Cancel();
            compareCts?.Dispose();
            diffCts?.Cancel();
            diffCts?.Dispose();
            diffRepeater.ItemsSource = null;
            leftListHost.Children.Clear();
            statsPills.Children.Clear();
            diffStatPills.Children.Clear();
            currentSummary = null;
            selectedFile = null;
            selectedCommit = null;
            ScheduleMemoryTrim();
        }

        if (pendingInspect != null)
            await pendingInspect();
    }
}
