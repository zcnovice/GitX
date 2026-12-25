using System.Globalization;
using System.Numerics;
using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace GitX.Desktop;

public sealed partial class MainWindow : Window
{
    private Repository? repo;
    private Snapshot? snapshot;
    private Commit[] commits = [];
    private CancellationTokenSource? preview;
    private CancellationTokenSource? commitPreview;
    private readonly CancellationTokenSource lifetime = new();

    private bool busy;
    private bool updating;
    private bool sidebarVisible = true;
    private bool branchDrawerVisible = true;
    private bool commitTreeMode;
    private string topMode = "dashboard"; // "dashboard" | "stats" | "workspace"
    private string workspaceTab = "history"; // "changes" | "history" | "branches" | "stats"
    private string changesViewMode = "changelists"; // "changelists" | "staging"
    private string branchSubTab = "local"; // "local" | "stash" | "tag" | "worktree" | "remote"
    private Change? selectedChange;
    private string? selectedCommitHash;
    private int historyLimit = 200;
    private readonly DispatcherTimer memoryTrimTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly ThemeShadow cardShadow = new();
    private long lastMemoryTrimTick;
    private bool showingHistory => topMode == "workspace" && workspaceTab == "history";
    private bool IsDark => Shell.RequestedTheme == ElementTheme.Dark
        || (Shell.RequestedTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark);

    private static string T(string zh, string en) =>
        (State.Language.Length == 0 ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName : State.Language) == "zh" ? zh : en;

