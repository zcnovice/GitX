using GitX.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private string? operation;

    private void IntegrationMenus()
    {
        var trees = Menu(T("工作树", "Worktrees"));
        Entry(trees, T("创建并打开", "Create and open"), NewTree);
        Entry(trees, T("切换或管理", "Switch or manage"), ManageTrees);
        Entry(trees, T("清理失效记录", "Prune stale records"), async () =>
        {
            var stale = (await repo!.Worktrees(lifetime.Token)).Where(t => t.Stale).Select(t => t.Path).ToArray();
            if (stale.Length == 0) { Notice.Text = T("没有失效记录", "No stale records"); return; }
            if (await Ask(T("清理失效记录？", "Prune stale records?"), Note(string.Join("\n", stale))))
                await RunGit(() => repo.PruneTrees());
        });
        var merge = Menu(T("冲突", "Conflicts"));
        Entry(merge, T("逐块解决…", "Resolve blocks…"), ResolveBlocks);
        foreach (var (name, key) in new[] {
            (T("保留当前版本", "Use ours"), "ours"), (T("采用传入版本", "Use theirs"), "theirs"),
            (T("标记已在外部解决", "Stage external resolution"), "stage"), (T("删除冲突文件", "Delete conflicted file"), "delete") })
            Entry(merge, name, async () =>
            {
                var change = SelectedFile;
                if (!change.Conflict) throw new InvalidOperationException(T("请选择冲突文件", "Select a conflict"));
                if (await Ask(name, Note(change.Path + "\n" + ConflictHint), name))
                    await RunGit(() => repo!.Resolve(change, key));
            });
        Entry(merge, T("继续当前操作", "Continue operation"), () => Finish(false));
        Entry(merge, T("中止当前操作", "Abort operation"), () => Finish(true));
    }

    private string ConflictHint => operation == "rebase"
        ? T("变基时，当前指目标分支，传入指重放的提交。", "Rebase: ours is the base, theirs is the replayed commit.")
        : T("将更新工作区和暂存区。", "This updates the working tree and index.");

    private async Task Finish(bool abort)
    {
        if (operation is not string op) { Notice.Text = T("没有进行中的操作", "No operation in progress"); return; }
        if (!abort && (await repo!.Status(lifetime.Token)).Changes.Any(c => c.Staged && ActiveProject.IsProtected(c)))
            throw new InvalidOperationException(T("暂存区包含受保护文件", "Index contains protected files"));
        if (await Ask(abort ? T("中止并撤销解决结果？", "Abort and undo resolutions?") : T("继续操作？", "Continue operation?"),
            Note(op + "\n" + repo!.Root))) await RunGit(() => repo.Finish(op, abort));
    }

    private async Task ResolveBlocks()
    {
        var c = SelectedFile;
        var currentRepo = repo!;
        var doc = await currentRepo.ReadConflict(c);
        if (doc == null || doc.Blocks.Count == 0)
        {
            Notice.Text = T("请使用整文件选项或在外部解决。", "Choose a whole-file version or resolve externally.");
            return;
        }

        var dark = IsDark;
        string newline = doc.Source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var modes = new string[doc.Blocks.Count];
        var results = new string[doc.Blocks.Count];
        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            modes[i] = "ours";
            results[i] = doc.Blocks[i].Ours;
        }
        int selectedIdx = 0;
        bool suppressingEdit = false;

        var dialog = CreateWideDialog(out double sheetW, out double sheetH);
        dialog.PrimaryButtonText = T("保存并标记已解决", "Save & Mark Resolved");
        dialog.CloseButtonText = T("取消", "Cancel");
        dialog.DefaultButton = ContentDialogButton.Primary;

        var root = new Grid { Width = sheetW, Height = sheetH, RowSpacing = 10 };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerGrid = new Grid { ColumnSpacing = 8 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.Children.Add(SheetHeader(
            T("冲突解决器", "Conflict Resolver"),
            c.Path + "\n" + ConflictHint,
            "\uE7BA", Windows.UI.Color.FromArgb(255, 0xEF, 0x44, 0x44),
            GitXPalette.CreatePillBadge(T($"{doc.Blocks.Count} 处冲突", $"{doc.Blocks.Count} conflicts"),
                Windows.UI.Color.FromArgb(255, 0xDC, 0x26, 0x26),
                Windows.UI.Color.FromArgb(28, 0xEF, 0x44, 0x44), 10.5)));

        var allOursBtn = new Button { Content = T("全部采用当前", "All Ours"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        var allTheirsBtn = new Button { Content = T("全部采用传入", "All Theirs"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), FontSize = 11.5, Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(allOursBtn, 1);
        Grid.SetColumn(allTheirsBtn, 2);
        headerGrid.Children.Add(allOursBtn);
        headerGrid.Children.Add(allTheirsBtn);
        root.Children.Add(headerGrid);

        var body = new Grid { ColumnSpacing = 12 };
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var blockListCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(10)
        };
        var blockListHost = new StackPanel { Spacing = 4 };
        blockListCard.Child = new ScrollViewer { Content = blockListHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        body.Children.Add(blockListCard);

        var rightCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Padding = new Thickness(12)
        };
        var rightGrid = new Grid { RowSpacing = 10 };
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var compareRow = new Grid { ColumnSpacing = 10 };
        compareRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        compareRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        TextBlock MakePaneText() => new() { FontFamily = GitXPalette.MonoFont, FontSize = 11.5, IsTextSelectionEnabled = true };
        var oursText = MakePaneText();
        var theirsText = MakePaneText();
        var baseText = MakePaneText();
        Border MakeCodeCard(string label, Windows.UI.Color tint, TextBlock content) => new()
        {
            Background = GitXPalette.PillBrush(dark),
            BorderBrush = GitXPalette.GetBrush(Windows.UI.Color.FromArgb(72, tint.R, tint.G, tint.B)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 8, 10, 8),
            Child = new Grid
            {
                RowSpacing = 5,
                RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = new GridLength(1, GridUnitType.Star) } },
                Children =
                {
                    new TextBlock { Text = label, FontSize = 11, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = GitXPalette.GetBrush(tint) },
                }
            }
        };
        var oursCard = MakeCodeCard(T("当前版本 (Ours)", "Ours"), GitXPalette.ChangeColor('A', dark), oursText);
        var oursScroller = new ScrollViewer { Content = oursText, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled };
        Grid.SetRow(oursScroller, 1);
        ((Grid)oursCard.Child).Children.Add(oursScroller);

        var theirsCard = MakeCodeCard(T("传入版本 (Theirs)", "Theirs"), GitXPalette.AccentBrush(dark).Color, theirsText);
        var theirsScroller = new ScrollViewer { Content = theirsText, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled };
        Grid.SetRow(theirsScroller, 1);
        ((Grid)theirsCard.Child).Children.Add(theirsScroller);

        compareRow.Children.Add(oursCard);
        Grid.SetColumn(theirsCard, 1);
        compareRow.Children.Add(theirsCard);
        rightGrid.Children.Add(compareRow);

        var midStack = new StackPanel { Spacing = 6 };
        var baseCard = new Border
        {
            Background = GitXPalette.PillBrush(dark), BorderBrush = GitXPalette.BorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6),
            Visibility = Visibility.Collapsed,
            Child = new StackPanel { Spacing = 2, Children = { new TextBlock { Text = T("共同祖先 (Base)", "Common Base"), FontSize = 10.5, Foreground = GitXPalette.TextSecondary(dark) }, new ScrollViewer { MaxHeight = 72, Content = baseText, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollMode = ScrollMode.Enabled } } }
        };
        var strategyHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        midStack.Children.Add(baseCard);
        midStack.Children.Add(strategyHost);
        Grid.SetRow(midStack, 1);
        rightGrid.Children.Add(midStack);

        var editBox = new TextBox
        {
            Header = T("合并结果（可手动微调）", "Merged Result (editable)"),
            AcceptsReturn = true,
            FontFamily = GitXPalette.MonoFont,
            FontSize = 12,
            CornerRadius = new CornerRadius(9),
            VerticalAlignment = VerticalAlignment.Stretch
        };
        Grid.SetRow(editBox, 2);
        rightGrid.Children.Add(editBox);

        rightCard.Child = rightGrid;
        Grid.SetColumn(rightCard, 1);
        body.Children.Add(rightCard);

        Grid.SetRow(body, 1);
        root.Children.Add(body);
        dialog.Content = root;

        string ModeLabel(string m) => m switch
        {
            "ours" => T("当前", "Ours"),
            "theirs" => T("传入", "Theirs"),
            "both" => T("当前+传入", "Ours+Theirs"),
            "reverse" => T("传入+当前", "Theirs+Ours"),
            _ => T("手动", "Custom")
        };

        void ApplyStrategy(int idx, string mode)
        {
            var b = doc.Blocks[idx];
            modes[idx] = mode;
            if (mode != "edit")
            {
                results[idx] = mode switch
                {
                    "ours" => b.Ours,
                    "theirs" => b.Theirs,
                    "both" => b.Ours + b.Theirs,
                    "reverse" => b.Theirs + b.Ours,
                    _ => results[idx]
                };
            }
        }

        void Render()
        {
            blockListHost.Children.Clear();
            for (int i = 0; i < doc.Blocks.Count; i++)
            {
                int idx = i;
                bool active = idx == selectedIdx;
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock
                {
                    Text = T($"冲突块 #{idx + 1}", $"Block #{idx + 1}"), FontSize = 12,
                    FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                    Foreground = GitXPalette.TextPrimary(dark), VerticalAlignment = VerticalAlignment.Center
                });
                var pill = GitXPalette.CreatePillBadge(ModeLabel(modes[idx]),
                    modes[idx] == "theirs" ? GitXPalette.AccentBrush(dark).Color : GitXPalette.ChangeColor('A', dark),
                    modes[idx] == "theirs" ? GitXPalette.AccentSoftBrush(dark).Color : GitXPalette.ChangeSoftBrush('A', dark).Color, 9.5);
                Grid.SetColumn(pill, 1);
                row.Children.Add(pill);
                var btn = new Button
                {
                    Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 7, 8, 7), CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(active ? 1 : 0),
                    BorderBrush = active ? GitXPalette.AccentBrush(dark) : null,
                    Background = active ? GitXPalette.AccentSoftBrush(dark) : GitXPalette.TransparentBrush
                };
                btn.Click += (_, _) => { selectedIdx = idx; Render(); };
                blockListHost.Children.Add(btn);
            }

            var block = doc.Blocks[selectedIdx];
            oursText.Text = block.Ours;
            theirsText.Text = block.Theirs;
            if (block.Base != null)
            {
                baseText.Text = block.Base;
                baseCard.Visibility = Visibility.Visible;
            }
            else baseCard.Visibility = Visibility.Collapsed;

            strategyHost.Content = SheetSegmentedControl(
                [
                    ("ours", T("当前 (Ours)", "Ours")),
                    ("theirs", T("传入 (Theirs)", "Theirs")),
                    ("both", T("当前 + 传入", "Ours + Theirs")),
                    ("reverse", T("传入 + 当前", "Theirs + Ours")),
                    ("edit", T("手动编辑", "Manual"))
                ],
                modes[selectedIdx],
                next => { ApplyStrategy(selectedIdx, next); Render(); });

            suppressingEdit = true;
            editBox.Text = results[selectedIdx];
            suppressingEdit = false;
        }

        editBox.TextChanged += (_, _) =>
        {
            if (suppressingEdit) return;
            results[selectedIdx] = editBox.Text;
            modes[selectedIdx] = "edit";
        };
        allOursBtn.Click += (_, _) =>
        {
            for (int i = 0; i < doc.Blocks.Count; i++) ApplyStrategy(i, "ours");
            Render();
        };
        allTheirsBtn.Click += (_, _) =>
        {
            for (int i = 0; i < doc.Blocks.Count; i++) ApplyStrategy(i, "theirs");
            Render();
        };

        Render();
        ContentDialogResult outcome;
        try { outcome = await dialog.ShowAsync(); }
        finally
        {
            blockListHost.Children.Clear();
            ScheduleMemoryTrim();
        }
        if (outcome != ContentDialogResult.Primary) return;

        var normalized = results.Select(r => r.ReplaceLineEndings(newline)).ToArray();
        var text = doc.Resolve(normalized);
        await RunGit(() => currentRepo.Resolve(c, "edit", doc, text));
    }

    private async Task NewTree()
    {
        if (repo == null) return;
        var localsTask = repo.Names("local", lifetime.Token);
        var remotesTask = repo.Names("tracking", lifetime.Token);
        var treesTask = repo.Worktrees(lifetime.Token);
        await Task.WhenAll(localsTask, remotesTask, treesTask);
        var locals = localsTask.Result;
        var remotes = remotesTask.Result;
        var trees = treesTask.Result;
        var mainPath = trees.FirstOrDefault(t => t.Main)?.Path ?? repo.Root;
        var cleanMain = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mainPath));
        var occupiedByBranch = trees.Where(t => !t.Stale && !t.Detached && !string.IsNullOrEmpty(t.Branch))
            .GroupBy(t => t.Branch, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Path, StringComparer.OrdinalIgnoreCase);

        var initialCommit = showingHistory && History.SelectedItem is LogItem row ? row.Value.Hash : "";
        var defaultStart = initialCommit.Length > 0 ? initialCommit : "HEAD";

        string mode = "new"; // "new" | "existing" | "detached"
        bool editedPathManually = false;

        var dialog = new ContentDialog
        {
            PrimaryButtonText = T("创建工作树", "Create Worktree"),
            CloseButtonText = T("取消", "Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };
        ConfigureSheetDialog(dialog, 540);

        var root = new StackPanel { Spacing = 12, MinWidth = 500 };
        root.Children.Add(SheetHeader(
            T("新建工作树 (Worktree)", "New Worktree"),
            T("在不切换当前分支的情况下，将分支或提交检出到独立目录", "Check out a branch or commit into a separate directory without switching"),
            "\uE8DA", Windows.UI.Color.FromArgb(255, 0x10, 0xB9, 0x81)));

        var segHost = new Border { HorizontalAlignment = HorizontalAlignment.Stretch };
        root.Children.Add(segHost);

        // Mode controls
        var newBranchBox = new TextBox
        {
            PlaceholderText = T("例如：feat/worktree-ui", "e.g. feat/worktree-ui"),
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            CornerRadius = new CornerRadius(8), FontSize = 12.5
        };
        var startPointBox = new TextBox
        {
            Text = initialCommit,
            PlaceholderText = T("默认基于当前 HEAD", "Defaults to current HEAD"),
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            CornerRadius = new CornerRadius(8), FontSize = 12
        };
        var startPickerMenu = new MenuFlyout();
        void AddStartPick(string label, string value)
        {
            var mi = new MenuFlyoutItem { Text = label };
            mi.Click += (_, _) => startPointBox.Text = value;
            startPickerMenu.Items.Add(mi);
        }
        AddStartPick(T("当前 HEAD", "Current HEAD"), "");
        if (locals.Length > 0)
        {
            startPickerMenu.Items.Add(new MenuFlyoutSeparator());
            foreach (var b in locals.Take(25)) AddStartPick(b, b);
        }
        if (remotes.Length > 0)
        {
            startPickerMenu.Items.Add(new MenuFlyoutSeparator());
            foreach (var r in remotes.Take(20)) AddStartPick(r, r);
        }
        var startPickerBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE70D", FontSize = 11 },
            Padding = new Thickness(9, 6, 9, 6), CornerRadius = new CornerRadius(8),
            Flyout = startPickerMenu
        };
        var startGrid = new Grid { ColumnSpacing = 6 };
        startGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        startGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        startGrid.Children.Add(startPointBox);
        Grid.SetColumn(startPickerBtn, 1);
        startGrid.Children.Add(startPickerBtn);
        var newModePanel = new StackPanel { Spacing = 11 };
        newModePanel.Children.Add(SheetFieldRow(T("新分支名称", "New Branch Name"), newBranchBox));
        newModePanel.Children.Add(SheetFieldRow(T("基于分支或提交（可选）", "Start Point (optional)"), startGrid));

        var existingEntries = locals.Select(b => (Ref: b, IsRemote: false, Label: occupiedByBranch.ContainsKey(b) ? $"{b}  ({T("已占用", "in use")})" : b))
            .Concat(remotes.Select(r => (Ref: r, IsRemote: true, Label: $"[Remote] {r}")))
            .ToArray();
        var existingCombo = Choices("", existingEntries.Select(e => e.Label), 0);
        existingCombo.Header = null;
        var existingModePanel = new StackPanel { Spacing = 11 };
        existingModePanel.Children.Add(SheetFieldRow(T("选择分支", "Select Branch"), existingCombo));

        var detachedBox = new TextBox
        {
            Text = defaultStart,
            PlaceholderText = T("提交 Hash、标签或分支名", "Commit hash, tag or branch"),
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            CornerRadius = new CornerRadius(8), FontSize = 12.5
        };
        var detachedModePanel = new StackPanel { Spacing = 11 };
        detachedModePanel.Children.Add(SheetFieldRow(T("基于提交 / 标签 / 分支", "Commit / Tag / Branch"), detachedBox));

        var modeHost = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };

        var destBox = new TextBox
        {
            PlaceholderText = T("选择或输入工作树完整路径", "Enter or browse destination path"),
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            CornerRadius = new CornerRadius(8), FontSize = 12
        };
        var browseBtn = new Button { Content = T("浏览…", "Browse…"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6) };
        var destGrid = new Grid { ColumnSpacing = 8 };
        destGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        destGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        destGrid.Children.Add(destBox);
        Grid.SetColumn(browseBtn, 1);
        destGrid.Children.Add(browseBtn);

        var openAfterToggle = new ToggleSwitch { IsOn = true };
        var warningBanner = SheetWarningBanner(out var warningText);

        root.Children.Add(SheetCard(
            modeHost,
            SheetFieldRow(T("目标目录", "Destination Directory"), destGrid),
            SheetSwitchRow(
                T("创建后在 GitX 中打开", "Open in GitX After Creating"),
                T("在当前窗口新标签页中立即挂载并打开该工作树", "Attach and open the new worktree as a tab in this window"),
                openAfterToggle)));
        root.Children.Add(warningBanner);
        dialog.Content = root;

        string SuggestedLabel() => mode switch
        {
            "new" => newBranchBox.Text.Trim(),
            "existing" when existingCombo.SelectedIndex >= 0 && existingCombo.SelectedIndex < existingEntries.Length =>
                existingEntries[existingCombo.SelectedIndex].IsRemote
                    ? existingEntries[existingCombo.SelectedIndex].Ref.Split('/').Last()
                    : existingEntries[existingCombo.SelectedIndex].Ref,
            "detached" => detachedBox.Text.Trim() is { Length: >= 8 } h && h.All(Uri.IsHexDigit) ? $"detached-{h[..7]}" : $"detached-{detachedBox.Text.Trim()}",
            _ => ""
        };

        bool updatingDest = false;
        void UpdateSuggestedPath()
        {
            if (editedPathManually) return;
            var label = SuggestedLabel();
            updatingDest = true;
            destBox.Text = string.IsNullOrWhiteSpace(label) ? "" : Repository.SuggestWorktreePath(mainPath, label);
            updatingDest = false;
        }

        string? Validate()
        {
            if (mode == "new")
            {
                var bn = newBranchBox.Text.Trim();
                if (bn.Length == 0) return T("请输入新分支名称", "Please enter a new branch name");
                if (bn.Contains(' ')) return T("分支名称不能包含空格", "Branch name cannot contain spaces");
                if (bn.StartsWith('-')) return T("分支名称不能以 - 开头", "Branch name cannot start with '-'");
                if (locals.Contains(bn, StringComparer.OrdinalIgnoreCase))
                    return T($"本地已存在同名分支「{bn}」", $"Local branch '{bn}' already exists");
            }
            else if (mode == "existing")
            {
                if (existingEntries.Length == 0 || existingCombo.SelectedIndex < 0)
                    return T("当前没有可选分支", "No branch available");
                var entry = existingEntries[existingCombo.SelectedIndex];
                if (!entry.IsRemote && occupiedByBranch.TryGetValue(entry.Ref, out var wtPath))
                    return T($"分支「{entry.Ref}」已被工作树占用（{wtPath}）", $"Branch '{entry.Ref}' is already checked out at {wtPath}");
            }
            else
            {
                if (string.IsNullOrWhiteSpace(detachedBox.Text))
                    return T("请输入提交 Hash、标签或分支名", "Please enter a commit hash, tag or branch");
            }

            var dest = destBox.Text.Trim();
            if (dest.Length == 0) return T("请指定目标工作树目录", "Please specify a destination directory");
            if (!Path.IsPathFullyQualified(dest)) return T("目标目录必须是完整绝对路径", "Destination must be an absolute path");
            string canonical;
            try { canonical = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dest)); }
            catch { return T("目标目录路径格式无效", "Destination path is invalid"); }
            if (string.Equals(canonical, cleanMain, StringComparison.OrdinalIgnoreCase))
                return T("目标路径不能与主仓库目录相同", "Destination cannot match the main repository directory");
            if (trees.Any(t => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(t.Path)), canonical, StringComparison.OrdinalIgnoreCase)))
                return T("目标路径与现有工作树重叠", "Destination overlaps an existing worktree");
            if (File.Exists(canonical))
                return T("目标路径已存在且不是目录", "Destination exists and is not a directory");
            if (Directory.Exists(canonical) && Directory.EnumerateFileSystemEntries(canonical).Any())
                return T("目标目录已存在且不为空", "Destination directory already exists and is not empty");
            return null;
        }

        void RefreshUi()
        {
            segHost.Child = SheetSegmentedControl(
                [("new", T("新建分支", "New Branch")), ("existing", T("已有分支", "Existing Branch")), ("detached", T("游离 HEAD", "Detached HEAD"))],
                mode,
                next => { mode = next; UpdateSuggestedPath(); RefreshUi(); });
            modeHost.Content = mode switch { "existing" => existingModePanel, "detached" => detachedModePanel, _ => newModePanel };
            var err = Validate();
            SetSheetWarning(warningBanner, warningText, err);
            dialog.IsPrimaryButtonEnabled = err == null;
        }

        newBranchBox.TextChanged += (_, _) => { UpdateSuggestedPath(); RefreshUi(); };
        startPointBox.TextChanged += (_, _) => RefreshUi();
        existingCombo.SelectionChanged += (_, _) => { UpdateSuggestedPath(); RefreshUi(); };
        detachedBox.TextChanged += (_, _) => { UpdateSuggestedPath(); RefreshUi(); };
        destBox.TextChanged += (_, _) => { if (!updatingDest) editedPathManually = true; RefreshUi(); };
        browseBtn.Click += async (_, _) =>
        {
            if (await Folder() is not string parent) return;
            var suggested = SuggestedLabel();
            var leaf = string.IsNullOrWhiteSpace(suggested)
                ? $"{Path.GetFileName(cleanMain)}-worktree"
                : Path.GetFileName(Repository.SuggestWorktreePath(mainPath, suggested));
            updatingDest = true;
            destBox.Text = Path.Combine(parent, leaf);
            updatingDest = false;
            editedPathManually = true;
            RefreshUi();
        };

        UpdateSuggestedPath();
        RefreshUi();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var destPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destBox.Text.Trim()));
        string? newBranch = mode == "new" ? newBranchBox.Text.Trim() : null;
        string start = mode switch
        {
            "new" => string.IsNullOrWhiteSpace(startPointBox.Text) ? defaultStart : startPointBox.Text.Trim(),
            "existing" => existingEntries[existingCombo.SelectedIndex].Ref,
            _ => detachedBox.Text.Trim()
        };
        await repo.AddTree(destPath, newBranch, start, mode == "detached");
        if (openAfterToggle.IsOn) await Switch(destPath);
        else
        {
            await Load(repo);
            Notice.Text = T($"已创建工作树：{destPath}", $"Created worktree: {destPath}");
        }
    }

    private async Task ManageTrees()
    {
        var trees = await repo!.Worktrees(lifetime.Token);
        var list = Choices(T("目录", "Directory"), trees.Select(t => $"{(t.Locked ? "🔒 " : "")}{t.Branch}   {t.Path}"));
        var action = Choices(T("操作", "Action"), [T("打开", "Open"), T("锁定", "Lock"), T("解锁", "Unlock"), T("移动", "Move"), T("移除", "Remove")]);
        if (!await Ask(T("管理工作树", "Manage worktrees"), Form(list, action))) return;
        var tree = trees[list.SelectedIndex];
        if (action.SelectedIndex == 0) { await Switch(tree.Path); return; }
        string[] keys = ["", "lock", "unlock", "move", "remove"];
        string? target = null;
        if (action.SelectedIndex == 3)
        {
            var moveDialog = new ContentDialog
            {
                PrimaryButtonText = T("移动工作树", "Move Worktree"),
                CloseButtonText = T("取消", "Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };
            ConfigureSheetDialog(moveDialog, 520);
            var destBox = new TextBox
            {
                Text = tree.Path,
                FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                CornerRadius = new CornerRadius(8), FontSize = 12
            };
            var browse = new Button { Content = T("浏览…", "Browse…"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6) };
            browse.Click += async (_, _) =>
            {
                if (await Folder() is string folder)
                    destBox.Text = Path.Combine(folder, Path.GetFileName(tree.Path));
            };
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(destBox);
            Grid.SetColumn(browse, 1);
            row.Children.Add(browse);

            var warn = SheetWarningBanner(out var warnText);
            void CheckMove()
            {
                var p = destBox.Text.Trim();
                string? err = p.Length == 0 ? T("请填写目标路径", "Enter a destination path")
                    : !Path.IsPathFullyQualified(p) ? T("请填写完整绝对路径", "Use an absolute path")
                    : string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(tree.Path)), StringComparison.OrdinalIgnoreCase)
                        ? T("目标路径与当前路径相同", "Destination matches current path")
                        : Directory.Exists(p) || File.Exists(p) ? T("目标路径已存在", "Destination already exists") : null;
                SetSheetWarning(warn, warnText, err);
                moveDialog.IsPrimaryButtonEnabled = err == null;
            }
            destBox.TextChanged += (_, _) => CheckMove();
            var content = new StackPanel { Spacing = 12, MinWidth = 480 };
            content.Children.Add(SheetHeader(T("移动工作树", "Move Worktree"), tree.Branch, "\uE8B7", Windows.UI.Color.FromArgb(255, 0x3B, 0x82, 0xF6)));
            content.Children.Add(SheetCard(SheetFieldRow(T("当前路径", "Current Path"), Note(tree.Path)), SheetFieldRow(T("新目标路径", "New Destination Path"), row)));
            content.Children.Add(warn);
            moveDialog.Content = content;
            CheckMove();
            if (await moveDialog.ShowAsync() != ContentDialogResult.Primary) return;
            target = destBox.Text.Trim();
        }
        if (action.SelectedIndex == 4 && !await Ask(T("确认移除整个工作树目录？", "Remove the worktree directory?"), Note(tree.Path))) return;
        await RunGit(() => repo.ManageTree(tree, keys[action.SelectedIndex], target));
    }
}
