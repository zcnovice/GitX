using GitX.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private static string BranchFailure(Exception error)
    {
        if (error.Message.Contains("would be overwritten", StringComparison.OrdinalIgnoreCase))
            return T("切换会覆盖本地修改。请先提交或贮藏，或关闭「创建后立即切换」。",
                "Checkout would overwrite local changes. Commit, stash, or disable switching after creation.");
        return error.Message;
    }

    private async Task NewBranchDialog(string? remoteLabel = null, string? commit = null, bool selectRemote = false)
    {
        var current = repo!;
        var token = lifetime.Token;
        var catalog = await current.Branches(token);
        var trees = await current.Worktrees(token);
        var lastFetch = await current.LastFetch(token);
        var selected = catalog.Tracking.FirstOrDefault(b => b.Label == remoteLabel);
        if (remoteLabel != null && selected == null)
            throw new InvalidOperationException(T("所选远程分支已失效，请刷新。", "Remote branch unavailable. Refresh and retry."));
        string mode = selected != null || selectRemote ? "remote" : commit != null ? "commit" : "current";
        string suggested = selected?.Name ?? "";
        string? resolved = null;
        bool working = false, closed = false, refresh = false;
        string? openTree = null;
        CancellationTokenSource? validation = null;

        var dialog = new ContentDialog
        {
            PrimaryButtonText = T("创建分支", "Create Branch"), CloseButtonText = T("取消", "Cancel"),
            IsPrimaryButtonEnabled = false
        };
        ConfigureSheetDialog(dialog, 540);
        var name = new TextBox { Text = suggested, PlaceholderText = "feat/demo" };
        var track = new CheckBox { Content = T("跟踪远程分支", "Track remote"), IsChecked = true };
        var checkout = new CheckBox { Content = T("创建后立即切换", "Switch after creating"), IsChecked = true };
        var fetch = new CheckBox { Content = T("创建前抓取此分支的最新提交", "Fetch latest tip before creating") };
        var fetchButton = new Button { Content = T("刷新分支", "Fetch branches") };
        var fetched = Note("");
        var remote = Choices("", catalog.Remotes, Array.IndexOf(catalog.Remotes, selected?.Remote ?? "origin"));
        remote.Header = null;
        var search = new TextBox { PlaceholderText = T("搜索远程分支、提交哈希或标题", "Search branches, hashes or subjects") };
        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = T("选择远程分支", "Select remote branch") };
        var remoteFields = Form(remote, search, picker,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { fetchButton, fetched } }, fetch);
        var hash = new TextBox { Text = commit ?? "", PlaceholderText = T("输入提交哈希", "Commit hash") };
        var recent = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = T("最近提交", "Recent commits"),
            ItemsSource = commits.Take(100).Select(c => $"{c.ShortHash}  {c.Subject}").ToArray() };
        var commitFields = Form(hash, recent);
        var previewText = Note("");
        previewText.MaxLines = 2;
        previewText.TextTrimming = TextTrimming.CharacterEllipsis;
        var existing = new StackPanel { Spacing = 6 };
        var segments = new Border();
        var fields = Form(segments, remoteFields, commitFields, previewText,
            SheetFieldRow(T("本地分支名称", "Local branch name"), name), existing,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Children = { track, checkout } });
        var warning = SheetWarningBanner(out var message);
        message.MaxLines = 4;
        var progress = new ProgressBar { IsIndeterminate = true, Visibility = Visibility.Collapsed };
        var scroller = new ScrollViewer { MaxHeight = Math.Clamp(Shell.ActualHeight - 340, 175, 460), Content = fields };
        dialog.Content = Form(SheetHeader(T("新建分支", "New Branch"), Path.GetFileName(current.Root),
            "\uE8B7", GitXPalette.AccentBrush(IsDark).Color),
            scroller,
            warning, progress);

        string LocalName() => name.Text.Trim();
        void Warn(string? text)
        {
            SetSheetWarning(warning, message, text);
            ToolTipService.SetToolTip(message, text);
        }

        async Task Perform(Func<Task> action, bool finish = true)
        {
            if (working || closed) return;
            working = true;
            validation?.Cancel();
            dialog.IsPrimaryButtonEnabled = scroller.IsEnabled = false;
            progress.Visibility = Visibility.Visible;
            Warn(null);
            bool succeeded = false;
            try { await action(); succeeded = true; }
            catch (Exception ex) { Warn(BranchFailure(ex)); }
            finally
            {
                working = false;
                scroller.IsEnabled = true;
                progress.Visibility = Visibility.Collapsed;
            }
            if (closed) return;
            if (succeeded && finish)
            {
                refresh = true;
                dialog.Hide();
            }
            else Validate(keepWarning: !succeeded);
        }

        void ExistingBranches()
        {
            existing.Children.Clear();
            if (mode != "remote" || selected is not { } source) return;
            var candidates = catalog.Candidates(source, LocalName());
            if (candidates.Length == 0) return;
            var rename = new Button { Content = T("使用其他名称", "Use another name") };
            rename.Click += (_, _) => { name.Text = ""; name.Focus(FocusState.Programmatic); };
            existing.Children.Add(rename);
            foreach (var local in candidates)
            {
                var tree = trees.FirstOrDefault(t => !t.Stale && t.Branch == local.Name);
                var upstream = local.Upstream?.StartsWith("refs/remotes/") == true ? local.Upstream["refs/remotes/".Length..]
                    : local.Upstream ?? T("未设置上游", "No upstream");
                existing.Children.Add(Note($"{local.Name}  →  {upstream}"));
                if (local.Upstream != null && local.Upstream != source.FullRef)
                    existing.Children.Add(Note(T("已跟踪其他上游，切换会保留原跟踪关系。", "Switching keeps the existing upstream.")));
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                if (local.Upstream == null)
                {
                    var link = new Button { Content = T("仅设置跟踪", "Set upstream only") };
                    link.Click += async (_, _) => await Perform(() => current.SetMissingUpstream(local, source));
                    actions.Children.Add(link);
                }
                if (local.Current) actions.Children.Add(Note(T("当前分支", "Current branch")));
                else
                {
                    var activate = new Button { Content = tree == null ? T("切换", "Switch") : T("前往工作树", "Open worktree") };
                    activate.Click += async (_, _) => await Perform(async () =>
                    {
                        if (tree == null) await current.Action("switch", local.Name);
                        else openTree = tree.Path;
                    });
                    actions.Children.Add(activate);
                }
                existing.Children.Add(actions);
            }
        }

        async void Validate(bool keepWarning = false)
        {
            if (closed || working) return;
            validation?.Cancel();
            var pending = CancellationTokenSource.CreateLinkedTokenSource(token);
            validation = pending;
            dialog.IsPrimaryButtonEnabled = false;
            if (!keepWarning) Warn(null);
            resolved = null;
            var value = LocalName();
            var head = catalog.Local.FirstOrDefault(b => b.Current);
            var start = mode == "current" ? head : selected;
            previewText.Text = mode == "commit" ? "" : start == null
                ? mode == "current" ? snapshot!.Branch : ""
                : $"{start.Label}  ·  {start.Hash[..8]}  {start.Subject}";
            try
            {
                await Task.Delay(180, pending.Token);
                if (mode == "commit")
                {
                    if (hash.Text.Trim().Length == 0) return;
                    var tip = await current.BranchCommit(hash.Text.Trim(), pending.Token);
                    pending.Token.ThrowIfCancellationRequested();
                    resolved = tip.Hash;
                    previewText.Text = $"{tip.Hash[..8]}  {tip.Subject}";
                }
                if (value.Length == 0) return;
                await current.ValidateBranchName(value, catalog.Local.Select(b => b.Name), pending.Token);
                if (!pending.IsCancellationRequested && (mode != "remote" || selected != null))
                    dialog.IsPrimaryButtonEnabled = true;
            }
            catch (OperationCanceledException) when (pending.IsCancellationRequested) { }
            catch (Exception ex) { if (!pending.IsCancellationRequested && !keepWarning) Warn(ex.Message); }
            finally
            {
                if (validation == pending) validation = null;
                pending.Dispose();
            }
        }

        void ShowMode(string key)
        {
            mode = key;
            segments.Child = SheetSegmentedControl([
                ("current", T("当前分支", "Current")), ("remote", T("远程分支", "Remote")), ("commit", T("指定提交", "Commit"))
            ], mode, ShowMode);
            remoteFields.Visibility = track.Visibility = mode == "remote" ? Visibility.Visible : Visibility.Collapsed;
            commitFields.Visibility = mode == "commit" ? Visibility.Visible : Visibility.Collapsed;
            ExistingBranches();
            Validate();
        }

        BranchRef[] results = [];
        bool filtering = false;
        void Filter()
        {
            var query = search.Text.Trim();
            results = catalog.Tracking.Where(b => b.Remote == (remote.SelectedItem as string) &&
                (b.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || b.Hash.Contains(query, StringComparison.OrdinalIgnoreCase)
                || b.Subject.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
            filtering = true;
            picker.ItemsSource = results.Select(b => $"{b.Name}   {b.Hash[..8]}  {b.Subject}").ToArray();
            picker.SelectedIndex = Array.FindIndex(results, b => b.FullRef == selected?.FullRef);
            picker.PlaceholderText = results.Length == 0 ? T("没有匹配结果", "No matches") : T("选择远程分支", "Select remote branch");
            filtering = false;
            SelectBranch(picker.SelectedIndex);
            fetchButton.IsEnabled = remote.SelectedIndex >= 0;
            fetched.Text = lastFetch == null ? T("暂无抓取记录", "No fetch recorded")
                : T($"仓库最近抓取 {lastFetch:g}", $"Last fetch {lastFetch:g}");
        }
        void SelectBranch(int index)
        {
            selected = index < 0 || index >= results.Length ? null : results[index];
            if (LocalName().Length == 0 || LocalName() == suggested) name.Text = selected?.Name ?? "";
            suggested = selected?.Name ?? "";
            ExistingBranches();
            Validate();
        }
        async Task RefreshRemote(BranchRef? branch)
        {
            if (remote.SelectedItem is not string remoteName) return;
            await current.FetchBranches(remoteName, token, branch);
            refresh = true;
            lastFetch = await current.LastFetch(token);
            catalog = await current.Branches(token);
            if (branch != null) search.Text = "";
            Filter();
        }

        remote.SelectionChanged += (_, _) => { search.Text = ""; Filter(); };
        search.TextChanged += (_, _) => Filter();
        picker.SelectionChanged += (_, _) => { if (!filtering) SelectBranch(picker.SelectedIndex); };
        recent.SelectionChanged += (_, _) => { if (recent.SelectedIndex >= 0) hash.Text = commits[recent.SelectedIndex].Hash; };
        name.TextChanged += (_, _) => { ExistingBranches(); Validate(); };
        hash.TextChanged += (_, _) => Validate();
        fetchButton.Click += async (_, _) => await Perform(() => RefreshRemote(null), finish: false);
        dialog.Closing += (_, args) => args.Cancel = working;
        dialog.PrimaryButtonClick += async (_, args) =>
        {
            args.Cancel = true;
            if (!dialog.IsPrimaryButtonEnabled) return;
            var source = mode == "remote" ? selected : null;
            var pinned = mode == "commit" ? resolved : null;
            var branchName = LocalName();
            await Perform(async () =>
            {
                if (source != null && fetch.IsChecked == true)
                {
                    await RefreshRemote(source);
                    if (selected?.FullRef != source.FullRef)
                        throw new InvalidOperationException(T("分支已失效，请重新选择。", "Branch unavailable. Select again."));
                }
                await current.CreateBranch(branchName, checkout.IsChecked == true, source, track.IsChecked == true, pinned);
            });
        };
        Filter();
        ShowMode(mode);
        try { await dialog.ShowAsync(); }
        finally { closed = true; validation?.Cancel(); }
        if (openTree != null) await Switch(openTree);
        else if (refresh) await Load(current);
    }
}
