using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private readonly Dictionary<string, RepoSummary> repoSummaries = new(StringComparer.OrdinalIgnoreCase);
    private Activity? dashboardStats;
    private bool refreshingDashboard;
    private string dashboardQuery = "";
    private string dashboardFilter = "all"; // "all" | "dirty" | "ahead" | "missing"

    private void SidebarFilterChanged(object sender, TextChangedEventArgs args) => RenderSidebar();

    private void SidebarRefreshClicked(object sender, RoutedEventArgs args) =>
        _ = Execute(() => RefreshDashboardDataAsync(true));

    private List<string> AllGroupNames() => State.Groups
        .Concat(State.Projects.Select(p => p.Group).Where(g => g.Length > 0))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(g => g, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private async Task CreateGroupDialog(Project? assignTo = null)
    {
        var box = new TextBox { Header = T("分组名称", "Group name"), PlaceholderText = T("例如：公司项目、小工具、开源", "e.g. Work, Tools, OSS") };
        if (!await Ask(T("新建分组", "New group"), Form(box), T("创建", "Create"))) return;
        var name = box.Text.Trim();
        if (name.Length == 0) return;
        State.AddGroup(name);
        if (assignTo != null) assignTo.Group = name;
        Save();
        RenderSidebar();
        if (topMode == "dashboard") RenderDashboard();
    }

    private async Task RenameGroupDialog(string oldName)
    {
        var box = new TextBox { Header = T("新分组名称", "New group name"), Text = oldName };
        if (!await Ask(T("重命名分组", "Rename group"), Form(box), T("保存", "Save"))) return;
        var to = box.Text.Trim();
        if (to.Length == 0) return;
        State.RenameGroup(oldName, to);
        Save();
        RenderSidebar();
        if (topMode == "dashboard") RenderDashboard();
    }

    private async Task RefreshSingleSummaryAsync(string root)
    {
        var summary = await Repository.QuickSummary(root, lifetime.Token);
        repoSummaries[root] = summary;
        RenderSidebar();
        if (topMode == "dashboard") RenderDashboard();
    }

    private static HashSet<string> DuplicateProjectNames() => State.Projects
        .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
        .Where(g => g.Count() > 1)
        .Select(g => g.Key)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string ParentFolderName(string root)
    {
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root));
        return string.IsNullOrEmpty(parent) ? "" : Path.GetFileName(parent);
    }

    private async Task RefreshDashboardDataAsync(bool force = false)
    {
        if (refreshingDashboard && !force) return;
        refreshingDashboard = true;
        try
        {
            var roots = State.Projects.Select(p => p.Root).ToArray();
            using var gate = new SemaphoreSlim(4);
            var tasks = roots.Select(async root =>
            {
                await gate.WaitAsync(lifetime.Token);
                try
                {
                    var s = await Repository.QuickSummary(root, lifetime.Token);
                    repoSummaries[root] = s;
                }
                finally { gate.Release(); }
            }).ToArray();
            await Task.WhenAll(tasks);
            RenderSidebar();
            if (topMode == "dashboard") RenderDashboard();

            if (roots.Length > 0)
                dashboardStats = await Repository.Statistics(roots, lifetime.Token, includeFiles: false);
            else
                dashboardStats = new Activity();
            if (topMode == "dashboard") RenderDashboard();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        finally { refreshingDashboard = false; }
    }

    private static string FormatRelativeCompact(long timestamp)
    {
        if (timestamp is < -62135596800 or > 253402300799 or 0) return "";
        var dt = DateTimeOffset.FromUnixTimeSeconds(timestamp).ToLocalTime();
        var span = DateTimeOffset.Now - dt;
        if (span.TotalMinutes < 1) return T("刚刚", "now");
        if (span.TotalHours < 1) return T($"{(int)span.TotalMinutes}分钟前", $"{(int)span.TotalMinutes}m ago");
        if (span.TotalDays < 1) return T($"{(int)span.TotalHours}小时前", $"{(int)span.TotalHours}h ago");
        if (span.TotalDays < 30) return T($"{(int)span.TotalDays}天前", $"{(int)span.TotalDays}d ago");
        if (span.TotalDays < 365) return T($"{(int)(span.TotalDays / 30)}个月前", $"{(int)(span.TotalDays / 30)}mo ago");
        return dt.ToString("yyyy-MM-dd");
    }

    private void RenderSidebar()
    {
        SidebarGroups.Children.Clear();
        OverviewCountText.Text = State.Projects.Count.ToString();
        var dark = IsDark;
        var duplicateNames = DuplicateProjectNames();
        var q = SidebarFilter.Text.Trim();
        var filtered = State.Projects
            .Where(p => q.Length == 0 || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || p.Group.Contains(q, StringComparison.OrdinalIgnoreCase)
                || p.Root.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        void AddSection(string key, string title, IEnumerable<Project> projects, bool isUserGroup, bool showWhenEmpty)
        {
            var list = projects.ToArray();
            if (list.Length == 0 && !showWhenEmpty) return;
            bool collapsed = q.Length == 0 && State.CollapsedGroups.Contains(key);

            var headerGrid = new Grid { ColumnSpacing = 6 };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.Children.Add(new FontIcon
            {
                Glyph = collapsed ? "\uE76C" : "\uE70D", FontSize = 9,
                Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center
            });
            var folderIcon = new FontIcon
            {
                Glyph = "\uE8B7", FontSize = 12,
                Foreground = isUserGroup ? GitXPalette.AccentBrush(dark) : GitXPalette.TextSecondary(dark),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(folderIcon, 1);
            headerGrid.Children.Add(folderIcon);
            var titleText = new TextBlock
            {
                Text = title, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = GitXPalette.TextPrimary(dark), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(titleText, 2);
            headerGrid.Children.Add(titleText);
            var countPill = new Border
            {
                Background = GitXPalette.PillBrush(dark), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 1, 6, 1), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = list.Length.ToString(), FontSize = 10, Foreground = GitXPalette.TextSecondary(dark) }
            };
            Grid.SetColumn(countPill, 3);
            headerGrid.Children.Add(countPill);

            var headerBtn = new Button
            {
                Content = headerGrid, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(6, 5, 6, 5), CornerRadius = new CornerRadius(8),
                Background = GitXPalette.TransparentBrush, BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 4, 0, 0)
            };
            headerBtn.Click += (_, _) =>
            {
                if (!State.CollapsedGroups.Add(key)) State.CollapsedGroups.Remove(key);
                Save();
                RenderSidebar();
            };
            if (isUserGroup)
            {
                headerBtn.ContextFlyout = LazyMenu(gMenu =>
                {
                    Entry(gMenu, T("打开仓库到此分组…", "Add repository to group…"), async () =>
                    {
                        if (await Folder() is string f)
                        {
                            var proj = State.Remember(f);
                            proj.Group = key;
                            Save();
                            await Switch(f);
                        }
                    });
                    Entry(gMenu, T("重命名分组…", "Rename group…"), () => RenameGroupDialog(key));
                    gMenu.Items.Add(new MenuFlyoutSeparator());
                    Entry(gMenu, T("删除分组", "Delete group"), async () =>
                    {
                        if (!await Ask(T("删除分组？", "Delete group?"),
                            Note(T($"删除「{key}」后，组内仓库会回到未分组，不会删除本地文件。", $"Removing '{key}' moves its repositories to Ungrouped.")))) return;
                        State.DeleteGroup(key);
                        Save();
                        RenderSidebar();
                        if (topMode == "dashboard") RenderDashboard();
                    });
                });
            }
            SidebarGroups.Children.Add(headerBtn);
            if (collapsed) return;

            foreach (var p in list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            {
                repoSummaries.TryGetValue(p.Root, out var summary);
                bool active = topMode == "workspace" && repo != null
                    && string.Equals(p.Root, repo.Root, StringComparison.OrdinalIgnoreCase);
                var row = new Grid { ColumnSpacing = 9 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(GitXPalette.CreateRepoAvatar(p.Name, 24));
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock
                {
                    Text = p.Name, FontSize = 12.5,
                    FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                    Foreground = GitXPalette.TextPrimary(dark), TextTrimming = TextTrimming.CharacterEllipsis
                });
                var sub = summary == null ? "…" : (!summary.Available ? T("路径失效", "Missing") : summary.Branch);
                if (duplicateNames.Contains(p.Name) && ParentFolderName(p.Root) is { Length: > 0 } parent)
                    sub = $"{parent} · {sub}";
                text.Children.Add(new TextBlock
                {
                    Text = sub, FontSize = 10.5,
                    Foreground = summary is { Available: false } ? GitXPalette.ChangeBrush('U', dark) : GitXPalette.TextSecondary(dark),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(text, 1);
                row.Children.Add(text);
                if (summary != null && summary.Available && (summary.DirtyCount > 0 || summary.ConflictCount > 0))
                {
                    var badgeCount = summary.ConflictCount > 0 ? summary.ConflictCount : summary.DirtyCount;
                    var badgeBg = summary.ConflictCount > 0
                        ? Color.FromArgb(255, 0xEF, 0x44, 0x44)
                        : Color.FromArgb(255, 0xF0, 0x6A, 0x4E);
                    var badge = new Border
                    {
                        Background = GitXPalette.GetBrush(badgeBg),
                        CornerRadius = new CornerRadius(9),
                        MinWidth = 18, Height = 18,
                        Padding = new Thickness(5, 0, 5, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = badgeCount.ToString(), FontSize = 10,
                            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                            Foreground = GitXPalette.WhiteBrush,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    Grid.SetColumn(badge, 2);
                    row.Children.Add(badge);
                }

                var btn = new Button
                {
                    Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 5, 8, 5),
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(active ? 1 : 0),
                    BorderBrush = active ? GitXPalette.CardBorderBrush(dark) : null,
                    Background = active ? GitXPalette.CardBrush(dark) : GitXPalette.TransparentBrush
                };
                ToolTipService.SetToolTip(btn, p.Root);
                btn.Click += async (_, _) => await Execute(() => Switch(p.Root));
                btn.ContextFlyout = LazyMenu(menu => AddProjectMenuItems(menu, p));
                SidebarGroups.Children.Add(btn);
            }
        }

        if (filtered.Length == 0 && State.Groups.Count == 0)
        {
            SidebarGroups.Children.Add(new TextBlock
            {
                Text = q.Length > 0 ? T("无匹配仓库", "No matches") : T("点击下方「+ 添加」打开仓库或新建分组", "Click + Add below or right-click to create a group"),
                FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 12, 6, 0)
            });
            return;
        }

        AddSection("__pinned__", T("已置顶", "Pinned"), filtered.Where(x => x.Pinned), false, false);
        foreach (var g in AllGroupNames())
        {
            var members = filtered.Where(x => !x.Pinned && string.Equals(x.Group, g, StringComparison.OrdinalIgnoreCase));
            AddSection(g, g, members, true, q.Length == 0);
        }
        AddSection("__ungrouped__", T("未分组", "Ungrouped"), filtered.Where(x => !x.Pinned && x.Group.Length == 0), false, false);
    }

    private void RenderDashboard()
    {
        DashboardHost.Children.Clear();
        var dark = IsDark;

        int totalRepos = State.Projects.Count;
        int dirtyRepos = State.Projects.Count(p => repoSummaries.TryGetValue(p.Root, out var s) && s.Available && s.DirtyCount > 0);
        int aheadRepos = State.Projects.Count(p => repoSummaries.TryGetValue(p.Root, out var s) && s.Available && s.Ahead > 0);
        int missingRepos = State.Projects.Count(p => repoSummaries.TryGetValue(p.Root, out var s) && !s.Available);
        int todayCommits = dashboardStats?.Days.GetValueOrDefault(dashboardStats.Today) ?? 0;
        var streak = dashboardStats?.Streaks() ?? (Current: 0, Longest: 0);
        int yearCommits = dashboardStats?.Days.Values.Sum() ?? 0;
        int activeDays = dashboardStats?.Days.Count(d => d.Value > 0) ?? 0;

        // 1. Hero card
        var hero = new Border
        {
            Background = GitXPalette.HeroGradient(false),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(22, 18, 22, 18)
        };
        AttachCardShadow(hero, 18f);
        var heroStack = new StackPanel { Spacing = 14 };
        var topRow = new Grid { ColumnSpacing = 12 };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleBlock = new StackPanel { Spacing = 5 };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        titleLine.Children.Add(new TextBlock
        {
            Text = T("今天", "Today"), FontSize = 23,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = GitXPalette.WhiteBrush, VerticalAlignment = VerticalAlignment.Center
        });
        titleLine.Children.Add(new Border
        {
            Background = GitXPalette.GetBrush(Color.FromArgb(46, 255, 255, 255)),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = DateTime.Now.ToString("yyyy-MM-dd  dddd"),
                FontSize = 11.5, Foreground = GitXPalette.WhiteBrush
            }
        });
        titleBlock.Children.Add(titleLine);
        titleBlock.Children.Add(new TextBlock
        {
            Text = T("统一掌控全部本地仓库状态、批量同步与年度提交脉络", "Manage local repositories, batch sync, and yearly commit activity"),
            FontSize = 12.5, Foreground = GitXPalette.GetBrush(Color.FromArgb(228, 255, 255, 255))
        });
        topRow.Children.Add(titleBlock);

        var heroActions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        Button HeroBtn(string text, Func<Task> action, bool solidWhite = false)
        {
            var b = new Button
            {
                Content = text, CornerRadius = new CornerRadius(16),
                Padding = new Thickness(13, 6, 13, 6), FontSize = 12,
                FontWeight = solidWhite ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Foreground = solidWhite ? GitXPalette.GetBrush(Color.FromArgb(255, 0xD9, 0x6B, 0x27)) : GitXPalette.WhiteBrush,
                Background = solidWhite ? GitXPalette.WhiteBrush : GitXPalette.GetBrush(Color.FromArgb(44, 255, 255, 255)),
                BorderBrush = solidWhite ? GitXPalette.WhiteBrush : GitXPalette.GetBrush(Color.FromArgb(80, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };
            b.Click += async (_, _) => await Execute(action);
            return b;
        }
        heroActions.Children.Add(HeroBtn(T("↻ 全部 Fetch", "↻ Fetch all"), async () =>
        {
            var fails = new List<string>();
            foreach (var p in State.Projects.ToArray())
            {
                try { await (await Repository.Open(p.Root, lifetime.Token)).Fetch(lifetime.Token); }
                catch (Exception ex) { fails.Add($"{p.Name}: {ex.Message}"); }
            }
            await RefreshDashboardDataAsync(true);
            Notice.Text = fails.Count == 0 ? T("已完成全部仓库 Fetch", "Fetched all repositories") : string.Join(" · ", fails);
        }, solidWhite: true));
        if (missingRepos > 0)
            heroActions.Children.Add(HeroBtn(T($"清理失效 ({missingRepos})", $"Clean missing ({missingRepos})"), async () =>
            {
                var missing = State.Projects.Where(p => repoSummaries.TryGetValue(p.Root, out var s) && !s.Available).ToList();
                if (!await Ask(T("移除失效仓库？", "Remove missing repositories?"), Note(string.Join("\n", missing.Select(m => m.Root))))) return;
                foreach (var m in missing) { State.Projects.Remove(m); repoSummaries.Remove(m.Root); }
                Save();
                await RefreshDashboardDataAsync(true);
            }));
        heroActions.Children.Add(HeroBtn(T("导入 Sourcetree", "Import Sourcetree"), Import));
        heroActions.Children.Add(HeroBtn(T("扫描目录", "Scan folder"), Scan));
        Grid.SetColumn(heroActions, 1);
        topRow.Children.Add(heroActions);
        heroStack.Children.Add(topRow);

        var kpiGrid = new Grid { ColumnSpacing = 12 };
        for (int i = 0; i < 4; i++) kpiGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Border Kpi(int col, string label, string value, string hint)
        {
            var box = new Border
            {
                Background = GitXPalette.GetBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderBrush = GitXPalette.GetBrush(Color.FromArgb(52, 255, 255, 255)),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 10)
            };
            var st = new StackPanel { Spacing = 2 };
            st.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = GitXPalette.GetBrush(Color.FromArgb(228, 255, 255, 255)) });
            var valRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            valRow.Children.Add(new TextBlock { Text = value, FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.Bold, Foreground = GitXPalette.WhiteBrush });
            valRow.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = GitXPalette.GetBrush(Color.FromArgb(215, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) });
            st.Children.Add(valRow);
            box.Child = st;
            Grid.SetColumn(box, col);
            return box;
        }
        kpiGrid.Children.Add(Kpi(0, T("全部仓库", "Repositories"), totalRepos.ToString(), missingRepos > 0 ? T($"{missingRepos} 个失效", $"{missingRepos} missing") : T("全部正常", "all healthy")));
        kpiGrid.Children.Add(Kpi(1, T("有未提交改动", "Uncommitted"), dirtyRepos.ToString(), T("待整理提交", "need review")));
        kpiGrid.Children.Add(Kpi(2, T("待推送提交", "Ahead"), aheadRepos.ToString(), T("领先远端", "to push")));
        kpiGrid.Children.Add(Kpi(3, T("今日提交", "Today"), todayCommits.ToString(), T($"连续 {streak.Current} 天", $"{streak.Current}d streak")));
        heroStack.Children.Add(kpiGrid);
        hero.Child = heroStack;
        DashboardHost.Children.Add(hero);

        // 2. Cross-repo Heatmap card
        var heatCard = new Border
        {
            Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
            Padding = new Thickness(18, 14, 18, 14)
        };
        AttachCardShadow(heatCard, 14f);
        var heatStack = new StackPanel { Spacing = 10 };
        var heatHead = new Grid { ColumnSpacing = 8 };
        heatHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        heatHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var heatTitle = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        heatTitle.Children.Add(new TextBlock
        {
            Text = T("跨仓库提交热力图", "Cross-Repository Heatmap"),
            FontSize = 14.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = GitXPalette.TextPrimary(dark)
        });
        heatTitle.Children.Add(new TextBlock
        {
            Text = T($"近一年共 {yearCommits} 次提交 · 活跃 {activeDays} 天", $"{yearCommits} commits · {activeDays} active days"),
            FontSize = 11.5, Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center
        });
        heatHead.Children.Add(heatTitle);
        var fullStatsBtn = new Button
        {
            Content = T("查看完整统计 →", "Full analytics →"), CornerRadius = new CornerRadius(14),
            Padding = new Thickness(11, 4, 11, 4), FontSize = 11.5, BorderThickness = new Thickness(0),
            Background = GitXPalette.ChangeSoftBrush('A', dark),
            Foreground = GitXPalette.ChangeBrush('A', dark),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        };
        fullStatsBtn.Click += (_, _) => SetTopMode("stats");
        Grid.SetColumn(fullStatsBtn, 1);
        heatHead.Children.Add(fullStatsBtn);
        heatStack.Children.Add(heatHead);

        var stats = dashboardStats ?? new Activity();
        var canvas = new Canvas { Width = 53 * 13 + 22, Height = 7 * 13 + 18 };
        int peak = Math.Max(1, stats.Days.Values.DefaultIfEmpty(0).Max());
        int lastMonth = -1;
        for (int w = 0; w < 53; w++)
        {
            var weekDate = stats.Start.AddDays(w * 7);
            if (weekDate.Month != lastMonth && weekDate <= stats.Today)
            {
                lastMonth = weekDate.Month;
                var mLabel = new TextBlock { Text = $"{weekDate.Month}" + T("月", ""), FontSize = 9.5, Foreground = GitXPalette.TextSecondary(dark) };
                Canvas.SetLeft(mLabel, 22 + w * 13);
                Canvas.SetTop(mLabel, 0);
                canvas.Children.Add(mLabel);
            }
        }
        string[] dayLabels = [T("日", "S"), "", T("二", "T"), "", T("四", "T"), "", T("六", "S")];
        for (int d = 0; d < 7; d++)
        {
            if (dayLabels[d].Length == 0) continue;
            var dl = new TextBlock { Text = dayLabels[d], FontSize = 9.5, Foreground = GitXPalette.TextSecondary(dark) };
            Canvas.SetLeft(dl, 2);
            Canvas.SetTop(dl, 17 + d * 13);
            canvas.Children.Add(dl);
        }
        for (int i = 0; i < 371; i++)
        {
            var date = stats.Start.AddDays(i);
            if (date > stats.Today) break;
            int count = stats.Days.GetValueOrDefault(date);
            int level = count == 0 ? 0 : Math.Clamp((int)Math.Ceiling(4.0 * Math.Sqrt((double)count / peak)), 1, 4);
            var sq = new Border
            {
                Width = 10, Height = 10, CornerRadius = new CornerRadius(2.5),
                Background = GitXPalette.HeatmapBrush(level, dark)
            };
            ToolTipService.SetToolTip(sq, $"{date:yyyy-MM-dd}  ·  {count} " + T("次提交", "commits"));
            Canvas.SetLeft(sq, 22 + i / 7 * 13);
            Canvas.SetTop(sq, 18 + i % 7 * 13);
            canvas.Children.Add(sq);
        }
        heatStack.Children.Add(new Viewbox { Child = canvas, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left });

        var legendRow = new Grid();
        legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        legendRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        legendRow.Children.Add(new TextBlock
        {
            Text = T("悬停格子查看当日跨仓库提交数量", "Hover cells to view daily commit count"),
            FontSize = 10.5, Foreground = GitXPalette.TextSecondary(dark)
        });
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        legend.Children.Add(new TextBlock { Text = T("少", "Less"), FontSize = 10, Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center });
        for (int lv = 0; lv <= 4; lv++)
            legend.Children.Add(new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(2), Background = GitXPalette.HeatmapBrush(lv, dark) });
        legend.Children.Add(new TextBlock { Text = T("多", "More"), FontSize = 10, Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(legend, 1);
        legendRow.Children.Add(legend);
        heatStack.Children.Add(legendRow);
        heatCard.Child = heatStack;
        DashboardHost.Children.Add(heatCard);

        // 3. Filter pills + Search
        var filterRow = new Grid { ColumnSpacing = 10 };
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        filterRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        var segBorder = new Border
        {
            Background = GitXPalette.PillBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(3)
        };
        var seg = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        void AddFilter(string key, string label)
        {
            bool active = dashboardFilter == key;
            var b = new Button
            {
                Content = label, CornerRadius = new CornerRadius(11), Padding = new Thickness(11, 4, 11, 4),
                FontSize = 11.5, BorderThickness = new Thickness(0),
                FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
                Background = active ? GitXPalette.CardBrush(dark) : GitXPalette.TransparentBrush,
                Foreground = active ? GitXPalette.TextPrimary(dark) : GitXPalette.TextSecondary(dark)
            };
            b.Click += (_, _) => { dashboardFilter = key; RenderDashboard(); };
            seg.Children.Add(b);
        }
        AddFilter("all", T($"全部 ({totalRepos})", $"All ({totalRepos})"));
        AddFilter("dirty", T($"有改动 ({dirtyRepos})", $"Dirty ({dirtyRepos})"));
        AddFilter("ahead", T($"待推送 ({aheadRepos})", $"Ahead ({aheadRepos})"));
        AddFilter("missing", T($"失效 ({missingRepos})", $"Missing ({missingRepos})"));
        segBorder.Child = seg;
        filterRow.Children.Add(segBorder);

        var searchBox = new TextBox
        {
            PlaceholderText = T("搜索仓库名称或路径…", "Search repositories or paths…"),
            Text = dashboardQuery, CornerRadius = new CornerRadius(14), FontSize = 12,
            BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center
        };
        searchBox.TextChanged += (_, _) => { dashboardQuery = searchBox.Text; RenderDashboard(); };
        Grid.SetColumn(searchBox, 2);
        filterRow.Children.Add(searchBox);
        DashboardHost.Children.Add(filterRow);

        // 4. Repository Cards Grid
        var filtered = State.Projects
            .Where(p =>
            {
                repoSummaries.TryGetValue(p.Root, out var s);
                if (dashboardFilter == "dirty" && !(s is { Available: true, DirtyCount: > 0 })) return false;
                if (dashboardFilter == "ahead" && !(s is { Available: true, Ahead: > 0 })) return false;
                if (dashboardFilter == "missing" && !(s is { Available: false })) return false;
                var q = dashboardQuery.Trim();
                return q.Length == 0 || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || p.Group.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || p.Root.Contains(q, StringComparison.OrdinalIgnoreCase);
            })
            .OrderByDescending(p => p.Pinned).ThenBy(p => p.Group).ThenBy(p => p.Name).ToArray();

        if (filtered.Length == 0)
        {
            var emptyCard = new Border
            {
                Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16), Padding = new Thickness(32)
            };
            AttachCardShadow(emptyCard, 14f);
            var st = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center };
            st.Children.Add(new TextBlock
            {
                Text = State.Projects.Count == 0 ? T("还没有添加 Git 仓库", "No Git repositories yet") : T("没有匹配的仓库", "No matching repositories"),
                FontSize = 15, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center
            });
            var openBtn = new Button
            {
                Content = T("选择文件夹打开", "Choose folder"),
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                CornerRadius = new CornerRadius(9), Padding = new Thickness(16, 8, 16, 8),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            openBtn.Click += OpenClicked;
            st.Children.Add(openBtn);
            emptyCard.Child = st;
            DashboardHost.Children.Add(emptyCard);
            return;
        }

        const int columns = 3;
        var grid = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
        for (int c = 0; c < columns; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int rows = (filtered.Length + columns - 1) / columns;
        for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < filtered.Length; i++)
        {
            var p = filtered[i];
            repoSummaries.TryGetValue(p.Root, out var s);
            var cardContent = new StackPanel { Spacing = 10 };

            var head = new Grid { ColumnSpacing = 10 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.Children.Add(GitXPalette.CreateRepoAvatar(p.Name, 36));
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
            info.Children.Add(new TextBlock
            {
                Text = (p.Pinned ? "📌 " : "") + p.Name, FontSize = 14,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = GitXPalette.TextPrimary(dark), TextTrimming = TextTrimming.CharacterEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = p.Root, FontSize = 10.5,
                Foreground = GitXPalette.TextSecondary(dark), TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(info, 1);
            head.Children.Add(info);
            if (s is { Available: true } && s.Branch.Length > 0)
            {
                var bc = GitXPalette.RepoBadgeColor(p.Name);
                var tag = GitXPalette.CreatePillBadge(s.Branch, bc, Color.FromArgb(dark ? (byte)42 : (byte)26, bc.R, bc.G, bc.B), 10.5);
                Grid.SetColumn(tag, 2);
                head.Children.Add(tag);
            }
            cardContent.Children.Add(head);

            var msg = s == null ? T("正在读取仓库状态…", "Loading status…")
                : !s.Available ? T("仓库目录不存在或无访问权限", "Directory missing or inaccessible")
                : s.LastSubject.Length > 0 ? s.LastSubject : T("暂无提交记录", "No commits yet");
            cardContent.Children.Add(new TextBlock
            {
                Text = msg, FontSize = 12, Foreground = GitXPalette.TextSecondary(dark),
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var footer = new Grid { ColumnSpacing = 6 };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (s is { Available: false })
                pills.Children.Add(GitXPalette.CreatePillBadge(T("路径失效", "Missing"),
                    Color.FromArgb(255, 0xEF, 0x44, 0x44), Color.FromArgb(30, 0xEF, 0x44, 0x44), 10.5));
            else if (s != null)
            {
                if (s.ConflictCount > 0)
                    pills.Children.Add(GitXPalette.CreatePillBadge(T($"冲突 {s.ConflictCount}", $"Conflict {s.ConflictCount}"),
                        Color.FromArgb(255, 0xEF, 0x44, 0x44), Color.FromArgb(30, 0xEF, 0x44, 0x44), 10.5));
                if (s.DirtyCount > 0)
                    pills.Children.Add(GitXPalette.CreatePillBadge(T($"改动 {s.DirtyCount}", $"Changed {s.DirtyCount}"),
                        Color.FromArgb(255, 0xD9, 0x4E, 0x3B), Color.FromArgb(30, 0xF0, 0x6A, 0x4E), 10.5));
                else if (s.ConflictCount == 0)
                    pills.Children.Add(GitXPalette.CreatePillBadge(T("✓ 工作区干净", "✓ Clean"),
                        GitXPalette.ChangeColor('A', dark), Color.FromArgb(28, 0x10, 0xB9, 0x81), 10.5));
                if (s.Ahead > 0)
                    pills.Children.Add(GitXPalette.CreatePillBadge($"↑ {s.Ahead}",
                        GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 10.5));
            }
            footer.Children.Add(pills);
            var rel = s is { Available: true } ? FormatRelativeCompact(s.LastTimestamp) : "";
            var relText = new TextBlock { Text = rel, FontSize = 10.5, Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(relText, 1);
            footer.Children.Add(relText);
            cardContent.Children.Add(footer);

            var cardBtn = new Button
            {
                Content = cardContent, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Background = GitXPalette.CardBrush(dark), BorderBrush = GitXPalette.CardBorderBrush(dark),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 12, 14, 12)
            };
            AttachCardShadow(cardBtn, 12f);
            cardBtn.Click += async (_, _) => await Execute(() => Switch(p.Root));
            cardBtn.ContextFlyout = LazyMenu(menu => AddProjectMenuItems(menu, p));
            Grid.SetRow(cardBtn, i / columns);
            Grid.SetColumn(cardBtn, i % columns);
            grid.Children.Add(cardBtn);
        }
        DashboardHost.Children.Add(grid);
    }
}
