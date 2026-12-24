using System.Diagnostics;
using GitX.Client;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private async Task Scan()
    {
        if (await Folder() is not string root) return;
        Notice.Text = T("正在扫描目录…", "Scanning directory…");
        var sw = Stopwatch.StartNew();
        var found = await Task.Run(() => WorkspaceState.Scan(root, 3, lifetime.Token).ToArray(), lifetime.Token);
        sw.Stop();
        if (found.Length == 0)
        {
            Notice.Text = T($"未在 {root} 下找到 Git 仓库（耗时 {sw.Elapsed.TotalSeconds:0.00}s）",
                $"No Git repositories found in {root} ({sw.Elapsed.TotalSeconds:0.00}s)");
            return;
        }
        var candidates = found.Select(path =>
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var name = Path.GetFileName(full);
            if (string.IsNullOrEmpty(name)) name = full;
            return new ImportCandidate(name, full, "", true);
        }).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        var summary = T($"扫描完成：耗时 {sw.Elapsed.TotalSeconds:0.00}s，发现 {candidates.Length} 个仓库",
            $"Scan finished in {sw.Elapsed.TotalSeconds:0.00}s · {candidates.Length} repositories found");
        Notice.Text = summary;
        await ShowImportSelectionDialog(T("扫描并导入仓库", "Scan and import repositories"), summary, candidates, isBookmarkMode: false);
    }

    private async Task Import()
    {
        string? xmlPath = null;
        var defaultBookmarks = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Atlassian", "SourceTree", "bookmarks.xml");
        if (File.Exists(defaultBookmarks))
        {
            xmlPath = defaultBookmarks;
        }
        else
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".xml");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            if (await picker.PickSingleFileAsync() is not { } file) return;
            xmlPath = file.Path;
        }

        ImportCandidate[] candidates;
        try
        {
            candidates = await Task.Run(() => WorkspaceState.ImportBookmarkCandidates(xmlPath), lifetime.Token);
        }
        catch (Exception ex)
        {
            Notice.Text = T($"读取 Sourcetree 书签失败：{ex.Message}", $"Failed to read Sourcetree bookmarks: {ex.Message}");
            return;
        }

        if (candidates.Length == 0)
        {
            Notice.Text = T("未在书签文件中找到有效仓库条目", "No repository entries found in bookmark file");
            return;
        }

        int missingCount = candidates.Count(c => !c.Exists);
        var summary = missingCount > 0
            ? T($"从书签解析到 {candidates.Length} 个仓库（其中 {missingCount} 个路径失效）",
                $"Parsed {candidates.Length} bookmarks ({missingCount} missing paths)")
            : T($"从书签解析到 {candidates.Length} 个仓库", $"Parsed {candidates.Length} bookmarks");
        await ShowImportSelectionDialog(T("导入 Sourcetree 书签", "Import Sourcetree bookmarks"), summary, candidates, isBookmarkMode: true);
    }

    private async Task ShowImportSelectionDialog(string title, string summaryText, ImportCandidate[] candidates, bool isBookmarkMode)
    {
        var dark = IsDark;
        var existing = new HashSet<string>(
            State.Projects.Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p.Root))),
            StringComparer.OrdinalIgnoreCase);

        var items = candidates.Select(c => new ImportRowState(c, existing.Contains(c.Path))).ToList();
        var duplicateNames = items.GroupBy(i => i.Candidate.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var dialog = new ContentDialog
        {
            XamlRoot = Shell.XamlRoot,
            RequestedTheme = Shell.RequestedTheme,
            Title = title,
            CloseButtonText = T("取消", "Cancel"),
            DefaultButton = ContentDialogButton.Primary
        };

        var root = new StackPanel { Spacing = 10, MinWidth = 500 };
        var existingCount = items.Count(i => i.AlreadyAdded);
        var metaText = existingCount > 0
            ? $"{summaryText}  ·  " + T($"已存在 {existingCount} 个", $"{existingCount} already added")
            : summaryText;
        root.Children.Add(new TextBlock
        {
            Text = metaText, FontSize = 12,
            Foreground = GitXPalette.TextSecondary(dark), TextWrapping = TextWrapping.Wrap
        });

        var searchBox = new TextBox
        {
            PlaceholderText = T("筛选名称、分组或路径…", "Filter name, group or path…"),
            CornerRadius = new CornerRadius(8), FontSize = 12
        };
        root.Children.Add(searchBox);

        var actionBar = new Grid { ColumnSpacing = 8 };
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actionBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var selectAllBtn = new Button
        {
            Content = T("全选未添加", "Select new"),
            FontSize = 11.5, Padding = new Thickness(10, 4, 10, 4), CornerRadius = new CornerRadius(7)
        };
        var clearBtn = new Button
        {
            Content = T("取消全选", "Clear"),
            FontSize = 11.5, Padding = new Thickness(10, 4, 10, 4), CornerRadius = new CornerRadius(7)
        };
        Grid.SetColumn(clearBtn, 1);
        actionBar.Children.Add(selectAllBtn);
        actionBar.Children.Add(clearBtn);

        bool hasMissing = items.Any(i => !i.Candidate.Exists && !i.AlreadyAdded);
        var showMissingBox = new CheckBox
        {
            Content = T("显示失效路径", "Show missing"),
            FontSize = 11.5, IsChecked = false, VerticalAlignment = VerticalAlignment.Center,
            Visibility = isBookmarkMode && hasMissing ? Visibility.Visible : Visibility.Collapsed
        };
        Grid.SetColumn(showMissingBox, 3);
        actionBar.Children.Add(showMissingBox);
        root.Children.Add(actionBar);

        var groups = AllGroupNames();
        ComboBox? groupCombo = null;
        TextBox? newGroupBox = null;
        if (!isBookmarkMode)
        {
            var groupGrid = new Grid { ColumnSpacing = 10 };
            groupGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            groupGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            groupCombo = Choices(T("导入到分组", "Target group"), new[] { T("未分组", "Ungrouped") }.Concat(groups), 0);
            newGroupBox = new TextBox
            {
                Header = T("或新建分组（可选）", "Or new group (optional)"),
                PlaceholderText = T("留空则使用左侧选择", "Leave blank to use selection"),
                CornerRadius = new CornerRadius(8)
            };
            Grid.SetColumn(newGroupBox, 1);
            groupGrid.Children.Add(groupCombo);
            groupGrid.Children.Add(newGroupBox);
            root.Children.Add(groupGrid);
        }

        var listPanel = new StackPanel { Spacing = 4 };
        var scroller = new ScrollViewer
        {
            Content = listPanel,
            MaxHeight = Math.Clamp(Shell.ActualHeight - 360, 180, 380),
            MinHeight = 160,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var listFrame = new Border
        {
            BorderBrush = GitXPalette.BorderBrush(dark), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(6),
            Background = GitXPalette.CardBrush(dark), Child = scroller
        };
        root.Children.Add(listFrame);

        void UpdatePrimaryButton()
        {
            int count = items.Count(i => !i.AlreadyAdded && i.Selected);
            dialog.PrimaryButtonText = T($"导入所选 ({count})", $"Import selected ({count})");
            dialog.IsPrimaryButtonEnabled = count > 0;
        }

        bool IsVisible(ImportRowState row)
        {
            if (isBookmarkMode && !row.Candidate.Exists && !row.AlreadyAdded && showMissingBox.IsChecked != true)
                return false;
            var q = searchBox.Text.Trim();
            if (q.Length == 0) return true;
            return row.Candidate.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || row.Candidate.Group.Contains(q, StringComparison.OrdinalIgnoreCase)
                || row.Candidate.Path.Contains(q, StringComparison.OrdinalIgnoreCase);
        }

        void RenderRows()
        {
            listPanel.Children.Clear();
            var visible = items.Where(IsVisible).ToArray();
            if (visible.Length == 0)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = T("没有匹配的仓库", "No matching repositories"),
                    FontSize = 12, Foreground = GitXPalette.TextSecondary(dark),
                    HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 24, 0, 24)
                });
                UpdatePrimaryButton();
                return;
            }

            foreach (var row in visible)
            {
                var c = row.Candidate;
                var grid = new Grid { ColumnSpacing = 8 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var check = new CheckBox
                {
                    IsChecked = row.Selected,
                    IsEnabled = !row.AlreadyAdded,
                    MinWidth = 28, Width = 28,
                    VerticalAlignment = VerticalAlignment.Center
                };
                check.Checked += (_, _) => { row.Selected = true; UpdatePrimaryButton(); };
                check.Unchecked += (_, _) => { row.Selected = false; UpdatePrimaryButton(); };
                grid.Children.Add(check);

                var avatar = GitXPalette.CreateRepoAvatar(c.Name, 24);
                avatar.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(avatar, 1);
                grid.Children.Add(avatar);

                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
                var titleLine = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                var displayName = duplicateNames.Contains(c.Name) && ParentFolderName(c.Path) is { Length: > 0 } parent
                    ? $"{c.Name}  ({parent})"
                    : c.Name;
                titleLine.Children.Add(new TextBlock
                {
                    Text = displayName, FontSize = 12.5,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    Foreground = row.AlreadyAdded ? GitXPalette.TextSecondary(dark) : GitXPalette.TextPrimary(dark),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (c.Group.Length > 0)
                    titleLine.Children.Add(GitXPalette.CreatePillBadge(c.Group,
                        GitXPalette.AccentBrush(dark).Color, GitXPalette.AccentSoftBrush(dark).Color, 10));
                info.Children.Add(titleLine);
                info.Children.Add(new TextBlock
                {
                    Text = c.Path, FontSize = 11,
                    Foreground = GitXPalette.TextSecondary(dark),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                Grid.SetColumn(info, 2);
                grid.Children.Add(info);

                if (row.AlreadyAdded)
                {
                    var badge = GitXPalette.CreatePillBadge(T("已添加", "Added"),
                        GitXPalette.TextSecondary(dark).Color, GitXPalette.PillBrush(dark).Color, 10);
                    Grid.SetColumn(badge, 3);
                    grid.Children.Add(badge);
                }
                else if (!c.Exists)
                {
                    var badge = GitXPalette.CreatePillBadge(T("路径失效", "Missing"),
                        Color.FromArgb(255, 0xD9, 0x6B, 0x27), Color.FromArgb(36, 0xF5, 0x9E, 0x0B), 10);
                    Grid.SetColumn(badge, 3);
                    grid.Children.Add(badge);
                }

                var rowBorder = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 5, 8, 5),
                    Background = new SolidColorBrush(Colors.Transparent),
                    Child = grid
                };
                ToolTipService.SetToolTip(rowBorder, c.Path);
                listPanel.Children.Add(rowBorder);
            }
            UpdatePrimaryButton();
        }

        searchBox.TextChanged += (_, _) => RenderRows();
        showMissingBox.Checked += (_, _) => RenderRows();
        showMissingBox.Unchecked += (_, _) => RenderRows();
        selectAllBtn.Click += (_, _) =>
        {
            foreach (var row in items.Where(IsVisible))
                if (!row.AlreadyAdded && (row.Candidate.Exists || showMissingBox.IsChecked == true))
                    row.Selected = true;
            RenderRows();
        };
        clearBtn.Click += (_, _) =>
        {
            foreach (var row in items)
                if (!row.AlreadyAdded) row.Selected = false;
            RenderRows();
        };

        RenderRows();
        dialog.Content = root;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        var chosen = items.Where(i => !i.AlreadyAdded && i.Selected).ToArray();
        if (chosen.Length == 0) return;

        string targetGroup = "";
        if (!isBookmarkMode && groupCombo != null && newGroupBox != null)
        {
            var typed = newGroupBox.Text.Trim();
            targetGroup = typed.Length > 0 ? typed : (groupCombo.SelectedIndex > 0 ? groups[groupCombo.SelectedIndex - 1] : "");
            if (targetGroup.Length > 0) State.AddGroup(targetGroup);
        }

        foreach (var item in chosen)
        {
            var p = State.Remember(item.Candidate.Path);
            if (isBookmarkMode)
            {
                if (p.Group.Length == 0 && item.Candidate.Group.Length > 0)
                {
                    p.Group = item.Candidate.Group;
                    State.AddGroup(item.Candidate.Group);
                }
            }
            else if (targetGroup.Length > 0)
            {
                p.Group = targetGroup;
            }
        }

        Save();
        RenderSidebar();
        if (topMode == "dashboard") RenderDashboard();
        Notice.Text = T($"已导入 {chosen.Length} 个仓库，正在后台刷新状态…",
            $"Imported {chosen.Length} repositories, refreshing status…");
        _ = RefreshDashboardDataAsync(true);
    }

    private sealed class ImportRowState(ImportCandidate candidate, bool alreadyAdded)
    {
        public ImportCandidate Candidate { get; } = candidate;
        public bool AlreadyAdded { get; } = alreadyAdded;
        public bool Selected { get; set; } = !alreadyAdded && candidate.Exists;
    }
}
