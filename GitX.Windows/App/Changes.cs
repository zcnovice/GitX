using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private Change SelectedFile => !showingHistory && selectedChange != null ? selectedChange
        : throw new InvalidOperationException(T("请先选择一个文件", "Select a file in Changes"));

    private static string ListName(string list) => list switch
    {
        "" => T("默认变更", "Default"), Project.Protected => T("不提交", "Do not commit"), _ => list
    };

    private static (string FileName, string Dir) SplitFilePath(string path)
    {
        var normalized = path.Replace('\\', '/');
        var idx = normalized.LastIndexOf('/');
        if (idx < 0) return (normalized, "");
        return (normalized[(idx + 1)..], normalized[..idx]);
    }

    private void ChangesMenu()
    {
        var menu = Menu(T("变更", "Changes"));
        Entry(menu, T("新建更改列表…", "New changelist…"), () => CreateChangelistDialog());
        Entry(menu, T("展开全部分组", "Expand all groups"), () => SetAllChangelistsCollapsed(false));
        Entry(menu, T("折叠全部分组", "Collapse all groups"), () => SetAllChangelistsCollapsed(true));
        menu.Items.Add(new MenuFlyoutSeparator());
        Entry(menu, T("AI 生成提交说明", "AI commit message"), GenerateMessage);
        Entry(menu, T("移动到分组…", "Move to list…"), Assign);
        Entry(menu, T("切换不提交保护", "Toggle commit protection"), () =>
        {
            var change = SelectedFile;
            ActiveProject.Assign(change, ActiveProject.IsProtected(change) ? "" : Project.Protected);
            Save();
            Populate();
            return Task.CompletedTask;
        });
        Entry(menu, T("只提交当前组…", "Commit this list only…"), CommitList);
        Entry(menu, T("暂存或取消暂存代码块", "Stage or unstage hunk"), () => HunkAction(false));
        Entry(menu, T("丢弃未暂存代码块", "Discard unstaged hunk"), () => HunkAction(true));
        Entry(menu, T("回滚文件到暂存区版本", "Restore file from index"), async () =>
        {
            var c = SelectedFile;
            if (c.Staged || c.Conflict || c.Code == '?') throw new InvalidOperationException(T("请选择未暂存的已跟踪文件", "Select an unstaged tracked file"));
            if (await Ask(T("永久丢弃未暂存更改？", "Permanently discard unstaged changes?"), Note(c.Path)))
                await RunGit(() => repo!.Discard(c));
        });
        Entry(menu, T("复制文件补丁", "Copy file patch"), () => Export(false));
        Entry(menu, T("导出当前组补丁", "Export list patch"), () => Export(true));
        Entry(menu, T("在资源管理器中显示", "Show in Explorer"), () =>
        {
            OpenInExplorer(Path.Combine(repo!.Root, SelectedFile.Path), selectFile: true);
            return Task.CompletedTask;
        });
    }

    private void RenderChangesList()
    {
        ChangesListHost.Children.Clear();
        if (repo == null || snapshot == null)
        {
            EmptyList.Visibility = Visibility.Collapsed;
            return;
        }
        var dark = IsDark;
        var q = Filter.Text.Trim();
        bool Matches(Change c) => q.Length == 0
            || c.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
            || c.Path.Contains(q, StringComparison.OrdinalIgnoreCase)
            || ListName(ActiveProject.GroupOf(c)).Contains(q, StringComparison.OrdinalIgnoreCase);

        var filtered = snapshot.Changes.Where(Matches).ToArray();
        if (selectedChange != null)
        {
            selectedChange = filtered.FirstOrDefault(c => c == selectedChange)
                ?? filtered.FirstOrDefault(c => c.Path == selectedChange.Path)
                ?? filtered.FirstOrDefault();
        }
        else
        {
            selectedChange = filtered.FirstOrDefault();
        }

        if (changesViewMode == "staging")
        {
            if (filtered.Length == 0)
            {
                EmptyList.Visibility = Visibility.Visible;
                EmptyList.Text = q.Length > 0 ? T("没有匹配项", "No matches") : T("工作区干净", "Working tree clean");
                return;
            }
            EmptyList.Visibility = Visibility.Collapsed;

            var conflicts = filtered.Where(c => c.Conflict).ToArray();
            var staged = filtered.Where(c => !c.Conflict && c.Staged).ToArray();
            var unstaged = filtered.Where(c => !c.Conflict && !c.Staged).ToArray();

            if (conflicts.Length > 0)
                ChangesListHost.Children.Add(BuildChangeGroupCard("__staging_conflicts__",
                    T("冲突文件", "Conflicts"), Color.FromArgb(255, 0xEF, 0x44, 0x44), conflicts,
                    isCustomList: false, isProtected: false, isStagingMode: true, null, null));

            ChangesListHost.Children.Add(BuildChangeGroupCard("__staging_staged__",
                T("已暂存的更改", "Staged Changes"), GitXPalette.ChangeColor('A', dark), staged,
                isCustomList: false, isProtected: false, isStagingMode: true,
                staged.Length > 0 ? T("全部取消", "Unstage all") : null,
                staged.Length > 0 ? () => StageChangesBatchAsync(staged, false) : null));

            ChangesListHost.Children.Add(BuildChangeGroupCard("__staging_unstaged__",
                T("未暂存的更改", "Unstaged Changes"), GitXPalette.ChangeColor('M', dark), unstaged,
                isCustomList: false, isProtected: false, isStagingMode: true,
                unstaged.Length > 0 ? T("全部暂存", "Stage all") : null,
                unstaged.Length > 0 ? () => StageChangesBatchAsync(unstaged, true) : null));
            return;
        }

        // Changelists mode
        if (q.Length > 0 && filtered.Length == 0)
        {
            EmptyList.Visibility = Visibility.Visible;
            EmptyList.Text = T("没有匹配项", "No matches");
            return;
        }
        EmptyList.Visibility = Visibility.Collapsed;

        var orderedGroups = new List<(string Key, bool IsCustom, bool IsProtected)>();
        orderedGroups.Add(("", false, false));
        foreach (var name in ActiveProject.Lists)
            if (name != Project.Protected && name.Length > 0)
                orderedGroups.Add((name, true, false));
        if (filtered.Any(ActiveProject.IsProtected))
            orderedGroups.Add((Project.Protected, false, true));

        foreach (var (key, isCustom, isProtected) in orderedGroups)
        {
            var members = filtered
                .Where(c => ActiveProject.GroupOf(c) == key)
                .OrderByDescending(c => c.Conflict)
                .ThenByDescending(c => c.Staged)
                .ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (q.Length > 0 && members.Length == 0) continue;

            var tint = isProtected
                ? Color.FromArgb(255, 0xF5, 0x9E, 0x0B)
                : key.Length == 0
                    ? GitXPalette.AccentBrush(dark).Color
                    : GitXPalette.RepoBadgeColor(key);
            ChangesListHost.Children.Add(BuildChangeGroupCard(
                key, ListName(key), tint, members, isCustom, isProtected, isStagingMode: false, null, null));
        }
    }

    private Border BuildChangeGroupCard(string key, string title, Color tint, Change[] items,
        bool isCustomList, bool isProtected, bool isStagingMode, string? quickLabel, Func<Task>? quickAction)
    {
        var dark = IsDark;
        bool collapsed = ActiveProject.CollapsedLists.Contains(key);
        var stack = new StackPanel { Spacing = 4 };

        var headerGrid = new Grid { ColumnSpacing = 6 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var chevron = new FontIcon
        {
            Glyph = collapsed ? "\uE76C" : "\uE70D", FontSize = 9,
            Foreground = GitXPalette.TextSecondary(dark), VerticalAlignment = VerticalAlignment.Center
        };
        leftRow.Children.Add(chevron);
        leftRow.Children.Add(new Border
        {
            Width = 7, Height = 7, CornerRadius = new CornerRadius(4),
            Background = GitXPalette.GetBrush(tint), VerticalAlignment = VerticalAlignment.Center
        });
        leftRow.Children.Add(new TextBlock
        {
            Text = title, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = GitXPalette.TextPrimary(dark), VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        leftRow.Children.Add(GitXPalette.CreatePillBadge(
            T($"{items.Length} 个文件", $"{items.Length}"),
            GitXPalette.TextSecondary(dark).Color, GitXPalette.CardBrush(dark).Color, 10));

        var toggleBtn = new Button
        {
            Content = leftRow, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(4, 3, 4, 3), CornerRadius = new CornerRadius(7),
            Background = GitXPalette.TransparentBrush, BorderThickness = new Thickness(0)
        };

        var itemsHost = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(0, 2, 0, 0),
            Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible
        };

        void PopulateItems()
        {
            if (items.Length == 0)
            {
                itemsHost.Children.Add(new TextBlock
                {
                    Text = isStagingMode
                        ? T("暂无文件", "No files")
                        : T("暂无未提交改动（可在右侧菜单新建或移动分组）", "No changes in this list"),
                    FontSize = 11, Foreground = GitXPalette.TextSecondary(dark),
                    Margin = new Thickness(18, 4, 8, 4), TextWrapping = TextWrapping.Wrap
                });
            }
            else
            {
                foreach (var c in items)
                    itemsHost.Children.Add(BuildChangeRow(c));
            }
        }
        if (!collapsed) PopulateItems();

        toggleBtn.Click += (_, _) =>
        {
            if (!ActiveProject.CollapsedLists.Add(key)) ActiveProject.CollapsedLists.Remove(key);
            bool nowCollapsed = ActiveProject.CollapsedLists.Contains(key);
            if (nowCollapsed)
            {
                itemsHost.Visibility = Visibility.Collapsed;
                itemsHost.Children.Clear();
            }
            else
            {
                if (itemsHost.Children.Count == 0) PopulateItems();
                itemsHost.Visibility = Visibility.Visible;
            }
            chevron.Glyph = nowCollapsed ? "\uE76C" : "\uE70D";
            Save();
        };

        headerGrid.Children.Add(toggleBtn);

        if (quickLabel != null && quickAction != null)
        {
            var qBtn = new Button
            {
                Content = quickLabel, FontSize = 10.5,
                Padding = new Thickness(8, 2, 8, 2), CornerRadius = new CornerRadius(6),
                Background = GitXPalette.CardBrush(dark), BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center
            };
            qBtn.Click += async (_, _) => await Execute(quickAction);
            Grid.SetColumn(qBtn, 1);
            headerGrid.Children.Add(qBtn);
        }

        if (!isStagingMode)
        {
            var menu = LazyMenu(m => BuildChangelistGroupMenu(m, key, items, isCustomList, isProtected));
            var moreBtn = new Button
            {
                Content = new FontIcon { Glyph = "\uE712", FontSize = 11 },
                Padding = new Thickness(6, 3, 6, 3), CornerRadius = new CornerRadius(6),
                Background = GitXPalette.TransparentBrush, BorderThickness = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Flyout = menu
            };
            Grid.SetColumn(moreBtn, 2);
            headerGrid.Children.Add(moreBtn);
            toggleBtn.ContextFlyout = menu;
        }

        stack.Children.Add(headerGrid);
        stack.Children.Add(itemsHost);

        return new Border
        {
            Background = GitXPalette.PillBrush(dark),
            BorderBrush = GitXPalette.CardBorderBrush(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 7, 8, 7),
            Child = stack
        };
    }

    private Button BuildChangeRow(Change c)
    {
        var dark = IsDark;
        bool active = selectedChange == c || (selectedChange != null && selectedChange.Path == c.Path && selectedChange.Staged == c.Staged);
        var (fileName, dir) = SplitFilePath(c.Path);

        var row = new Grid { ColumnSpacing = 7 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var stageCheck = new CheckBox
        {
            IsChecked = c.Staged,
            IsEnabled = !c.Conflict && (!ActiveProject.IsProtected(c) || c.Staged),
            MinWidth = 0, MinHeight = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(0, 0, -2, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTipService.SetToolTip(stageCheck, c.Staged ? T("取消暂存", "Unstage") : T("暂存", "Stage"));
        stageCheck.Click += async (_, _) =>
        {
            if (repo == null) return;
            await Execute(async () =>
            {
                await repo.ToggleStage(c);
                await Load(repo);
            });
        };
        row.Children.Add(stageCheck);

        var badge = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(5),
            Background = GitXPalette.ChangeSoftBrush(c.Code, dark),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = c.Code.ToString(), FontFamily = GitXPalette.MonoFont,
                FontSize = 10.5, FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = GitXPalette.ChangeBrush(c.Code, dark),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(badge, 1);
        row.Children.Add(badge);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0 };
        info.Children.Add(new TextBlock
        {
            Text = c.Code == 'R' && c.Original != null ? $"{SplitFilePath(c.Original).FileName} → {fileName}" : fileName,
            FontSize = 12, FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            Foreground = GitXPalette.TextPrimary(dark), TextTrimming = TextTrimming.CharacterEllipsis
        });
        if (dir.Length > 0)
        {
            info.Children.Add(new TextBlock
            {
                Text = dir, FontSize = 10, Foreground = GitXPalette.TextSecondary(dark),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }
        Grid.SetColumn(info, 2);
        row.Children.Add(info);

        var (statusLabel, statusFg, statusBg) = c.Conflict
            ? (T("冲突", "Conflict"), Color.FromArgb(255, 0xEF, 0x44, 0x44), Color.FromArgb(30, 0xEF, 0x44, 0x44))
            : c.Staged
                ? (T("已暂存", "Staged"), GitXPalette.ChangeColor('A', dark), Color.FromArgb(26, 0x10, 0xB9, 0x81))
                : c.Code == '?'
                    ? (T("未跟踪", "New"), GitXPalette.TextSecondary(dark).Color, GitXPalette.CardBrush(dark).Color)
                    : (T("未暂存", "Unstaged"), GitXPalette.TextSecondary(dark).Color, GitXPalette.CardBrush(dark).Color);
        var pill = GitXPalette.CreatePillBadge(statusLabel, statusFg, statusBg, 9.5);
        Grid.SetColumn(pill, 3);
        row.Children.Add(pill);

        var btn = new Button
        {
            Content = row, HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(6, 5, 6, 5), CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(active ? 1 : 0),
            BorderBrush = active ? GitXPalette.AccentBrush(dark) : null,
            Background = active ? GitXPalette.AccentSoftBrush(dark) : GitXPalette.TransparentBrush
        };
        ToolTipService.SetToolTip(btn, c.Label);
        btn.Click += (_, _) =>
        {
            selectedChange = c;
            RenderChangesList();
            ShowSelection();
        };

        btn.ContextFlyout = LazyMenu(fileMenu =>
        {
            selectedChange = c;
            ShowSelection();
            BuildFileContextMenu(fileMenu, c);
        });
        return btn;
    }

    private async Task CreateChangelistDialog(Change? moveFile = null)
    {
        var box = new TextBox
        {
            Header = T("变更列表名称", "Changelist name"),
            PlaceholderText = T("例如：接口对接、UI 优化、临时配置", "e.g. API, UI polish, Temp config"),
            CornerRadius = new CornerRadius(8)
        };
        if (!await Ask(moveFile == null ? T("新建更改列表", "New changelist") : T("新建更改列表并移动", "New changelist and move"),
            Form(box), T("创建", "Create"))) return;
        var name = box.Text.Trim();
        if (name.Length == 0 || name == Project.Protected) return;
        ActiveProject.AddList(name);
        if (moveFile != null) ActiveProject.Assign(moveFile, name);
        ActiveProject.CollapsedLists.Remove(name);
        Save();
        RenderChangesList();
    }

    private async Task RenameChangelistDialog(string oldName)
    {
        var box = new TextBox { Header = T("新变更列表名称", "New changelist name"), Text = oldName, CornerRadius = new CornerRadius(8) };
        if (!await Ask(T("重命名变更列表", "Rename changelist"), Form(box), T("保存", "Save"))) return;
        var to = box.Text.Trim();
        if (to.Length == 0 || to == Project.Protected) return;
        ActiveProject.RenameList(oldName, to);
        Save();
        RenderChangesList();
    }

    private async Task DeleteChangelistDialog(string name)
    {
        if (!await Ask(T("删除变更列表？", "Delete changelist?"),
            Note(T($"删除「{name}」后，该分组内的文件将回到「默认变更」，不会丢弃任何本地修改。",
                $"Deleting '{name}' moves its files back to Default without discarding changes.")),
            T("删除", "Delete"))) return;
        ActiveProject.DeleteList(name);
        Save();
        RenderChangesList();
    }

    private Task SetAllChangelistsCollapsed(bool collapsed)
    {
        var keys = new List<string> { "", Project.Protected, "__staging_conflicts__", "__staging_staged__", "__staging_unstaged__" };
        keys.AddRange(ActiveProject.Lists);
        if (collapsed)
        {
            foreach (var k in keys) ActiveProject.CollapsedLists.Add(k);
        }
        else
        {
            ActiveProject.CollapsedLists.Clear();
        }
        Save();
        RenderChangesList();
        return Task.CompletedTask;
    }

    private async Task StageChangesBatchAsync(IEnumerable<Change> items, bool targetStaged)
    {
        var targets = items
            .Where(c => !c.Conflict && c.Staged != targetStaged && (!targetStaged || !ActiveProject.IsProtected(c)))
            .ToArray();
        if (targets.Length == 0) return;
        await repo!.StageBatch(targets, targetStaged, lifetime.Token);
        await Load(repo);
    }

    private async Task Assign()
    {
        var c = SelectedFile;
        string[] names = ["", .. ActiveProject.Lists, Project.Protected];
        var lists = Choices(c.Label, names.Select(ListName), Math.Max(0, Array.IndexOf(names, ActiveProject.GroupOf(c))));
        var name = new TextBox { Header = T("或输入新组名", "Or enter a new list name") };
        if (!await Ask(T("分配变更列表", "Assign changelist"), Form(lists, name))) return;
        ActiveProject.Assign(c, name.Text.Trim().Length > 0 ? name.Text.Trim() : names[lists.SelectedIndex]);
        Save();
        Populate();
    }

    private Task CommitList() => CommitSpecificListAsync(ActiveProject.GroupOf(SelectedFile));

    private async Task CommitSpecificListAsync(string list)
    {
        if (list == Project.Protected) throw new InvalidOperationException(ListName(list));
        var files = snapshot!.Changes.Where(c => ActiveProject.GroupOf(c) == list && !ActiveProject.IsProtected(c)).ToArray();
        if (files.Length == 0) throw new InvalidOperationException(T("该分组没有可提交文件", "No committable files in this list"));
        var message = new TextBox
        {
            Header = T("提交说明", "Message"), AcceptsReturn = true,
            Text = ActiveProject.Drafts.GetValueOrDefault(list, list), MaxHeight = 120
        };
        var pushAfter = PushAfterCommitOption();
        bool accepted = await Ask(ListName(list), Form(message,
            Note(T("提交以下文件的全部工作区内容，包含未暂存部分。", "Commit full working copies including unstaged edits.")),
            Note(string.Join("\n", files.Select(c => c.Path).Distinct())), pushAfter), T("只提交此组", "Commit only this list"));
        ActiveProject.Drafts[list] = message.Text;
        Save();
        if (!accepted) return;
        await RunGit(async () =>
        {
            await repo!.CommitList(ActiveProject, list, message.Text, snapshot);
            ActiveProject.Drafts.Remove(list);
            Save();
        });
        if (pushAfter.IsChecked == true) await Push();
    }

    private async Task HunkAction(bool discard)
    {
        var change = SelectedFile;
        if (change.Staged && discard) throw new InvalidOperationException(T("请先取消暂存", "Unstage first"));
        var hunks = await repo!.Hunks(change);
        if (hunks.Length == 0) { Notice.Text = T("仅支持已修改的 UTF-8 文本", "Select a modified UTF-8 file"); return; }
        var list = Choices(change.Path, hunks.Select(h => h.Header));
        var text = Note(hunks[0].Patch);
        list.SelectionChanged += (_, _) => { if (list.SelectedIndex >= 0) text.Text = hunks[list.SelectedIndex].Patch; };
        string action = discard ? T("永久丢弃此代码块", "Permanently discard hunk")
            : change.Staged ? T("取消暂存此块", "Unstage hunk") : T("暂存此块", "Stage hunk");
        if (await Ask(action, Form(list, text), action)) await RunGit(() => repo.ApplyHunk(change, hunks[list.SelectedIndex], discard));
    }

    private async Task Export(bool group)
    {
        var c = SelectedFile;
        if (group)
        {
            await ExportListPatchAsync(ActiveProject.GroupOf(c));
            return;
        }
        var patch = await repo!.Patch(snapshot!.Changes.Where(f => f.Path == c.Path));
        if (patch.Length == 0) throw new InvalidOperationException(T("没有差异", "No diff"));
        var data = new DataPackage();
        data.SetText(patch);
        Clipboard.SetContent(data);
        Notice.Text = T("已复制补丁", "Patch copied");
    }

    private async Task ExportListPatchAsync(string list)
    {
        var patch = await repo!.Patch(snapshot!.Changes.Where(f => ActiveProject.GroupOf(f) == list));
        if (patch.Length == 0) throw new InvalidOperationException(T("没有差异", "No diff"));
        var picker = new FileSavePicker { SuggestedFileName = "GitX" };
        picker.FileTypeChoices.Add("Unified patch", new List<string> { ".patch" });
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        if (await picker.PickSaveFileAsync() is { } file) await File.WriteAllTextAsync(file.Path, patch);
    }
}