    public MainWindow(bool restoreSession = true)
    {
        InitializeComponent();
        InitializeCardShadows();
        Title = "GitX";
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "GitX.ico");
            if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        }
        catch { }
        InitializeWorkspace();
        try
        {
            int w = Math.Clamp(State.WindowWidth, 900, 3840);
            int h = Math.Clamp(State.WindowHeight, 600, 2160);
            AppWindow.Resize(new SizeInt32(w, h));
            if (State.WindowMaximized && AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
                op.Maximize();
        }
        catch { }
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(TitleBarDragArea);
        }
        catch { }
        try
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && MicaController.IsSupported())
                SystemBackdrop = new MicaBackdrop();
        }
        catch { }
        memoryTrimTimer.Tick += (_, _) =>
        {
            memoryTrimTimer.Stop();
            long now = Environment.TickCount64;
            if (now - lastMemoryTrimTick < 10_000) return;
            lastMemoryTrimTick = now;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false, compacting: true);
        };
        AttachContextMenus();
        ApplyTitleBarColors();
        UpdateAmbientCanvas();
        Localize();
        SetTopMode("dashboard");
        if (restoreSession && State.OpenTabs.Count > 0)
        {
            foreach (var tabRoot in State.OpenTabs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (Directory.Exists(tabRoot))
                {
                    var proj = State.Remember(tabRoot);
                    if (!tabs.Contains(proj)) tabs.Add(proj);
                }
            }
            if (tabs.Count > 0) DrawTabs();
            if (!string.IsNullOrWhiteSpace(State.ActiveTab) && Directory.Exists(State.ActiveTab))
                _ = Execute(() => Switch(State.ActiveTab));
        }
        _ = RefreshDashboardDataAsync();
        Closed += (_, _) =>
        {
            lifetime.Cancel();
            memoryTrimTimer.Stop();
            preview?.Cancel();
            commitPreview?.Cancel();
            StopWatching();
            SaveDraft();
            SaveSessionState();
            Save();
        };
    }

    private void SaveSessionState()
    {
        try
        {
            if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op
                && op.State == Microsoft.UI.Windowing.OverlappedPresenterState.Maximized)
            {
                State.WindowMaximized = true;
            }
            else
            {
                State.WindowMaximized = false;
                var size = AppWindow.Size;
                if (size.Width >= 900 && size.Height >= 600)
                {
                    State.WindowWidth = size.Width;
                    State.WindowHeight = size.Height;
                }
            }
        }
        catch { }

        if (ExtraWindows.Count == 0 || !ExtraWindows.Contains(this))
        {
            State.OpenTabs.Clear();
            foreach (var t in tabs) State.OpenTabs.Add(t.Root);
            State.ActiveTab = topMode == "workspace" && repo != null ? repo.Root : "";
        }
    }

    private void ScheduleMemoryTrim()
    {
        if (lifetime.IsCancellationRequested) return;
        memoryTrimTimer.Stop();
        memoryTrimTimer.Start();
    }

    private void ClearChangesVisuals()
    {
        preview?.Cancel();
        preview = null;
        ChangesListHost.Children.Clear();
        Lines.ItemsSource = null;
    }

    private void ClearHistoryVisuals()
    {
        commitPreview?.Cancel();
        commitPreview = null;
        History.ItemsSource = null;
        CommitFilesList.Items.Clear();
        CommitDiffLines.ItemsSource = null;
    }

    private void ClearWorkspaceVisuals()
    {
        ClearChangesVisuals();
        ClearHistoryVisuals();
        BranchesHost.Children.Clear();
        RepoStatsHost.Children.Clear();
    }

    private void TitleBarLayoutChanged(object sender, SizeChangedEventArgs args) => UpdateTabsScrollMaxWidth();

    private void UpdateTabsScrollMaxWidth()
    {
        double totalW = TitleBarGrid.ActualWidth;
        if (totalW <= 0) return;
        double brandW = TitleBarBrand.ActualWidth > 0 ? TitleBarBrand.ActualWidth : 124;
        double available = totalW - brandW - 96 - 148;
        TabsScroll.MaxWidth = Math.Max(80, available);
    }

    private void AttachCardShadow(UIElement element, float elevation = 16f)
    {
        try
        {
            element.Shadow = cardShadow;
            element.Translation = new Vector3(0, 0, elevation);
        }
        catch { }
    }

    private void InitializeCardShadows()
    {
        try { cardShadow.Receivers.Add(WorkspaceBackdrop); } catch { }
        AttachCardShadow(RepoHeaderCard, 18f);
        AttachCardShadow(BranchDrawer, 16f);
        AttachCardShadow(ChangesFilesCard, 16f);
        AttachCardShadow(ChangesDiffCard, 16f);
        AttachCardShadow(HistoryGraphCard, 16f);
        AttachCardShadow(CommitDetailCard, 16f);
        AttachCardShadow(CommitDiffCard, 16f);
    }

    private void UpdateAmbientCanvas()
    {
        var dark = IsDark;
        SidebarPanel.Background = GitXPalette.SidebarGradientBrush(dark);
        Color tint = topMode == "workspace" && repo != null
            ? GitXPalette.RepoBadgeColor(State.Remember(repo.Root).Name)
            : topMode == "stats"
                ? Color.FromArgb(255, 0x39, 0xB8, 0x7A)
                : Color.FromArgb(255, 0x32, 0xB5, 0xAD);
        AmbientGlowPrimary.Background = GitXPalette.AmbientPrimaryGlow(tint, dark);
        AmbientGlowSecondary.Background = GitXPalette.AmbientSecondaryGlow(dark);
    }

    private void ApplyTitleBarColors()
    {
        try
        {
            var tb = AppWindow.TitleBar;
            tb.BackgroundColor = Colors.Transparent;
            tb.InactiveBackgroundColor = Colors.Transparent;
            tb.ButtonBackgroundColor = Colors.Transparent;
            tb.ButtonInactiveBackgroundColor = Colors.Transparent;
            var fg = IsDark ? Color.FromArgb(255, 0xE5, 0xE7, 0xEB) : Color.FromArgb(255, 0x1F, 0x29, 0x37);
            var muted = IsDark ? Color.FromArgb(255, 0x6B, 0x72, 0x80) : Color.FromArgb(255, 0x9C, 0xA3, 0xAF);
            var hover = IsDark ? Color.FromArgb(30, 255, 255, 255) : Color.FromArgb(18, 0, 0, 0);
            tb.ButtonForegroundColor = fg;
            tb.ButtonInactiveForegroundColor = muted;
            tb.ButtonHoverForegroundColor = fg;
            tb.ButtonHoverBackgroundColor = hover;
        }
        catch { }
    }

    private void Localize()
    {
        SidebarFilter.PlaceholderText = T("过滤仓库…", "Filter repositories…");
        GlobalOverviewLabel.Text = T("全局总览", "Overview");
        GlobalStatsLabel.Text = T("数据统计", "Analytics");
        AddRepoBtn.Content = T("+ 添加", "+ Add");
        ToolTipService.SetToolTip(ThemeLightBtn, T("浅色主题", "Light theme"));
        ToolTipService.SetToolTip(ThemeDarkBtn, T("深色主题", "Dark theme"));
        ToolTipService.SetToolTip(ThemeSystemBtn, T("跟随系统", "System theme"));
        ToolTipService.SetToolTip(SettingsBtn, T("设置与更新", "Preferences & Updates"));
        ToolTipService.SetToolTip(ToggleSidebarBtn, T("显示/隐藏侧边栏", "Toggle sidebar"));

        PullButton.Content = T("拉取 ▾", "Pull ▾");
        PushButton.Content = T("推送 ▾", "Push ▾");
        FetchButton.Content = T("抓取", "Fetch");
        StashButton.Content = T("贮藏", "Stash");
        BranchButton.Content = T("+ 分支", "+ Branch");
        CompareQuickButton.Content = T("对比", "Compare");
        ToolTipService.SetToolTip(RefreshButton, T("刷新 (F5)", "Refresh (F5)"));
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(RefreshButton, T("刷新", "Refresh"));

        TabBranchesBtn.Content = T("分支贮藏", "Branches");
        TabStatsBtn.Content = T("仓库统计", "Stats");
        ToggleBranchDrawerBtn.Content = T("分支栏", "Refs");
        FocusGraphBtn.Content = T("仅提交图", "Graph");
        FocusSplitBtn.Content = T("分栏", "Split");
        FocusDetailsBtn.Content = T("仅详情", "Details");
        BackToSplitBtn.Content = T("返回分栏", "Back to split");
        ToolTipService.SetToolTip(FocusGraphBtn, T("仅显示提交历史图", "Show commit graph only"));
        ToolTipService.SetToolTip(FocusSplitBtn, T("上下分栏显示提交图与详情", "Show commit graph and details"));
        ToolTipService.SetToolTip(FocusDetailsBtn, T("仅显示提交详情与差异", "Show commit details and diff only"));
        ToolTipService.SetToolTip(HistoryVSplitter, T("拖动调整提交图与详情比例，双击恢复默认", "Drag to resize graph and details, double-click to reset"));
        ToolTipService.SetToolTip(HistoryHSplitter, T("拖动调整文件列表宽度，双击恢复默认", "Drag to resize file list width, double-click to reset"));
        ToolTipService.SetToolTip(CompareCommitsBtn, T("与固定基准或工作区对比（也可按住 Ctrl 点击两条提交）", "Compare commits (or Ctrl+Click a second commit)"));
        TabChangelistsBtn.Content = T("变更列表", "Changelists");
        TabStagingBtn.Content = T("暂存区", "Staging");
        ToolTipService.SetToolTip(NewChangelistBtn, T("新建变更列表", "New changelist"));

        Filter.PlaceholderText = T("筛选文件或分组…", "Filter files or lists…");
        HistoryFilter.PlaceholderText = T("搜索提交信息…", "Search commits…");
        ComposerTitle.Text = T("提交说明", "Commit message");
        ClearMessageBtn.Content = T("清空", "Clear");
        AiButton.Content = T("✨ AI 生成", "✨ AI");
        Message.PlaceholderText = T("摘要（如 feat(ui): 优化布局）", "Summary (e.g. feat(ui): refine layout)");
        AmendCheck.Content = "Amend";
        CommitPushCheck.Content = T("提交后推送", "Commit & Push");
        PreviewHistoryBtn.Content = T("历史", "History");
        PreviewBlameBtn.Content = "Blame";

        PinBaseBtn.Content = pinnedCompareBase == null
            ? T("固定基准", "Pin base")
            : T($"基准: {pinnedCompareBase.Ref[..Math.Min(7, pinnedCompareBase.Ref.Length)]}", $"Base: {pinnedCompareBase.Ref[..Math.Min(7, pinnedCompareBase.Ref.Length)]}");
        CompareCommitsBtn.Content = T("对比", "Compare");
        OpenTreeBtn.Content = T("文件树", "File tree");
        CommitActionsBtn.Content = T("提交操作 ▾", "Actions ▾");
        LoadMoreHistoryBtn.Content = T("加载更多 (+200)", "Load more (+200)");
        ColGraph.Text = T("图表", "Graph");
        ColDesc.Text = T("描述与分支", "Description");
        ColHash.Text = T("提交", "Commit");
        ColAuthor.Text = T("作者", "Author");
        ColTime.Text = T("时间", "Time");
        CommitTabChangedBtn.Content = T("本次变更", "Changed");
        CommitTabTreeBtn.Content = T("完整文件树", "File tree");

        if (snapshot == null)
        {
            TabChangesBtn.Content = T("文件状态", "Changes");
            TabHistoryBtn.Content = T("提交历史", "History");
            Notice.Text = T("Ctrl+O 打开仓库   ·   Ctrl+K 快速切换   ·   F5 刷新", "Ctrl+O Open   ·   Ctrl+K Switch   ·   F5 Refresh");
        }

        BuildToolbar();
        RenderSidebar();
        UpdateNavButtonStyles();
        if (topMode == "dashboard") RenderDashboard();
        else if (topMode == "stats") _ = LoadStatsInto(StatsHost, true);
    }

    private void SetTopMode(string mode, bool refresh = true)
    {
        bool changed = topMode != mode;
        topMode = mode;
        DashboardView.Visibility = mode == "dashboard" ? Visibility.Visible : Visibility.Collapsed;
        StatsView.Visibility = mode == "stats" ? Visibility.Visible : Visibility.Collapsed;
        Workspace.Visibility = mode == "workspace" ? Visibility.Visible : Visibility.Collapsed;
        if (mode != "dashboard") DashboardHost.Children.Clear();
        if (mode != "stats") StatsHost.Children.Clear();
        if (mode != "workspace") ClearWorkspaceVisuals();
        UpdateAmbientCanvas();
        UpdateNavButtonStyles();
        if (changed) ScheduleMemoryTrim();
        if (!refresh) return;
        if (mode == "dashboard") RenderDashboard();
        else if (mode == "stats") _ = Execute(() => LoadStatsInto(StatsHost, true));
        else if (mode == "workspace" && repo != null) SetWorkspaceTab(workspaceTab);
    }

    private void SetWorkspaceTab(string tab, bool refresh = true)
    {
        bool changed = workspaceTab != tab;
        if (workspaceTab == "history" && tab != "history" && History.SelectedItem is LogItem current)
            selectedCommitHash = current.Value.Hash;
        workspaceTab = tab;
        ChangesPane.Visibility = tab == "changes" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPane.Visibility = tab == "history" ? Visibility.Visible : Visibility.Collapsed;
        BranchesPane.Visibility = tab == "branches" ? Visibility.Visible : Visibility.Collapsed;
        RepoStatsPane.Visibility = tab == "stats" ? Visibility.Visible : Visibility.Collapsed;
        if (tab != "changes") ClearChangesVisuals();
        if (tab != "history") ClearHistoryVisuals();
        if (tab != "branches") BranchesHost.Children.Clear();
        if (tab != "stats") RepoStatsHost.Children.Clear();
        UpdateNavButtonStyles();
        if (changed) ScheduleMemoryTrim();
        if (!refresh || repo == null) return;
        if (tab == "history") ApplyHistoryLayout();
        if (tab == "branches") _ = Execute(RenderBranchesView);
        else if (tab == "stats") _ = Execute(() => LoadStatsInto(RepoStatsHost, false));
        else Populate();
    }

    private void UpdateNavButtonStyles()
    {
        var dark = IsDark;
        void StyleSeg(Button btn, bool active, bool primaryPill = false)
        {
            if (active)
            {
                btn.Background = primaryPill ? GitXPalette.AccentBrush(dark) : GitXPalette.CardBrush(dark);
                btn.Foreground = primaryPill
                    ? GitXPalette.WhiteBrush
                    : GitXPalette.TextPrimary(dark);
            }
            else
            {
                btn.Background = GitXPalette.TransparentBrush;
                btn.Foreground = GitXPalette.TextSecondary(dark);
            }
        }

        var overviewActive = topMode == "dashboard";
        GlobalOverviewBtn.Background = overviewActive ? GitXPalette.AccentBrush(dark) : GitXPalette.CardBrush(dark);
        GlobalOverviewBtn.Foreground = overviewActive ? GitXPalette.WhiteBrush : GitXPalette.TextPrimary(dark);
        GlobalOverviewBtn.BorderBrush = overviewActive ? GitXPalette.AccentBrush(dark) : GitXPalette.CardBorderBrush(dark);
        OverviewCountPill.Background = overviewActive
            ? GitXPalette.GetBrush(Color.FromArgb(64, 255, 255, 255))
            : GitXPalette.GetBrush(dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(20, 0, 0, 0));
        OverviewCountText.Foreground = overviewActive ? GitXPalette.WhiteBrush : GitXPalette.TextSecondary(dark);

        var statsActive = topMode == "stats";
        GlobalStatsBtn.Background = statsActive ? GitXPalette.ChangeBrush('A', dark) : GitXPalette.CardBrush(dark);
        GlobalStatsBtn.Foreground = statsActive ? GitXPalette.WhiteBrush : GitXPalette.TextPrimary(dark);
        GlobalStatsBtn.BorderBrush = statsActive ? GitXPalette.ChangeBrush('A', dark) : GitXPalette.CardBorderBrush(dark);

        StyleSeg(TabChangesBtn, topMode == "workspace" && workspaceTab == "changes");
        StyleSeg(TabHistoryBtn, topMode == "workspace" && workspaceTab == "history");
        StyleSeg(TabBranchesBtn, topMode == "workspace" && workspaceTab == "branches");
        StyleSeg(TabStatsBtn, topMode == "workspace" && workspaceTab == "stats");

        ToggleBranchDrawerBtn.Background = branchDrawerVisible ? GitXPalette.AccentSoftBrush(dark) : GitXPalette.PillBrush(dark);
        ToggleBranchDrawerBtn.Foreground = branchDrawerVisible ? GitXPalette.AccentBrush(dark) : GitXPalette.TextSecondary(dark);
        HistoryFocusBar.Visibility = topMode == "workspace" && workspaceTab == "history"
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateHistoryFocusStyles();

        StyleSeg(CommitTabChangedBtn, !commitTreeMode);
        StyleSeg(CommitTabTreeBtn, commitTreeMode);
        StyleSeg(TabChangelistsBtn, changesViewMode == "changelists");
        StyleSeg(TabStagingBtn, changesViewMode == "staging");
    }

    private void TabChangelistsClicked(object sender, RoutedEventArgs args)
    {
        changesViewMode = "changelists";
        UpdateNavButtonStyles();
        if (snapshot != null) RenderChangesList();
    }

    private void TabStagingClicked(object sender, RoutedEventArgs args)
    {
        changesViewMode = "staging";
        UpdateNavButtonStyles();
        if (snapshot != null) RenderChangesList();
    }

    private async void NewChangelistClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null) await Execute(() => CreateChangelistDialog());
    }

    private void ToggleSidebarClicked(object sender, RoutedEventArgs args)
    {
        sidebarVisible = !sidebarVisible;
        SidebarColumn.Width = new GridLength(sidebarVisible ? 248 : 0);
        SidebarPanel.Visibility = sidebarVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleBranchDrawerClicked(object sender, RoutedEventArgs args)
    {
        branchDrawerVisible = !branchDrawerVisible;
        BranchDrawerColumn.Width = new GridLength(branchDrawerVisible ? 228 : 0);
        BranchDrawer.Visibility = branchDrawerVisible ? Visibility.Visible : Visibility.Collapsed;
        UpdateNavButtonStyles();
        if (!branchDrawerVisible)
        {
            BranchDrawerHost.Children.Clear();
            ScheduleMemoryTrim();
        }
        else if (repo != null)
        {
            _ = RenderBranchDrawer();
        }
    }

    private void GlobalOverviewClicked(object sender, RoutedEventArgs args) => SetTopMode("dashboard");
    private void GlobalStatsClicked(object sender, RoutedEventArgs args) => SetTopMode("stats");
    private void TabChangesClicked(object sender, RoutedEventArgs args) => SetWorkspaceTab("changes");
    private void TabHistoryClicked(object sender, RoutedEventArgs args) => SetWorkspaceTab("history");
    private void TabBranchesClicked(object sender, RoutedEventArgs args) => SetWorkspaceTab("branches");
    private void TabStatsClicked(object sender, RoutedEventArgs args) => SetWorkspaceTab("stats");

    private void ThemeLightClicked(object sender, RoutedEventArgs args) => ApplyQuickTheme("Light");
    private void ThemeDarkClicked(object sender, RoutedEventArgs args) => ApplyQuickTheme("Dark");
    private void ThemeSystemClicked(object sender, RoutedEventArgs args) => ApplyQuickTheme("Default");

    private void ApplyQuickTheme(string theme)
    {
        State.Theme = theme;
        if (Enum.TryParse<ElementTheme>(theme, out var et)) Shell.RequestedTheme = et;
        Save();
        ApplyTitleBarColors();
        UpdateAmbientCanvas();
        UpdateNavButtonStyles();
        RenderSidebar();
        if (topMode == "workspace" && repo != null)
        {
            DrawTabs();
            if (branchDrawerVisible) _ = RenderBranchDrawer();
            else BranchDrawerHost.Children.Clear();
            if (workspaceTab == "branches") _ = RenderBranchesView();
            else if (workspaceTab == "stats") _ = LoadStatsInto(RepoStatsHost, false);
            else Populate();
        }
        else if (topMode == "dashboard")
        {
            if (tabs.Count > 0) DrawTabs();
            RenderDashboard();
        }
        else if (topMode == "stats")
        {
            if (tabs.Count > 0) DrawTabs();
            _ = LoadStatsInto(StatsHost, true);
        }
    }

    private async void SettingsClicked(object sender, RoutedEventArgs args) => await Execute(Appearance);

    private async void OpenClicked(object sender, RoutedEventArgs args)
    {
        await Execute(async () =>
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var folder = await picker.PickSingleFolderAsync();
            if (folder == null) return;
            var candidate = await Repository.Open(folder.Path, lifetime.Token);
            await Load(candidate);
        });
    }

    private async void RefreshClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null) await Execute(() => Load(repo));
    }

    private async void FetchQuickClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null) await Execute(() => RunGit(() => repo.Fetch(lifetime.Token)));
    }

    private async void StashQuickClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null) await Execute(() => CreateRef(T("贮藏全部（含未跟踪）", "Stash all including untracked"), "stash"));
    }

    private async void NewBranchQuickClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null) await Execute(() => CreateRef(T("新建分支", "New branch"), "create"));
    }

    private async void CompareQuickClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null) await Execute(OpenComparePicker);
    }

    private async void AiClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null) await Execute(GenerateMessage);
    }

    private async void PreviewHistoryClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null && selectedChange != null)
            await Execute(() => OpenFileHistory(selectedChange.Path));
    }

    private async void PreviewBlameClicked(object sender, RoutedEventArgs args)
    {
        if (repo != null && selectedChange != null)
            await Execute(() => OpenBlame(selectedChange.Path));
    }

    private void PinBaseClicked(object sender, RoutedEventArgs args)
    {
        if (History.SelectedItem is not LogItem row)
        {
            Notice.Text = T("请先在提交历史中选择一条记录。", "Select a commit first.");
            return;
        }
        var c = row.Value;
        pinnedCompareBase = new CompareEndpoint("commit", c.Hash, $"{c.ShortHash}  {c.Subject}");
        Localize();
        Notice.Text = T($"已固定对比基准：{c.ShortHash}", $"Pinned compare base: {c.ShortHash}");
    }

    private async void CompareCommitsClicked(object sender, RoutedEventArgs args)
    {
        if (repo == null) return;
        if (pinnedCompareBase != null)
        {
            var target = History.SelectedItem is LogItem row && row.Value.Hash != pinnedCompareBase.Ref
                ? new CompareEndpoint("commit", row.Value.Hash, $"{row.Value.ShortHash}  {row.Value.Subject}")
                : CompareEndpoint.WorkingTree(T("当前工作区", "Working tree"));
            await Execute(() => ShowCompareResult(pinnedCompareBase, target, false));
        }
        else await Execute(OpenComparePicker);
    }

    private async void OpenTreeClicked(object sender, RoutedEventArgs args)
    {
        if (repo == null) return;
        var rev = History.SelectedItem is LogItem row ? row.Value.Hash : "HEAD";
        await Execute(() => OpenHistoricalTree(rev));
    }

    private async void LoadMoreHistoryClicked(object sender, RoutedEventArgs args)
    {
        if (repo == null) return;
        await Execute(async () =>
        {
            historyLimit += 200;
            commits = await repo.History(lifetime.Token, historyLimit);
            TabHistoryBtn.Content = T($"提交历史 ({commits.Length})", $"History ({commits.Length})");
            LoadMoreHistoryBtn.Visibility = commits.Length >= historyLimit ? Visibility.Visible : Visibility.Collapsed;
            Populate();
        });
    }

    private void SetControlsEnabled(bool enabled)
    {
        Tabs.IsHitTestVisible = enabled;
        SidebarGroups.IsHitTestVisible = enabled;
        RefreshButton.IsEnabled = enabled && repo != null;
        PullButton.IsEnabled = PushButton.IsEnabled = FetchButton.IsEnabled = StashButton.IsEnabled = enabled && repo != null;
        BranchButton.IsEnabled = CompareQuickButton.IsEnabled = MoreToolsButton.IsEnabled = enabled && repo != null;
        Message.IsEnabled = History.IsEnabled = enabled;
        ChangesListHost.IsHitTestVisible = enabled;
        UpdateActions();
    }

    private async Task Execute(Func<Task> action)
    {
        if (busy) return;
        busy = true;
        SetControlsEnabled(false);
        Spinner.IsActive = true;
        try { await action(); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { Notice.Text = ex.Message; }
        finally
        {
            busy = false;
            Spinner.IsActive = false;
            SetControlsEnabled(true);
        }
    }

    private async Task Load(Repository candidate)
    {
        var token = lifetime.Token;
        bool switching = repo?.Root != candidate.Root;
        if (switching) historyLimit = 200;
        var status = await candidate.Status(token);
        var log = await candidate.History(token, historyLimit);
        operation = await candidate.Operation(token);
        token.ThrowIfCancellationRequested();
        if (switching)
        {
            SaveDraft();
            pinnedCompareBase = null;
            selectedCommitHash = null;
            previousSelectedCommitHash = null;
            jumpedCommit = null;
            AmendCheck.IsChecked = false;
            Message.Text = State.Remember(candidate.Root).Draft;
            Filter.Text = "";
            HistoryFilter.Text = "";
        }
        repo = candidate;
        snapshot = status;
        commits = log;
        var displayName = State.Remember(repo.Root).Name;
        Title = $"GitX  —  {displayName}";
        RepoAvatar.Content = GitXPalette.CreateRepoAvatar(displayName, 36);
        RepoName.Text = displayName;
        RepoBranchText.Text = status.Branch;
        RepoPath.Text = repo.Root;
        var total = status.Changes.Select(c => c.Path).Distinct().Count();
        repoSummaries[repo.Root] = new RepoSummary(repo.Root, true, status.Branch, total,
            status.Changes.Count(c => c.Conflict),
            repoSummaries.GetValueOrDefault(repo.Root)?.Ahead ?? 0,
            repoSummaries.GetValueOrDefault(repo.Root)?.Behind ?? 0,
            log.FirstOrDefault()?.Subject ?? "",
            log.FirstOrDefault()?.Timestamp ?? 0);
        TabChangesBtn.Content = T($"文件状态 ({total})", $"Changes ({total})");
        TabHistoryBtn.Content = T($"提交历史 ({log.Length})", $"History ({log.Length})");
        LoadMoreHistoryBtn.Visibility = log.Length >= historyLimit ? Visibility.Visible : Visibility.Collapsed;
        var dark = IsDark;
        if (operation != null || status.Changes.Any(c => c.Conflict))
        {
            int conflicts = status.Changes.Count(c => c.Conflict);
            RepoStatusPill.Background = GitXPalette.ChangeSoftBrush('U', dark);
            RepoStatusText.Foreground = GitXPalette.ChangeBrush('U', dark);
            RepoStatusText.Text = $"{operation ?? "conflict"} · {conflicts} " + T("冲突", "conflicts");
            Notice.Text = operation + T($"   {conflicts} 个冲突 · 请从右上「···」冲突菜单继续或中止", $"   {conflicts} conflicts · Open More → Conflicts");
        }
        else if (total > 0)
        {
            RepoStatusPill.Background = GitXPalette.GetBrush(Color.FromArgb(dark ? (byte)42 : (byte)28, 0xF0, 0x6A, 0x4E));
            RepoStatusText.Foreground = GitXPalette.GetBrush(dark ? Color.FromArgb(255, 0xFB, 0x92, 0x3C) : Color.FromArgb(255, 0xD9, 0x4E, 0x3B));
            RepoStatusText.Text = T($"{total} 处未提交改动", $"{total} uncommitted");
            Notice.Text = T($"{total} 个变更文件   ·   最近 {log.Length} 条提交", $"{total} changed files   ·   {log.Length} recent commits");
        }
        else
        {
            RepoStatusPill.Background = GitXPalette.ChangeSoftBrush('A', dark);
            RepoStatusText.Foreground = GitXPalette.ChangeBrush('A', dark);
            RepoStatusText.Text = T("✓ 工作区干净", "✓ Clean");
            Notice.Text = T($"工作区干净   ·   最近 {log.Length} 条提交", $"Clean working tree   ·   {log.Length} recent commits");
        }
        SetTopMode("workspace", refresh: false);
        SetWorkspaceTab(workspaceTab, refresh: false);
        ApplyHistoryLayout();
        UpdateAmbientCanvas();
        if (switching)
        {
            ActivateTab(candidate.Root);
            await Watch(candidate);
        }
        else
        {
            DrawTabs();
            RenderSidebar();
        }
        if (branchDrawerVisible) await RenderBranchDrawer();
        else BranchDrawerHost.Children.Clear();
        if (workspaceTab == "branches") await RenderBranchesView();
        else if (workspaceTab == "stats") await LoadStatsInto(RepoStatsHost, false);
        else Populate();
    }

    private void FilterChanged(object sender, TextChangedEventArgs args)
    {
        if (snapshot != null) Populate();
    }

    private void HistoryFilterChanged(object sender, TextChangedEventArgs args)
    {
        if (snapshot != null) Populate();
    }

    private void Populate()
    {
        if (snapshot == null || topMode != "workspace") return;
        updating = true;
        if (workspaceTab == "changes")
        {
            RenderChangesList();
            updating = false;
            ShowSelection();
            return;
        }
        if (workspaceTab == "history")
        {
            var dark = IsDark;
            string histQuery = HistoryFilter.Text.Trim();
            bool HistMatches(string s) => s.Contains(histQuery, StringComparison.OrdinalIgnoreCase);
            string? lastCommit = (History.SelectedItem as LogItem)?.Value.Hash ?? selectedCommitHash;
            int maxLane = 0;
            foreach (var c in commits)
            {
                if (c.Lane > maxLane) maxLane = c.Lane;
                foreach (var e in c.Through) { if (e.From > maxLane) maxLane = e.From; if (e.To > maxLane) maxLane = e.To; }
                foreach (var e in c.Incoming) { if (e.From > maxLane) maxLane = e.From; if (e.To > maxLane) maxLane = e.To; }
                foreach (var e in c.Outgoing) { if (e.From > maxLane) maxLane = e.From; if (e.To > maxLane) maxLane = e.To; }
            }
            double graphWidth = histQuery.Length == 0 ? Math.Clamp(24 + (maxLane + 1) * 14, 68, 168) : 32;
            double spacing = histQuery.Length == 0
                ? (maxLane <= 0 ? 14 : Math.Clamp((graphWidth - 24.0) / maxLane, 11.0, 15.0))
                : 0;
            ColGraphCol.Width = new GridLength(graphWidth);
            var matched = commits
                .Where(c => HistMatches(c.Subject) || HistMatches(c.Author) || HistMatches(c.Hash))
                .Select(c => new LogItem(c, spacing, graphWidth, dark)).ToList();
            if (jumpedCommit != null)
            {
                if (histQuery.Length == 0 && commits.Any(c => c.Hash == jumpedCommit.Hash))
                {
                    jumpedCommit = null;
                }
                else if (!matched.Any(r => r.Value.Hash == jumpedCommit.Hash))
                {
                    var pinnedCommit = new Commit(jumpedCommit.Hash, jumpedCommit.ShortHash, jumpedCommit.Subject,
                        jumpedCommit.Author, jumpedCommit.Timestamp, 0, jumpedCommit.Color, [], [], [], jumpedCommit.Refs);
                    matched.Insert(0, new LogItem(pinnedCommit, 0, graphWidth, dark));
                }
            }
            var histRows = matched.ToArray();
            History.ItemsSource = histRows;
            var selected = histRows.FirstOrDefault(r => r.Value.Hash == lastCommit) ?? histRows.FirstOrDefault();
            History.SelectedItem = selected;
            selectedCommitHash = selected?.Value.Hash;
            updating = false;
            ShowSelectedCommitDetails();
            return;
        }
        updating = false;
    }

    private void HistorySelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (!updating && snapshot != null)
        {
            var nextHash = (History.SelectedItem as LogItem)?.Value.Hash;
            if (nextHash != selectedCommitHash)
                previousSelectedCommitHash = selectedCommitHash;
            selectedCommitHash = nextHash;
            if (jumpedCommit != null && nextHash != null && nextHash != jumpedCommit.Hash)
                jumpedCommit = null;
            ShowSelectedCommitDetails();
        }
    }

    private async void CommitTabChangedClicked(object sender, RoutedEventArgs args)
    {
        commitTreeMode = false;
        UpdateNavButtonStyles();
        await LoadCommitFilesList();
    }

    private async void CommitTabTreeClicked(object sender, RoutedEventArgs args)
    {
        commitTreeMode = true;
        UpdateNavButtonStyles();
        await LoadCommitFilesList();
    }

    private async void ShowSelectedCommitDetails()
    {
        var commit = (History.SelectedItem as LogItem)?.Value;
        CommitDiffLines.ItemsSource = null;
        CommitDiffScroll.ChangeView(0, 0, null, true);
        if (repo == null || commit == null)
        {
            bool filtered = HistoryFilter.Text.Trim().Length > 0;
            CommitDetailSubject.Text = filtered
                ? T("当前筛选无匹配提交", "No matching commits")
                : T("选择一条提交查看详情", "Select a commit");
            CommitDetailMeta.Text = "";
            CommitTabChangedBtn.Content = T("本次变更", "Changed");
            CommitDiffTitle.Text = T("差异预览", "Diff");
            CommitDiffHint.Text = filtered
                ? T("当前筛选条件没有匹配的提交", "No commits match the active filter")
                : "";
            CommitFilesList.Items.Clear();
            UpdateBackToSplitVisibility();
            return;
        }
        CommitDetailSubject.Text = commit.Subject;
        var dt = commit.Timestamp is >= -62135596800 and <= 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds(commit.Timestamp).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "";
        CommitDetailMeta.Text = $"{commit.ShortHash}   {commit.Author}   {dt}";
        UpdateBackToSplitVisibility();
        await LoadCommitFilesList();
    }

    private async Task LoadCommitFilesList()
    {
        var commit = (History.SelectedItem as LogItem)?.Value;
        CommitFilesList.Items.Clear();
        if (repo == null || commit == null) return;
        commitPreview?.Cancel();
        using var req = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        commitPreview = req;
        CommitDiffHint.Text = T("正在载入…", "Loading…");
        UpdateBackToSplitVisibility();
        try
        {
            if (commitTreeMode)
            {
                var tree = await repo.Tree(commit.Hash, req.Token);
                req.Token.ThrowIfCancellationRequested();
                foreach (var entry in tree.Take(500))
                {
                    var size = entry.Size.HasValue ? $" ({FormatBytes(entry.Size.Value)})" : "";
                    CommitFilesList.Items.Add(new ListViewItem
                    {
                        Content = new TextBlock { Text = entry.Path + size, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis },
                        Tag = entry
                    });
                }
                CommitDiffTitle.Text = $"{commit.ShortHash}  ·  " + T($"完整文件树 ({tree.Length})", $"File tree ({tree.Length})");
                CommitDiffHint.Text = T("点击文件查看历史源码或与工作区对比", "Select a file to inspect");
                CommitDiffLines.ItemsSource = null;
                UpdateBackToSplitVisibility();
            }
            else
            {
                var files = await repo.CommitFiles(commit.Hash, req.Token);
                req.Token.ThrowIfCancellationRequested();
                CommitTabChangedBtn.Content = T($"本次变更 ({files.Length})", $"Changed ({files.Length})");
                var dark = IsDark;
                foreach (var f in files)
                {
                    var row = new Grid { ColumnSpacing = 8, Padding = new Thickness(0, 2, 0, 2) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    var code = f.Status.Length > 0 ? f.Status[0] : 'M';
                    var badge = GitXPalette.CreatePillBadge(f.Status, GitXPalette.ChangeColor(code, dark),
                        Color.FromArgb(dark ? (byte)42 : (byte)28, GitXPalette.ChangeColor(code, dark).R,
                            GitXPalette.ChangeColor(code, dark).G, GitXPalette.ChangeColor(code, dark).B), 10);
                    Grid.SetColumn(badge, 0);
                    var label = new TextBlock
                    {
                        Text = f.OldPath != null ? $"{f.OldPath} → {f.Path}" : f.Path,
                        FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(label, 1);
                    var statText = f.IsBinary ? "Bin" : $"+{f.Additions} -{f.Deletions}";
                    var stat = new TextBlock
                    {
                        Text = statText, FontSize = 10.5, FontFamily = GitXPalette.MonoFont,
                        Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(stat, 2);
                    row.Children.Add(badge);
                    row.Children.Add(label);
                    row.Children.Add(stat);
                    CommitFilesList.Items.Add(new ListViewItem { Content = row, Tag = f });
                }
                if (files.Length > 0) CommitFilesList.SelectedIndex = 0;
                else
                {
                    var fullDiff = await repo.Preview(commit, req.Token);
                    req.Token.ThrowIfCancellationRequested();
                    CommitDiffTitle.Text = commit.ShortHash;
                    CommitDiffHint.Text = fullDiff.Length == 0 ? T("没有可预览的差异", "No diff available") : "";
                    CommitDiffLines.ItemsSource = fullDiff.Select(l => new LineItem(l)).ToArray();
                    UpdateBackToSplitVisibility();
                }
            }
        }
        catch (OperationCanceledException) when (req.IsCancellationRequested) { }
        catch (Exception ex) { if (!req.IsCancellationRequested) { CommitDiffHint.Text = ex.Message; UpdateBackToSplitVisibility(); } }
        finally { if (commitPreview == req) commitPreview = null; }
    }

    private async void CommitFileSelected(object sender, SelectionChangedEventArgs args)
    {
        var commit = (History.SelectedItem as LogItem)?.Value;
        if (repo == null || commit == null || CommitFilesList.SelectedItem is not ListViewItem item) return;
        commitPreview?.Cancel();
        using var req = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        commitPreview = req;
        CommitDiffLines.ItemsSource = null;
        CommitDiffScroll.ChangeView(0, 0, null, true);
        CommitDiffHint.Text = T("正在载入…", "Loading…");
        UpdateBackToSplitVisibility();
        try
        {
            if (item.Tag is CompareFile cf)
            {
                var diff = await repo.PreviewCommitFile(commit.Hash, cf.Path, cf.OldPath, req.Token);
                req.Token.ThrowIfCancellationRequested();
                CommitDiffTitle.Text = cf.OldPath != null ? $"{cf.OldPath} → {cf.Path}" : cf.Path;
                CommitDiffHint.Text = diff.Length == 0 ? T("没有可预览的差异", "No diff available") : "";
                CommitDiffLines.ItemsSource = diff.Select(l => new LineItem(l)).ToArray();
                UpdateBackToSplitVisibility();
            }
            else if (item.Tag is TreeEntry te)
            {
                var blob = await repo.ReadFileAt(commit.Hash, te.Path, token: req.Token);
                req.Token.ThrowIfCancellationRequested();
                CommitDiffTitle.Text = $"{te.Path}  ({FormatBytes(blob.ByteSize)})";
                if (blob.IsBinary)
                {
                    CommitDiffHint.Text = T("二进制文件，无法作为文本预览", "Binary file");
                }
                else
                {
                    var lines = blob.Text.Split('\n').Take(2000)
                        .Select((t, i) => new LineItem(new DiffLine("context", t.TrimEnd('\r'), i + 1, i + 1))).ToArray();
                    CommitDiffHint.Text = lines.Length == 0 ? T("空文件", "Empty file") : "";
                    CommitDiffLines.ItemsSource = lines;
                }
                UpdateBackToSplitVisibility();
            }
        }
        catch (OperationCanceledException) when (req.IsCancellationRequested) { }
        catch (Exception ex) { if (!req.IsCancellationRequested) { CommitDiffHint.Text = ex.Message; UpdateBackToSplitVisibility(); } }
        finally { if (commitPreview == req) commitPreview = null; }
    }

    private async void ShowSelection()
    {
        UpdateActions();
        preview?.Cancel();
        preview = null;
        Lines.ItemsSource = null;
        DiffScroll.ChangeView(0, 0, null, true);
        var change = selectedChange;
        PreviewTitle.Text = change?.Label ?? T("差异预览", "Diff preview");
        PreviewHistoryBtn.IsEnabled = PreviewBlameBtn.IsEnabled = change != null && !change.Conflict;
        if (repo == null || change == null)
        {
            PreviewHint.Text = T("选择左侧文件以查看差异", "Select a file to view its diff");
            return;
        }
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        preview = request;
        PreviewHint.Text = T("正在载入…", "Loading…");
        try
        {
            var lines = await repo.Preview(change, request.Token);
            request.Token.ThrowIfCancellationRequested();
            PreviewHint.Text = lines.Length == 0 ? T("没有可预览的差异", "No diff available") : "";
            Lines.ItemsSource = lines.Select(line => new LineItem(line)).ToArray();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) { if (!request.IsCancellationRequested) PreviewHint.Text = ex.Message; }
        finally { if (preview == request) preview = null; }
    }

    private void MessageChanged(object sender, TextChangedEventArgs args)
    {
        if (snapshot != null) UpdateActions();
    }

    private void ClearMessageClicked(object sender, RoutedEventArgs args)
    {
        if (repo == null) return;
        Message.Text = "";
        ActiveProject.Draft = "";
        Save();
        UpdateActions();
    }

    private async void AmendCheckChanged(object sender, RoutedEventArgs args)
    {
        if (AmendCheck.IsChecked == true && repo != null && string.IsNullOrWhiteSpace(Message.Text))
        {
            try
            {
                var lastMsg = await repo.LastCommitMessage(lifetime.Token);
                if (AmendCheck.IsChecked == true && string.IsNullOrWhiteSpace(Message.Text) && lastMsg.Length > 0)
                    Message.Text = lastMsg;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        }
        UpdateActions();
    }

    private void UpdateActions()
    {
        if (snapshot == null) return;
        var change = selectedChange;
        ClearMessageBtn.IsEnabled = !busy && !string.IsNullOrEmpty(Message.Text);
        StageButton.Content = change?.Staged == true ? T("取消暂存", "Unstage") : T("暂存", "Stage");
        StageButton.IsEnabled = !busy && change is { Conflict: false };
        AmendCheck.IsEnabled = !busy && !snapshot.Unborn;
        CommitPushCheck.IsEnabled = !busy;
        bool amend = AmendCheck.IsChecked == true && !snapshot.Unborn;
        int count = snapshot.Changes.Count(c => c.Staged);
        bool blocked = snapshot.Changes.Any(c => c.Staged && ActiveProject.IsProtected(c));
        CommitButton.Content = blocked
            ? T("请取消暂存受保护文件", "Unstage protected")
            : amend
                ? T($"修订提交 ({count})", $"Amend ({count})")
                : T($"提交 ({count})", $"Commit ({count})");
        CommitButton.IsEnabled = !blocked && !busy && (count > 0 || amend) && !string.IsNullOrWhiteSpace(Message.Text)
            && !snapshot.Changes.Any(c => c.Conflict);
    }

    private async void StageClicked(object sender, RoutedEventArgs args)
    {
        if (repo == null || selectedChange == null) return;
        var target = selectedChange;
        await Execute(async () =>
        {
            await repo.ToggleStage(target);
            await Load(repo);
        });
    }

    private async void CommitClicked(object sender, RoutedEventArgs args)
    {
        if (repo == null || snapshot == null) return;
        await Execute(async () =>
        {
            bool amend = AmendCheck.IsChecked == true && !snapshot.Unborn;
            bool pushAfter = CommitPushCheck.IsChecked == true;
            var stagedLabels = snapshot.Changes.Where(c => c.Staged).Select(c => c.Label).ToArray();
            var notes = new List<string> { Message.Text };
            if (amend && pushAfter)
                notes.Add(T("ℹ 将修订最近一次提交，并使用 --force-with-lease 安全推送到远端。",
                    "ℹ Will amend the latest commit and push with --force-with-lease."));
            else if (amend)
                notes.Add(T("ℹ 将修订当前分支最近一次提交（Amend）。", "ℹ Will amend the latest commit on the current branch."));
            else if (pushAfter)
                notes.Add(T("ℹ 提交成功后将自动推送到远端分支。", "ℹ Will automatically push to remote after committing."));
            if (stagedLabels.Length > 0)
                notes.Add(string.Join("\n", stagedLabels));

            var title = amend
                ? (pushAfter ? T("修订提交并推送？", "Amend & Push?") : T("修订最近一次提交？", "Amend last commit?"))
                : (pushAfter ? T("提交并推送？", "Commit & Push?") : T("提交全部暂存文件？", "Commit all staged files?"));
            var dialog = new ContentDialog
            {
                XamlRoot = Shell.XamlRoot,
                RequestedTheme = Shell.RequestedTheme,
                Title = title,
                Content = new ScrollViewer
                {
                    MaxHeight = 260,
                    Content = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Text = string.Join("\n\n", notes)
                    }
                },
                PrimaryButtonText = amend ? T("修订提交", "Amend") : T("提交", "Commit"),
                CloseButtonText = T("取消", "Cancel")
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (snapshot.Changes.Any(c => c.Staged && ActiveProject.IsProtected(c))) return;
            await repo.CommitStaged(Message.Text, snapshot, amend);
            Message.Text = "";
            AmendCheck.IsChecked = false;
            string? pushNotice = null;
            if (pushAfter)
            {
                var remotes = await repo.Names("remote", lifetime.Token);
                if (remotes.Length == 0)
                    pushNotice = T("已提交，但当前仓库未配置远程仓库，已跳过推送。", "Committed, but no remote is configured.");
                else
                {
                    var plan = await repo.PreparePush(lifetime.Token);
                    if (plan.NeedsChoice)
                        await ChoosePushDestination(plan);
                    else
                    {
                        var remote = remotes.Contains(plan.PushRemote) ? plan.PushRemote
                            : (remotes.Contains("origin") ? "origin" : remotes[0]);
                        await repo.Push(plan, PushDestination.Normal, tags: false, lease: amend, remote);
                    }
                }
            }
            await Load(repo);
            if (pushNotice != null) Notice.Text = pushNotice;
        });
    }
}
