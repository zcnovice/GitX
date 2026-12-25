using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Input;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private readonly HashSet<string> collapsedBranchSections = new(StringComparer.OrdinalIgnoreCase) { "remotes", "tags" };

    private async Task ActivateRemote(string label)
    {
        var current = repo!;
        var catalog = await current.Branches(lifetime.Token);
        var source = catalog.Tracking.FirstOrDefault(b => b.Label == label);
        if (source == null) throw new InvalidOperationException(T("分支已失效，请刷新。", "Branch unavailable. Refresh and retry."));
        var local = catalog.AutomaticLocal(source);
        if (local == null) await NewBranchDialog(remoteLabel: label);
        else if (local.Current) Notice.Text = T($"已在跟踪分支 {local.Name}", $"Already on {local.Name}");
        else await ActivateLocal(local.Name);
    }

    private async Task ActivateLocal(string name)
    {
        var current = repo!;
        var trees = await current.Worktrees(lifetime.Token);
        var occupied = trees.FirstOrDefault(t => t.Occupies(name));
        if (occupied != null) await Switch(occupied.Path);
        else await RunGit(() => current.Action("switch", name));
    }

    private void PopulateRemoteMenu(MenuFlyout menu, string label)
    {
        Entry(menu, T("切换或跟踪", "Switch or track"), () => ActivateRemote(label));
        Entry(menu, T("基于远程分支新建并跟踪…", "New tracking branch…"), () => NewBranchDialog(remoteLabel: label));
        Entry(menu, T("检出远程分支（分离 HEAD）", "Checkout remote (detached HEAD)"),
            () => RunGit(() => repo!.Action("detach", label)));
        Entry(menu, T("与当前分支对比", "Compare with current"), () =>
            ShowCompareResult(new CompareEndpoint("branch", snapshot?.Branch ?? "HEAD", snapshot?.Branch ?? "HEAD"),
                new CompareEndpoint("remote", label, label), true));
    }

    private async Task RenderBranchDrawer()
    {
        BranchDrawerHost.Children.Clear();
        var currentRepo = repo;
        if (currentRepo == null || !branchDrawerVisible) return;
        var dark = IsDark;
        string[] locals = [], remotes = [], tags = [], stashes = [];
        Worktree[] trees = [];
        try
        {
            var catalog = await currentRepo.Branches(lifetime.Token);
            locals = catalog.Local.Select(b => b.Name).ToArray();
            remotes = catalog.Tracking.Select(b => b.Label).ToArray();
            tags = await currentRepo.Names("tag", lifetime.Token);
            stashes = await currentRepo.Names("stash", lifetime.Token);
            trees = await currentRepo.Worktrees(lifetime.Token);
        }
        catch { return; }
        if (repo != currentRepo || !branchDrawerVisible) return;

        void Section(string key, string title, string glyph, Color tint, int count, Action<StackPanel> populate, Func<Task>? plusAction = null)
        {
            bool collapsed = collapsedBranchSections.Contains(key);
            var chevron = new FontIcon
            {
                Glyph = collapsed ? "\uE76C" : "\uE70D", FontSize = 9,
                Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center
            };
            var icon = new FontIcon
            {
                Glyph = glyph, FontSize = 11.5,
                Foreground = GitXPalette.GetBrush(tint), VerticalAlignment = VerticalAlignment.Center
            };
            var headRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            headRow.Children.Add(chevron);
            headRow.Children.Add(icon);
            headRow.Children.Add(new TextBlock
            {
                Text = title, FontSize = 11.5,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = GitXPalette.TextPrimary(dark), VerticalAlignment = VerticalAlignment.Center
            });
            headRow.Children.Add(new Border
            {
                Background = GitXPalette.PillBrush(dark), CornerRadius = new CornerRadius(7),
                Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = count.ToString(), FontSize = 10, Foreground = GitXPalette.TextSecondary(dark) }
            });

            var itemsPanel = new StackPanel
            {
                Spacing = 2,
                Margin = new Thickness(4, 2, 0, 4),
                Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible
            };
            if (!collapsed) populate(itemsPanel);

            var toggleBtn = new Button
            {
                Content = headRow, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(4, 4, 4, 4), CornerRadius = new CornerRadius(7),
                Background = GitXPalette.TransparentBrush, BorderThickness = new Thickness(0)
            };
            toggleBtn.Click += (_, _) =>
            {
                if (!collapsedBranchSections.Add(key)) collapsedBranchSections.Remove(key);
                bool nowCollapsed = collapsedBranchSections.Contains(key);
                if (nowCollapsed)
                {
                    itemsPanel.Visibility = Visibility.Collapsed;
                    itemsPanel.Children.Clear();
                    ScheduleMemoryTrim();
                }
                else
                {
                    if (itemsPanel.Children.Count == 0) populate(itemsPanel);
                    itemsPanel.Visibility = Visibility.Visible;
                }
                chevron.Glyph = nowCollapsed ? "\uE76C" : "\uE70D";
            };

            var head = new Grid { ColumnSpacing = 4 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(toggleBtn);
            if (plusAction != null)
            {
                var plus = new Button
                {
                    Content = "+", Padding = new Thickness(6, 0, 6, 1), FontSize = 12,
                    Background = GitXPalette.PillBrush(dark), BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center
                };
                plus.Click += async (_, _) => await Execute(plusAction);
                Grid.SetColumn(plus, 1);
                head.Children.Add(plus);
            }
            BranchDrawerHost.Children.Add(head);
            BranchDrawerHost.Children.Add(itemsPanel);
        }

        Button DrawerItem(string text, bool active, Func<Task> action, Color? dot = null, Action<MenuFlyout>? buildMenu = null, bool doubleTap = false)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            if (dot != null)
                row.Children.Add(new Border
                {
                    Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
                    Background = GitXPalette.GetBrush(dot.Value), VerticalAlignment = VerticalAlignment.Center
                });
            row.Children.Add(new TextBlock
            {
                Text = text, FontSize = 12,
                FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = active ? GitXPalette.ChangeBrush('A', dark) : GitXPalette.TextPrimary(dark),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var btn = new Button
            {
                Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(7),
                BorderThickness = new Thickness(0),
                Background = active ? GitXPalette.ChangeSoftBrush('A', dark) : GitXPalette.TransparentBrush,
                ContextFlyout = buildMenu != null ? LazyMenu(buildMenu) : null
            };
            if (doubleTap)
            {
                btn.IsDoubleTapEnabled = true;
                btn.AddHandler(UIElement.DoubleTappedEvent, new DoubleTappedEventHandler(async (_, e) =>
                {
                    e.Handled = true;
                    await Execute(action);
                }), true);
                btn.KeyDown += async (_, e) =>
                {
                    if (e.Key != Windows.System.VirtualKey.Enter) return;
                    e.Handled = true;
                    await Execute(action);
                };
                ToolTipService.SetToolTip(btn, T($"双击切换或跟踪 {text}", $"Double-click to switch or track {text}"));
            }
            else btn.Click += async (_, _) => await Execute(action);
            return btn;
        }

        Section("local", T("本地分支", "Local"), "\uE8B7", GitXPalette.ChangeColor('A', dark), locals.Length, panel =>
        {
            foreach (var b in locals.Take(200))
            {
                bool current = snapshot?.Branch == b;
                var name = b;
                panel.Children.Add(DrawerItem(name, current, () =>
                    current ? Task.CompletedTask : ActivateLocal(name),
                    current ? GitXPalette.ChangeColor('A', dark) : null, m =>
                    {
                        if (!current)
                        {
                            Entry(m, T("切换到此分支", "Switch to branch"), () => ActivateLocal(name));
                            Entry(m, T("合并到当前分支", "Merge into current"), () => RunGit(() => currentRepo.Action("merge", name)));
                        }
                        Entry(m, T("与当前分支对比", "Compare with current"), () =>
                            ShowCompareResult(new CompareEndpoint("branch", snapshot?.Branch ?? "HEAD", snapshot?.Branch ?? "HEAD"),
                                new CompareEndpoint("branch", name, name), true));
                        if (!current)
                        {
                            m.Items.Add(new MenuFlyoutSeparator());
                            Entry(m, T("删除已合并分支", "Delete merged branch"), () => RunGit(() => currentRepo.Action("delete", name)));
                        }
                    }));
            }
        }, () => CreateRef(T("新建分支", "New branch"), "create"));

        Section("worktrees", T("工作树", "Worktrees"), "\uE8DA", GitXPalette.AccentBrush(dark).Color, trees.Length, panel =>
        {
            foreach (var t in trees)
            {
                bool current = string.Equals(t.Path, currentRepo.Root, StringComparison.OrdinalIgnoreCase);
                var label = (t.Locked ? "🔒 " : "") + t.Branch;
                var tree = t;
                panel.Children.Add(DrawerItem(label, current, () => Switch(tree.Path),
                    GitXPalette.AccentBrush(dark).Color, m =>
                    {
                        if (!current) Entry(m, T("打开工作树", "Open worktree"), () => Switch(tree.Path));
                        Entry(m, T("在资源管理器中打开", "Show in Explorer"), () => { OpenInExplorer(tree.Path, false); return Task.CompletedTask; });
                        AddExternalAppMenuItems(m, tree.Path);
                        if (!tree.Main)
                        {
                            Entry(m, tree.Locked ? T("解锁工作树", "Unlock") : T("锁定工作树", "Lock"),
                                () => RunGit(() => currentRepo.ManageTree(tree, tree.Locked ? "unlock" : "lock")));
                            m.Items.Add(new MenuFlyoutSeparator());
                            Entry(m, T("移除工作树", "Remove"), async () =>
                            {
                                if (await Ask(T("确认移除整个工作树目录？", "Remove the worktree directory?"), Note(tree.Path)))
                                    await RunGit(() => currentRepo.ManageTree(tree, "remove"));
                            });
                        }
                    }));
            }
        }, NewTree);

        Section("stashes", T("已贮藏", "Stashes"), "\uE7B8", Color.FromArgb(255, 0x8A, 0x63, 0xF2), stashes.Length, panel =>
        {
            if (stashes.Length == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = T("暂无贮藏", "No stashes"), FontSize = 11,
                    Foreground = GitXPalette.TextSecondary(dark), Margin = new Thickness(8, 0, 0, 2)
                });
                return;
            }
            foreach (var s in stashes.Take(200))
            {
                var stash = s;
                panel.Children.Add(DrawerItem(stash, false, () => RunGit(() => currentRepo.Action("apply", stash)), null, m =>
                {
                    Entry(m, T("应用贮藏 (Apply)", "Apply"), () => RunGit(() => currentRepo.Action("apply", stash)));
                    Entry(m, T("弹出贮藏 (Pop)", "Pop"), () => RunGit(() => currentRepo.Action("pop", stash)));
                    m.Items.Add(new MenuFlyoutSeparator());
                    Entry(m, T("丢弃贮藏 (Drop)", "Drop"), () => RunGit(() => currentRepo.Action("drop", stash)));
                }));
            }
        }, () => CreateRef(T("贮藏全部（含未跟踪）", "Stash all including untracked"), "stash"));

        Section("remotes", T("远程分支", "Remotes"), "\uE753", Color.FromArgb(255, 0x06, 0xB6, 0xD4), remotes.Length, panel =>
        {
            foreach (var r in remotes.Take(200))
            {
                var remoteRef = r;
                panel.Children.Add(DrawerItem(remoteRef, false, () => ActivateRemote(remoteRef), null,
                    m => PopulateRemoteMenu(m, remoteRef), doubleTap: true));
            }
        });

        Section("tags", T("标签", "Tags"), "\uE8EC", Color.FromArgb(255, 0xF5, 0x9E, 0x0B), tags.Length, panel =>
        {
            if (tags.Length == 0)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = T("暂无标签", "No tags"), FontSize = 11,
                    Foreground = GitXPalette.TextSecondary(dark), Margin = new Thickness(8, 0, 0, 2)
                });
                return;
            }
            foreach (var tag in tags.Take(200))
            {
                var tagName = tag;
                panel.Children.Add(DrawerItem(tagName, false, () => OpenComparePicker(), null, m =>
                {
                    Entry(m, T("推送至 origin", "Push to origin"), () => RunGit(() => currentRepo.Action("publish", tagName)));
                    Entry(m, T("与当前工作区对比", "Compare vs working tree"), () =>
                        ShowCompareResult(new CompareEndpoint("tag", tagName, tagName),
                            CompareEndpoint.WorkingTree(T("当前工作区", "Working tree")), false));
                    m.Items.Add(new MenuFlyoutSeparator());
                    Entry(m, T("删除本地标签", "Delete local tag"), () => RunGit(() => currentRepo.Action("untag", tagName)));
                }));
            }
        }, () => CreateRef(T("新建标签", "New tag"), "tag"));
    }

    private async Task RenderBranchesView()
    {
        BranchesHost.Children.Clear();
        if (repo == null) return;
        var dark = IsDark;
        var catalog = await repo.Branches(lifetime.Token);
        var locals = catalog.Local;
        var remotes = catalog.Tracking;
        var tags = await repo.Names("tag", lifetime.Token);
        var stashes = await repo.Names("stash", lifetime.Token);
        var trees = await repo.Worktrees(lifetime.Token);

        var topBar = new Grid { ColumnSpacing = 8 };
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var segBorder = new Border { Background = GitXPalette.PillBrush(dark), CornerRadius = new CornerRadius(10), Padding = new Thickness(3) };
        var seg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        void AddSeg(string key, string label)
        {
            bool active = branchSubTab == key;
            var b = new Button
            {
                Content = label, CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 5, 12, 5),
                FontSize = 12, BorderThickness = new Thickness(0),
                Background = active ? GitXPalette.CardBrush(dark) : GitXPalette.TransparentBrush,
                Foreground = active ? GitXPalette.TextPrimary(dark) : GitXPalette.TextSecondary(dark)
            };
            b.Click += async (_, _) => { branchSubTab = key; await Execute(RenderBranchesView); };
            seg.Children.Add(b);
        }
        AddSeg("local", T($"分支 ({locals.Length})", $"Branches ({locals.Length})"));
        AddSeg("stash", T($"贮藏 ({stashes.Length})", $"Stashes ({stashes.Length})"));
        AddSeg("tag", T($"标签 ({tags.Length})", $"Tags ({tags.Length})"));
        AddSeg("worktree", T($"工作树 ({trees.Length})", $"Worktrees ({trees.Length})"));
        AddSeg("remote", T($"远端 ({remotes.Length})", $"Remotes ({remotes.Length})"));
        segBorder.Child = seg;
        topBar.Children.Add(segBorder);

        var rightActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        var compareBtn = new Button { Content = T("对比分支", "Compare"), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 10, 5), FontSize = 12 };
        compareBtn.Click += async (_, _) => await Execute(OpenComparePicker);
        var createBtn = new Button
        {
            Content = branchSubTab == "stash" ? T("+ 新建贮藏", "+ New stash")
                : branchSubTab == "tag" ? T("+ 新建标签", "+ New tag")
                : branchSubTab == "worktree" ? T("+ 新建工作树", "+ New worktree")
                : T("+ 新建分支", "+ New branch"),
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
            CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 5, 12, 5), FontSize = 12
        };
        createBtn.Click += async (_, _) => await Execute(() => branchSubTab switch
        {
            "stash" => CreateRef(T("贮藏全部（含未跟踪）", "Stash all"), "stash"),
            "tag" => CreateRef(T("新建标签", "New tag"), "tag"),
            "worktree" => NewTree(),
            _ => CreateRef(T("新建分支", "New branch"), "create")
        });
        rightActions.Children.Add(compareBtn);
        rightActions.Children.Add(createBtn);
        Grid.SetColumn(rightActions, 2);
        topBar.Children.Add(rightActions);
        BranchesHost.Children.Add(topBar);

        var card = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(14)
        };
        AttachCardShadow(card, 14f);
        var listPanel = new StackPanel { Spacing = 8 };

        StackPanel AddRow(string title, string subtitle, string? badge, params (string Label, Func<Task> Action, bool Danger)[] actions)
        {
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(12, 10, 12, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var info = new StackPanel { Spacing = 2 };
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            titleRow.Children.Add(new TextBlock { Text = title, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = GitXPalette.TextPrimary(dark) });
            if (badge != null)
                titleRow.Children.Add(GitXPalette.CreatePillBadge(badge, GitXPalette.ChangeColor('A', dark), GitXPalette.ChangeSoftBrush('A', dark).Color, 10.5));
            info.Children.Add(titleRow);
            if (subtitle.Length > 0)
                info.Children.Add(new TextBlock { Text = subtitle, FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark), TextTrimming = TextTrimming.CharacterEllipsis });
            row.Children.Add(info);

            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            foreach (var (lbl, act, danger) in actions)
            {
                var b = new Button
                {
                    Content = lbl, CornerRadius = new CornerRadius(7), Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5,
                    Foreground = danger ? GitXPalette.GetBrush(Color.FromArgb(255, 0xEF, 0x44, 0x44)) : GitXPalette.TextPrimary(dark),
                    Background = danger ? GitXPalette.ChangeSoftBrush('U', dark) : GitXPalette.PillBrush(dark),
                    BorderThickness = new Thickness(0)
                };
                b.Click += async (_, _) => await Execute(act);
                btns.Children.Add(b);
            }
            Grid.SetColumn(btns, 1);
            row.Children.Add(btns);

            listPanel.Children.Add(new Border
            {
                Background = GitXPalette.PillBrush(dark), CornerRadius = new CornerRadius(10),
                Child = row
            });
            return info;
        }

        switch (branchSubTab)
        {
            case "local":
                foreach (var local in locals)
                {
                    var b = local.Name;
                    var upstream = local.UpstreamLabel;
                    var subtitle = upstream == null ? T("未设置上游", "No upstream") : $"↑ {upstream}";
                    if (local.Current)
                        AddRow(b, subtitle, T("当前", "Current"));
                    else
                        AddRow(b, subtitle, null,
                            (trees.Any(t => t.Occupies(b)) ? T("前往工作树", "Open worktree") : T("切换", "Switch"), () => ActivateLocal(b), false),
                            (T("合并到当前", "Merge"), () => RunGit(() => repo.Action("merge", b)), false),
                            (T("删除", "Delete"), () => RunGit(() => repo.Action("delete", b)), true));
                }
                break;
            case "stash":
                if (stashes.Length == 0)
                    listPanel.Children.Add(new TextBlock { Text = T("暂无贮藏记录", "No stashes"), Foreground = GitXPalette.TextSecondary(dark), Margin = new Thickness(8) });
                foreach (var s in stashes)
                    AddRow(s.Split(' ')[0], s, null,
                        (T("应用", "Apply"), () => RunGit(() => repo.Action("apply", s)), false),
                        (T("弹出", "Pop"), () => RunGit(() => repo.Action("pop", s)), false),
                        (T("丢弃", "Drop"), () => RunGit(() => repo.Action("drop", s)), true));
                break;
            case "tag":
                if (tags.Length == 0)
                    listPanel.Children.Add(new TextBlock { Text = T("暂无标签", "No tags"), Foreground = GitXPalette.TextSecondary(dark), Margin = new Thickness(8) });
                foreach (var t in tags)
                    AddRow(t, T("Git 标签", "Tag"), null,
                        (T("推送至 origin", "Push"), () => RunGit(() => repo.Action("publish", t)), false),
                        (T("删除", "Delete"), () => RunGit(() => repo.Action("untag", t)), true));
                break;
            case "worktree":
                foreach (var w in trees)
                {
                    var isCurrent = string.Equals(w.Path, repo.Root, StringComparison.OrdinalIgnoreCase);
                    var acts = new List<(string, Func<Task>, bool)>();
                    if (!isCurrent) acts.Add((T("打开", "Open"), () => Switch(w.Path), false));
                    if (!w.Main)
                    {
                        acts.Add((w.Locked ? T("解锁", "Unlock") : T("锁定", "Lock"),
                            () => RunGit(() => repo.ManageTree(w, w.Locked ? "unlock" : "lock")), false));
                        acts.Add((T("移除", "Remove"), async () =>
                        {
                            if (await Ask(T("确认移除工作树目录？", "Remove worktree directory?"), Note(w.Path)))
                                await RunGit(() => repo.ManageTree(w, "remove"));
                        }, true));
                    }
                    AddRow(w.Branch, w.Path, w.Main ? T("主工作树", "Main") : w.Locked ? T("已锁定", "Locked") : null, acts.ToArray());
                }
                break;
            case "remote":
                if (remotes.Length == 0)
                    listPanel.Children.Add(new TextBlock { Text = T("暂无远程分支", "No remote branches"), Foreground = GitXPalette.TextSecondary(dark), Margin = new Thickness(8) });
                foreach (var r in remotes)
                {
                    var info = AddRow(r.Label, $"{r.Hash[..8]}  {r.Subject}", null,
                        (T("切换或跟踪", "Switch or track"), () => ActivateRemote(r.Label), false));
                    info.Background = GitXPalette.TransparentBrush;
                    info.ContextFlyout = LazyMenu(m => PopulateRemoteMenu(m, r.Label));
                    info.DoubleTapped += async (_, _) => await Execute(() => ActivateRemote(r.Label));
                }
                break;
        }
        card.Child = listPanel;
        BranchesHost.Children.Add(card);
    }
}
