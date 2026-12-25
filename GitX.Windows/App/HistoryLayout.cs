using GitX.Client;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private bool vSplitDragging;
    private bool hSplitDragging;
    private double vSplitStartY;
    private double vSplitStartFraction = Project.DefaultHistoryGraphFraction;
    private double vSplitCurrentFraction = Project.DefaultHistoryGraphFraction;
    private double hSplitStartX;
    private double hSplitStartWidth = Project.DefaultHistoryFileListWidth;
    private double hSplitCurrentWidth = Project.DefaultHistoryFileListWidth;
    private Commit? jumpedCommit;
    private string? previousSelectedCommitHash;

    private Project? CurrentHistoryProject => repo != null ? ActiveProject : null;

    private string CurrentHistoryFocus() => CurrentHistoryProject?.NormalizedHistoryFocus() ?? "both";

    private void UpdateHistoryFocusStyles()
    {
        var dark = IsDark;
        var focus = CurrentHistoryFocus();
        void StyleFocus(Button btn, bool active)
        {
            btn.Background = active ? GitXPalette.CardBrush(dark) : GitXPalette.TransparentBrush;
            btn.Foreground = active ? GitXPalette.TextPrimary(dark) : GitXPalette.TextSecondary(dark);
            btn.FontWeight = active ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        }
        StyleFocus(FocusGraphBtn, focus == "graph");
        StyleFocus(FocusSplitBtn, focus == "both");
        StyleFocus(FocusDetailsBtn, focus == "details");
    }

    private void ApplyHistoryLayout()
    {
        var proj = CurrentHistoryProject;
        var focus = proj?.NormalizedHistoryFocus() ?? "both";
        var frac = proj?.EffectiveHistoryGraphFraction() ?? Project.DefaultHistoryGraphFraction;
        var fileW = proj?.EffectiveHistoryFileListWidth() ?? Project.DefaultHistoryFileListWidth;

        HistoryFocusBar.Visibility = topMode == "workspace" && workspaceTab == "history"
            ? Visibility.Visible : Visibility.Collapsed;

        switch (focus)
        {
            case "graph":
                HistoryGraphCard.Visibility = Visibility.Visible;
                HistoryVSplitter.Visibility = Visibility.Collapsed;
                HistoryDetailsGrid.Visibility = Visibility.Collapsed;
                HistoryGraphRow.Height = new GridLength(1, GridUnitType.Star);
                HistoryVSplitterRow.Height = new GridLength(0);
                HistoryDetailsRow.Height = new GridLength(0);
                break;
            case "details":
                HistoryGraphCard.Visibility = Visibility.Collapsed;
                HistoryVSplitter.Visibility = Visibility.Collapsed;
                HistoryDetailsGrid.Visibility = Visibility.Visible;
                HistoryGraphRow.Height = new GridLength(0);
                HistoryVSplitterRow.Height = new GridLength(0);
                HistoryDetailsRow.Height = new GridLength(1, GridUnitType.Star);
                break;
            default:
                HistoryGraphCard.Visibility = Visibility.Visible;
                HistoryVSplitter.Visibility = Visibility.Visible;
                HistoryDetailsGrid.Visibility = Visibility.Visible;
                HistoryGraphRow.Height = new GridLength(frac, GridUnitType.Star);
                HistoryVSplitterRow.Height = new GridLength(12);
                HistoryDetailsRow.Height = new GridLength(1.0 - frac, GridUnitType.Star);
                break;
        }

        CommitFilesCol.Width = new GridLength(fileW);
        UpdateHistoryFocusStyles();
        UpdateBackToSplitVisibility();
    }

    private void SetHistoryFocus(string focus, bool persist = true)
    {
        var normalized = focus is "graph" or "both" or "details" ? focus : "both";
        if (CurrentHistoryProject is Project p)
        {
            p.HistoryFocus = normalized;
            if (persist) Save();
        }
        ApplyHistoryLayout();
    }

    private void UpdateBackToSplitVisibility()
    {
        bool noCommit = (History.SelectedItem as LogItem) == null;
        BackToSplitBtn.Visibility = (CurrentHistoryFocus() == "details" && noCommit)
            ? Visibility.Visible : Visibility.Collapsed;
        CommitDiffEmptyState.Visibility = (BackToSplitBtn.Visibility == Visibility.Visible || !string.IsNullOrEmpty(CommitDiffHint.Text))
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FocusGraphClicked(object sender, RoutedEventArgs args) => SetHistoryFocus("graph");
    private void FocusSplitClicked(object sender, RoutedEventArgs args) => SetHistoryFocus("both");
    private void FocusDetailsClicked(object sender, RoutedEventArgs args) => SetHistoryFocus("details");
    private void BackToSplitClicked(object sender, RoutedEventArgs args) => SetHistoryFocus("both");

    private void HistoryDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (CurrentHistoryFocus() == "graph" && History.SelectedItem is LogItem)
            SetHistoryFocus("both");
    }

    private void SplitterPointerEntered(object sender, PointerRoutedEventArgs args)
    {
        var accent = GitXPalette.AccentBrush(IsDark);
        if (ReferenceEquals(sender, HistoryVSplitter)) HistoryVSplitterGrip.Background = accent;
        else if (ReferenceEquals(sender, HistoryHSplitter)) HistoryHSplitterGrip.Background = accent;
    }

    private void SplitterPointerExited(object sender, PointerRoutedEventArgs args)
    {
        if (ReferenceEquals(sender, HistoryVSplitter) && !vSplitDragging)
            HistoryVSplitterGrip.Background = GitXPalette.BorderBrush(IsDark);
        else if (ReferenceEquals(sender, HistoryHSplitter) && !hSplitDragging)
            HistoryHSplitterGrip.Background = GitXPalette.BorderBrush(IsDark);
    }

    private void HistoryVSplitterPressed(object sender, PointerRoutedEventArgs args)
    {
        if (CurrentHistoryFocus() != "both") return;
        vSplitDragging = true;
        vSplitStartY = args.GetCurrentPoint(HistoryPane).Position.Y;
        vSplitStartFraction = CurrentHistoryProject?.EffectiveHistoryGraphFraction() ?? Project.DefaultHistoryGraphFraction;
        vSplitCurrentFraction = vSplitStartFraction;
        HistoryVSplitterGrip.Background = GitXPalette.AccentBrush(IsDark);
        HistoryVSplitter.CapturePointer(args.Pointer);
        args.Handled = true;
    }

    private void HistoryVSplitterMoved(object sender, PointerRoutedEventArgs args)
    {
        if (!vSplitDragging) return;
        double totalH = HistoryPane.ActualHeight - 12;
        if (totalH <= 120) return;
        double deltaY = args.GetCurrentPoint(HistoryPane).Position.Y - vSplitStartY;
        double frac = Math.Clamp(vSplitStartFraction + deltaY / totalH,
            Project.MinHistoryGraphFraction, Project.MaxHistoryGraphFraction);
        vSplitCurrentFraction = frac;
        HistoryGraphRow.Height = new GridLength(frac, GridUnitType.Star);
        HistoryDetailsRow.Height = new GridLength(1.0 - frac, GridUnitType.Star);
        args.Handled = true;
    }

    private void HistoryVSplitterReleased(object sender, PointerRoutedEventArgs args)
    {
        if (!vSplitDragging) return;
        vSplitDragging = false;
        HistoryVSplitter.ReleasePointerCaptures();
        HistoryVSplitterGrip.Background = GitXPalette.BorderBrush(IsDark);
        if (CurrentHistoryProject is Project p)
        {
            p.HistoryGraphFraction = vSplitCurrentFraction;
            Save();
        }
    }

    private void HistoryVSplitterDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (CurrentHistoryProject is Project p)
        {
            p.HistoryGraphFraction = null;
            Save();
        }
        ApplyHistoryLayout();
        Notice.Text = T("已恢复提交图默认高度比例", "Reset commit graph split ratio");
        args.Handled = true;
    }

    private void HistoryHSplitterPressed(object sender, PointerRoutedEventArgs args)
    {
        hSplitDragging = true;
        hSplitStartX = args.GetCurrentPoint(HistoryDetailsGrid).Position.X;
        hSplitStartWidth = CommitFilesCol.ActualWidth > 0
            ? CommitFilesCol.ActualWidth
            : (CurrentHistoryProject?.EffectiveHistoryFileListWidth() ?? Project.DefaultHistoryFileListWidth);
        hSplitCurrentWidth = hSplitStartWidth;
        HistoryHSplitterGrip.Background = GitXPalette.AccentBrush(IsDark);
        HistoryHSplitter.CapturePointer(args.Pointer);
        args.Handled = true;
    }

    private void HistoryHSplitterMoved(object sender, PointerRoutedEventArgs args)
    {
        if (!hSplitDragging) return;
        double deltaX = args.GetCurrentPoint(HistoryDetailsGrid).Position.X - hSplitStartX;
        double maxW = Math.Min(Project.MaxHistoryFileListWidth,
            Math.Max(Project.MinHistoryFileListWidth, HistoryDetailsGrid.ActualWidth - 260));
        double nextW = Math.Clamp(hSplitStartWidth + deltaX, Project.MinHistoryFileListWidth, maxW);
        hSplitCurrentWidth = nextW;
        CommitFilesCol.Width = new GridLength(nextW);
        args.Handled = true;
    }

    private void HistoryHSplitterReleased(object sender, PointerRoutedEventArgs args)
    {
        if (!hSplitDragging) return;
        hSplitDragging = false;
        HistoryHSplitter.ReleasePointerCaptures();
        HistoryHSplitterGrip.Background = GitXPalette.BorderBrush(IsDark);
        if (CurrentHistoryProject is Project p)
        {
            p.HistoryFileListWidth = hSplitCurrentWidth;
            Save();
        }
    }

    private void HistoryHSplitterDoubleTapped(object sender, DoubleTappedRoutedEventArgs args)
    {
        if (CurrentHistoryProject is Project p)
        {
            p.HistoryFileListWidth = null;
            Save();
        }
        ApplyHistoryLayout();
        Notice.Text = T("已恢复变更文件栏默认宽度", "Reset commit file list width");
        args.Handled = true;
    }

    private async Task JumpToCommitAsync(string hash)
    {
        if (repo == null || string.IsNullOrWhiteSpace(hash)) return;
        var target = commits.FirstOrDefault(c =>
            string.Equals(c.Hash, hash, StringComparison.OrdinalIgnoreCase)
            || c.Hash.StartsWith(hash, StringComparison.OrdinalIgnoreCase));
        if (target == null)
            target = await repo.LookupCommit(hash, lifetime.Token);
        if (target == null)
        {
            var shortHash = hash[..Math.Min(7, hash.Length)];
            Notice.Text = T($"未找到提交 {shortHash}", $"Commit not found: {shortHash}");
            return;
        }

        jumpedCommit = target;
        selectedCommitHash = target.Hash;
        SetTopMode("workspace", refresh: false);
        if (CurrentHistoryFocus() != "both")
            SetHistoryFocus("both", persist: true);
        SetWorkspaceTab("history", refresh: false);
        ApplyHistoryLayout();
        Populate();

        if (History.ItemsSource is LogItem[] rows)
        {
            var item = rows.FirstOrDefault(r => r.Value.Hash == target.Hash);
            if (item != null)
            {
                updating = true;
                History.SelectedItem = item;
                updating = false;
                History.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);
                ShowSelectedCommitDetails();
            }
        }

        var query = HistoryFilter.Text.Trim();
        bool outsideFilter = query.Length > 0
            && !target.Subject.Contains(query, StringComparison.OrdinalIgnoreCase)
            && !target.Author.Contains(query, StringComparison.OrdinalIgnoreCase)
            && !target.Hash.Contains(query, StringComparison.OrdinalIgnoreCase);
        Notice.Text = outsideFilter
            ? T($"已定位提交 {target.ShortHash}（已保留当前筛选）", $"Jumped to {target.ShortHash} (filter preserved)")
            : T($"已定位提交 {target.ShortHash}", $"Jumped to {target.ShortHash}");
    }

    private async void HistoryItemClicked(object sender, ItemClickEventArgs args)
    {
        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        if (!ctrl.HasFlag(CoreVirtualKeyStates.Down)) return;
        if (repo == null || args.ClickedItem is not LogItem clicked) return;

        string? anchorHash = selectedCommitHash != null && selectedCommitHash != clicked.Value.Hash
            ? selectedCommitHash
            : previousSelectedCommitHash != null && previousSelectedCommitHash != clicked.Value.Hash
                ? previousSelectedCommitHash
                : null;
        if (anchorHash == null)
        {
            Notice.Text = T("请先选中一条基准提交，再按住 Ctrl 点击另一条提交进行对比",
                "Select a commit first, then Ctrl+Click another commit to compare");
            return;
        }
        var anchor = commits.FirstOrDefault(c => c.Hash == anchorHash)
            ?? (jumpedCommit?.Hash == anchorHash ? jumpedCommit : null);
        if (anchor == null) return;

        var baseEnd = new CompareEndpoint("commit", anchor.Hash, $"{anchor.ShortHash}  {anchor.Subject}");
        var targetEnd = new CompareEndpoint("commit", clicked.Value.Hash, $"{clicked.Value.ShortHash}  {clicked.Value.Subject}");
        await Execute(() => ShowCompareResult(baseEnd, targetEnd, false));
    }
}
