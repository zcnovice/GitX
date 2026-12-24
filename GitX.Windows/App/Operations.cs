using GitX.Client;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private async Task RunGit(Func<Task> operation)
    {
        var current = repo!;
        try { await operation(); }
        catch
        {
            // Merge, pull and cherry-pick can fail after changing the worktree.
            try { await Load(current); } catch { QueueRefresh(); }
            throw;
        }
        await Load(current);
    }

    private async Task CreateRepository(bool clone)
    {
        var dark = IsDark;
        var dialog = new ContentDialog
        {
            PrimaryButtonText = clone ? T("开始克隆", "Clone") : T("创建仓库", "Create Repository"),
            CloseButtonText = T("取消", "Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };
        ConfigureSheetDialog(dialog, 540);

        var root = new StackPanel { Spacing = 12, MinWidth = 500 };
        root.Children.Add(clone
            ? SheetHeader(
                T("从 URL 克隆仓库", "Clone Repository from URL"),
                T("支持 HTTPS、SSH 或本地路径，克隆完成后自动加入列表", "Supports HTTPS, SSH or local path; automatically added after cloning"),
                "\uE896", Windows.UI.Color.FromArgb(255, 0x3B, 0x82, 0xF6))
            : SheetHeader(
                T("新建本地 Git 仓库", "Initialize Local Git Repository"),
                T("在指定目录初始化 Git 仓库并自动加入 GitX", "Initialize a new Git repository and add it to GitX"),
                "\uE8F4", Windows.UI.Color.FromArgb(255, 0x10, 0xB9, 0x81)));

        var urlBox = new TextBox
        {
            PlaceholderText = "https://github.com/user/repo.git",
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            CornerRadius = new CornerRadius(8), FontSize = 12.5
        };
        var parentBox = new TextBox
        {
            Text = DefaultWorkspaceParent(),
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            CornerRadius = new CornerRadius(8), FontSize = 12
        };
        var browseBtn = new Button { Content = T("浏览…", "Browse…"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 6, 12, 6) };
        browseBtn.Click += async (_, _) =>
        {
            if (await Folder() is string folder) parentBox.Text = folder;
        };
        var parentGrid = new Grid { ColumnSpacing = 8 };
        parentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        parentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        parentGrid.Children.Add(parentBox);
        Grid.SetColumn(browseBtn, 1);
        parentGrid.Children.Add(browseBtn);

        var nameBox = new TextBox
        {
            PlaceholderText = clone ? T("默认自动从 URL 提取", "Auto-derived from URL") : T("例如：my-project", "e.g. my-project"),
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            CornerRadius = new CornerRadius(8), FontSize = 12.5
        };
        var previewText = new TextBlock
        {
            FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
            FontSize = 11, Foreground = GitXPalette.TextSecondary(dark),
            TextWrapping = TextWrapping.Wrap
        };
        var warningBanner = SheetWarningBanner(out var warningText);

        var fields = new List<UIElement>();
        if (clone) fields.Add(SheetFieldRow(T("仓库地址 (URL)", "Repository URL"), urlBox));
        fields.Add(SheetFieldRow(T("目标父目录", "Destination Parent Folder"), parentGrid));
        fields.Add(SheetFieldRow(clone ? T("文件夹名（可选）", "Folder Name (optional)") : T("仓库目录名", "Repository Folder Name"), nameBox));
        fields.Add(previewText);

        root.Children.Add(SheetCard([.. fields]));
        root.Children.Add(warningBanner);
        dialog.Content = root;

        string ResolvedLeaf() =>
            nameBox.Text.Trim().Length > 0 ? nameBox.Text.Trim()
            : clone ? Repository.DeriveRepoFolderName(urlBox.Text) : "";

        string? Validate()
        {
            var url = urlBox.Text.Trim();
            if (clone && url.Length == 0) return T("请输入仓库地址 (HTTPS / SSH / 本地路径)", "Enter a repository URL");
            var parent = parentBox.Text.Trim();
            if (parent.Length == 0 || !Path.IsPathFullyQualified(parent))
                return T("目标父目录必须是完整绝对路径", "Destination parent must be an absolute path");
            var leaf = ResolvedLeaf();
            if (leaf.Length == 0)
                return clone ? T("请填写文件夹名或检查 URL 格式", "Enter a folder name or check the URL") : T("请输入仓库目录名", "Enter a repository folder name");
            if (leaf is "." or ".." || Path.GetFileName(leaf) != leaf || leaf.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return T("文件夹名包含非法字符", "Folder name contains invalid characters");
            var dest = Path.Combine(parent, leaf);
            if (Directory.Exists(dest) || File.Exists(dest))
                return T($"目标路径已存在：{dest}", $"Destination already exists: {dest}");
            return null;
        }

        void Refresh()
        {
            var parent = parentBox.Text.Trim();
            var leaf = ResolvedLeaf();
            if (parent.Length > 0 && leaf.Length > 0)
            {
                var dest = Path.Combine(parent, leaf);
                previewText.Text = (clone ? T("将克隆至：", "Clone to: ") : T("将创建于：", "Create at: ")) + dest;
            }
            else
            {
                previewText.Text = clone ? T("填写 URL 和父目录后自动预览目标路径", "Full path preview appears here") : T("填写父目录和目录名后自动预览目标路径", "Full path preview appears here");
            }
            var err = Validate();
            SetSheetWarning(warningBanner, warningText, err);
            dialog.IsPrimaryButtonEnabled = err == null;
        }

        urlBox.TextChanged += (_, _) => Refresh();
        parentBox.TextChanged += (_, _) => Refresh();
        nameBox.TextChanged += (_, _) => Refresh();
        Refresh();

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var destPath = Path.Combine(parentBox.Text.Trim(), ResolvedLeaf());
        await Switch(await Repository.Create(destPath, clone ? urlBox.Text.Trim() : null, lifetime.Token));
    }

    private void GitMenus()
    {
        var sync = Menu(T("同步", "Sync"));
        Entry(sync, T("获取并清理远程引用", "Fetch and prune"), () => RunGit(() => repo!.Fetch(lifetime.Token)));
        Entry(sync, T("获取所有已打开仓库", "Fetch all open projects"), async () =>
        {
            var failures = new List<string>();
            foreach (var p in tabs)
            {
                try { await (await Repository.Open(p.Root, lifetime.Token)).Fetch(lifetime.Token); }
                catch (Exception ex) { failures.Add(p.Name + "  " + ex.Message); }
            }
            await Load(repo!);
            if (failures.Count > 0) Notice.Text = string.Join("\n", failures);
        });
        Entry(sync, T("拉取", "Pull"), () => Pull(false));
        Entry(sync, T("拉取并变基", "Pull with rebase"), () => Pull(true));
        Entry(sync, T("推送…", "Push…"), Push);
        Entry(sync, T("添加远程仓库", "Add remote"), AddRemoteDialog);

        var refs = Menu(T("分支与贮藏", "Branches"));
        void Choose(string zh, string en, string op, string kind = "local") =>
            Entry(refs, T(zh, en), () => ChooseRef(T(zh, en), op, kind));
        void New(string zh, string en, string op) =>
            Entry(refs, T(zh, en), () => CreateRef(T(zh, en), op));
        New("新建分支", "New branch", "create");
        Choose("切换本地分支", "Switch branch", "switch");
        Choose("跟踪远程分支", "Track remote branch", "track", "tracking");
        Choose("合并到当前分支", "Merge into current", "merge");
        Choose("删除已合并分支", "Delete merged branch", "delete");
        New("新建标签", "New tag", "tag");
        Choose("推送标签至 origin", "Push tag to origin", "publish", "tag");
        Choose("删除本地标签", "Delete local tag", "untag", "tag");
        New("贮藏全部（含未跟踪）", "Stash all including untracked", "stash");
        Choose("应用贮藏", "Apply stash", "apply", "stash");
        Choose("弹出贮藏", "Pop stash", "pop", "stash");
        Choose("丢弃贮藏", "Drop stash", "drop", "stash");
        var history = Menu(T("提交操作", "Commit"));
        void At(string zh, string en, string op) => Entry(history, T(zh, en), async () =>
        {
            if (!showingHistory || History.SelectedItem is not LogItem item)
                throw new InvalidOperationException(T("请先在提交历史中选择记录。", "Select a commit in History first."));
            var c = item.Value;
            var info = $"{c.ShortHash}  {c.Subject}\n{repo!.Root}";
            if (op == "hard") info += T("\n将永久丢弃本地已跟踪的更改。", "\nLocal tracked changes will be permanently lost.");
            if (await Ask(T(zh, en), Note(info), T(zh, en))) await RunGit(() => repo.Action(op, c.Hash));
        });
        At("拣选提交", "Cherry-pick", "pick");
        At("回退提交", "Revert", "revert");
        At("重置并保留暂存", "Reset soft", "soft");
        At("重置并取消暂存", "Reset mixed", "mixed");
        At("硬重置并丢弃更改", "Reset hard", "hard");
    }

    private async Task AddRemoteDialog()
    {
        if (repo == null) return;
        var dialog = new ContentDialog
        {
            PrimaryButtonText = T("添加远程", "Add Remote"),
            CloseButtonText = T("取消", "Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };
        ConfigureSheetDialog(dialog, 460);
        var nameBox = new TextBox { Text = "origin", FontFamily = new FontFamily("Consolas"), CornerRadius = new CornerRadius(8) };
        var urlBox = new TextBox { PlaceholderText = "https://github.com/user/repo.git", FontFamily = new FontFamily("Consolas"), CornerRadius = new CornerRadius(8) };
        var warn = SheetWarningBanner(out var warnText);
        var body = new StackPanel { Spacing = 12, MinWidth = 420 };
        body.Children.Add(SheetHeader(T("添加远程仓库", "Add Remote"), T("关联 HTTPS 或 SSH 远程地址用于拉取与推送", "Link an HTTPS or SSH remote for fetch and push"), "\uE753", Color.FromArgb(255, 0x06, 0xB6, 0xD4)));
        body.Children.Add(SheetCard(SheetFieldRow(T("远程名称", "Remote Name"), nameBox), SheetFieldRow("URL (HTTPS / SSH)", urlBox)));
        body.Children.Add(warn);
        dialog.Content = body;

        void Validate()
        {
            var n = nameBox.Text.Trim();
            var u = urlBox.Text.Trim();
            string? err = n.Length == 0 || n.Contains(' ') || n.StartsWith('-')
                ? T("请输入有效的远程名称（不含空格）", "Enter a valid remote name without spaces")
                : u.Length == 0 ? T("请输入远程仓库地址", "Enter a remote URL") : null;
            SetSheetWarning(warn, warnText, err);
            dialog.IsPrimaryButtonEnabled = err == null;
        }
        nameBox.TextChanged += (_, _) => Validate();
        urlBox.TextChanged += (_, _) => Validate();
        Validate();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunGit(() => repo.Action("remote", nameBox.Text.Trim(), urlBox.Text.Trim()));
    }

    private async Task CreateRef(string title, string operation)
    {
        if (repo == null) return;
        var dark = IsDark;
        string start = showingHistory && History.SelectedItem is LogItem item && operation != "stash" ? item.Value.Hash : "HEAD";

        if (operation == "stash")
        {
            var dialog = new ContentDialog
            {
                PrimaryButtonText = T("保存贮藏", "Save Stash"),
                CloseButtonText = T("取消", "Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };
            ConfigureSheetDialog(dialog, 460);
            var msgBox = new TextBox { PlaceholderText = T("例如：临时保存登录页样式", "e.g. WIP login page styles"), CornerRadius = new CornerRadius(8) };
            var untrackedToggle = new ToggleSwitch { IsOn = true };
            var body = new StackPanel { Spacing = 12, MinWidth = 420 };
            body.Children.Add(SheetHeader(T("保存贮藏 (Stash)", "Save Stash"), T("暂存当前工作区改动，随时可恢复", "Shelve current working tree changes for later"), "\uE7B8", Color.FromArgb(255, 0x8A, 0x63, 0xF2)));
            body.Children.Add(SheetCard(
                SheetFieldRow(T("贮藏说明（可选）", "Stash Message (optional)"), msgBox),
                SheetSwitchRow(T("包含未跟踪的文件 (-u)", "Include Untracked Files (-u)"), T("一并保存尚未 git add 的新建文件", "Also stash newly created untracked files"), untrackedToggle)));
            dialog.Content = body;
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await RunGit(() => repo.Stash(msgBox.Text, untrackedToggle.IsOn));
            return;
        }

        if (operation == "tag")
        {
            var dialog = new ContentDialog
            {
                PrimaryButtonText = T("创建标签", "Create Tag"),
                CloseButtonText = T("取消", "Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };
            ConfigureSheetDialog(dialog, 460);
            var badgeLabel = start == "HEAD"
                ? T("基于当前 HEAD", "At current HEAD")
                : T($"目标提交：{start[..Math.Min(8, start.Length)]}", $"Target commit: {start[..Math.Min(8, start.Length)]}");
            var badge = GitXPalette.CreatePillBadge(badgeLabel, Color.FromArgb(255, 0xD9, 0x6B, 0x27), Color.FromArgb(30, 0xF5, 0x9E, 0x0B), 10.5);
            var nameBox = new TextBox { PlaceholderText = T("例如：v1.0.0", "e.g. v1.0.0"), FontFamily = new FontFamily("Consolas"), CornerRadius = new CornerRadius(8) };
            var noteBox = new TextBox { PlaceholderText = T("留空则创建轻量标签", "Leave empty for a lightweight tag"), CornerRadius = new CornerRadius(8) };
            var warn = SheetWarningBanner(out var warnText);
            var body = new StackPanel { Spacing = 12, MinWidth = 420 };
            body.Children.Add(SheetHeader(T("新建标签 (Tag)", "New Tag"), "", "\uE8EC", Color.FromArgb(255, 0xF5, 0x9E, 0x0B), badge));
            body.Children.Add(SheetCard(
                SheetFieldRow(T("标签名称", "Tag Name"), nameBox),
                SheetFieldRow(T("附注信息（可选）", "Annotation (optional)"), noteBox)));
            body.Children.Add(warn);
            dialog.Content = body;

            void Validate()
            {
                var n = nameBox.Text.Trim();
                string? err = n.Length == 0 ? T("请输入标签名称", "Enter a tag name")
                    : n.Contains(' ') ? T("标签名称不能包含空格", "Tag name cannot contain spaces")
                    : n.StartsWith('-') ? T("标签名称不能以 - 开头", "Tag name cannot start with '-'") : null;
                SetSheetWarning(warn, warnText, err);
                dialog.IsPrimaryButtonEnabled = err == null;
            }
            nameBox.TextChanged += (_, _) => Validate();
            Validate();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            await RunGit(() => repo.CreateTag(nameBox.Text.Trim(), start, noteBox.Text));
            return;
        }

        // Default: New branch ("create")
        {
            var locals = await repo.Names("local", lifetime.Token);
            var dialog = new ContentDialog
            {
                PrimaryButtonText = T("创建分支", "Create Branch"),
                CloseButtonText = T("取消", "Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };
            ConfigureSheetDialog(dialog, 460);
            var badgeText = start == "HEAD" && snapshot != null
                ? T($"基于分支：{snapshot.Branch}", $"From branch: {snapshot.Branch}")
                : T($"基于提交：{start[..Math.Min(8, start.Length)]}", $"From commit: {start[..Math.Min(8, start.Length)]}");
            var badge = GitXPalette.CreatePillBadge(badgeText, GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 10.5);
            var nameBox = new TextBox { PlaceholderText = T("例如：feat/stats-panel", "e.g. feat/stats-panel"), FontFamily = new FontFamily("Consolas"), CornerRadius = new CornerRadius(8) };
            var checkoutToggle = new ToggleSwitch { IsOn = true };
            var warn = SheetWarningBanner(out var warnText);
            var body = new StackPanel { Spacing = 12, MinWidth = 420 };
            body.Children.Add(SheetHeader(T("新建分支", "New Branch"), "", "\uE8B7", GitXPalette.AccentBrush(dark).Color, badge));
            body.Children.Add(SheetCard(
                SheetFieldRow(T("分支名称", "Branch Name"), nameBox),
                SheetSwitchRow(T("创建后立即切换", "Checkout After Creating"), T("自动切换到新创建的分支继续开发", "Automatically switch to the new branch"), checkoutToggle)));
            body.Children.Add(warn);
            dialog.Content = body;

            void Validate()
            {
                var n = nameBox.Text.Trim();
                string? err = n.Length == 0 ? T("请输入分支名称", "Enter a branch name")
                    : n.Contains(' ') ? T("分支名称不能包含空格", "Branch name cannot contain spaces")
                    : n.StartsWith('-') ? T("分支名称不能以 - 开头", "Branch name cannot start with '-'")
                    : locals.Contains(n, StringComparer.OrdinalIgnoreCase) ? T($"本地已存在同名分支「{n}」", $"Branch '{n}' already exists") : null;
                SetSheetWarning(warn, warnText, err);
                dialog.IsPrimaryButtonEnabled = err == null;
            }
            nameBox.TextChanged += (_, _) => Validate();
            Validate();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            var op = checkoutToggle.IsOn ? "create" : "branch";
            await RunGit(() => repo.Action(op, nameBox.Text.Trim(), start));
        }
    }

    private async Task ChooseRef(string title, string operation, string kind)
    {
        var names = await repo!.Names(kind, lifetime.Token);
        if (names.Length == 0) { Notice.Text = T("没有可选记录", "No entries"); return; }
        var choice = Choices(repo.Root, names);
        if (!await Ask(title, choice, title)) return;
        string name = names[choice.SelectedIndex];
        if (kind == "stash" && !(await repo.Names(kind, lifetime.Token)).SequenceEqual(names))
            throw new InvalidOperationException(T("贮藏列表已变化", "Stashes changed"));
        await RunGit(() => repo.Action(operation, name));
    }

    private async Task Pull(bool rebase)
    {
        if (await Ask(rebase ? T("拉取并变基", "Pull with rebase") : T("拉取", "Pull"), Note(snapshot!.Branch + "\n" + repo!.Root)))
            await RunGit(() => repo.Pull(rebase));
    }

    private async Task Push()
    {
        var remotes = await repo!.Names("remote", lifetime.Token);
        if (remotes.Length == 0) { Notice.Text = T("请先添加远程仓库", "Add a remote first"); return; }
        var dark = IsDark;
        string branch = snapshot!.Branch;
        var dialog = new ContentDialog
        {
            PrimaryButtonText = T("开始推送", "Push"),
            CloseButtonText = T("取消", "Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };
        ConfigureSheetDialog(dialog, 460);
        var remoteCombo = Choices("", remotes, Math.Max(0, Array.IndexOf(remotes, "origin")));
        remoteCombo.Header = null;
        var tagsToggle = new ToggleSwitch { IsOn = false };
        var leaseToggle = new ToggleSwitch { IsOn = false };
        var badge = GitXPalette.CreatePillBadge($"{branch}  →  {branch}", GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 10.5);
        var body = new StackPanel { Spacing = 12, MinWidth = 420 };
        body.Children.Add(SheetHeader(T("推送到远程仓库", "Push to Remote"), "", "\uE898", Color.FromArgb(255, 0x3B, 0x82, 0xF6), badge));
        body.Children.Add(SheetCard(
            SheetFieldRow(T("目标远端", "Destination Remote"), remoteCombo),
            SheetSwitchRow(T("包含全部标签 (--tags)", "Include All Tags (--tags)"), T("一并推送本地新建的 Git 标签", "Also push local Git tags"), tagsToggle),
            SheetSwitchRow(T("受保护的强制推送 (--force-with-lease)", "Force with Lease"), T("仅当远端未被他人更新时允许覆盖", "Allow force push only if remote has no new commits"), leaseToggle)));
        dialog.Content = body;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await RunGit(() => repo.Push(remotes[remoteCombo.SelectedIndex], branch, tagsToggle.IsOn, leaseToggle.IsOn));
    }
}
