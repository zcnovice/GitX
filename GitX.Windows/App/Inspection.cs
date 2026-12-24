using GitX.Client;
using Microsoft.UI.Xaml.Controls;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private void ShowDiffInPreview(string title, DiffLine[] lines)
    {
        if (topMode == "workspace" && workspaceTab == "history")
        {
            commitPreview?.Cancel();
            commitPreview = null;
            CommitDiffScroll.ChangeView(0, 0, null, true);
            CommitDiffTitle.Text = title;
            CommitDiffHint.Text = lines.Length == 0 ? T("没有可预览的差异", "No diff available") : "";
            CommitDiffLines.ItemsSource = lines.Select(line => new LineItem(line)).ToArray();
            return;
        }
        SetTopMode("workspace", refresh: false);
        SetWorkspaceTab("changes", refresh: false);
        if (snapshot != null) RenderChangesList();
        preview?.Cancel();
        preview = null;
        DiffScroll.ChangeView(0, 0, null, true);
        PreviewTitle.Text = title;
        PreviewHint.Text = lines.Length == 0 ? T("没有可预览的差异", "No diff available") : "";
        Lines.ItemsSource = lines.Select(line => new LineItem(line)).ToArray();
    }

    private void InspectionMenu()
    {
        var menu = Menu(T("追溯", "Inspect"));
        Entry(menu, T("文件历史 (--follow)…", "File history (--follow)…"), async () =>
        {
            var path = await PickInspectPath();
            if (path != null) await OpenFileHistory(path);
        });
        Entry(menu, T("逐行追溯 (Blame)…", "Git Blame…"), async () =>
        {
            var path = await PickInspectPath();
            if (path != null) await OpenBlame(path);
        });
        Entry(menu, T("历史完整文件树…", "Historical file tree…"), async () =>
        {
            var rev = showingHistory && History.SelectedItem is LogItem row ? row.Value.Hash : "HEAD";
            await OpenHistoricalTree(rev);
        });
    }

    private async Task<string?> PickInspectPath()
    {
        if (!showingHistory && selectedChange != null) return selectedChange.Path;
        var entries = await repo!.Tree("HEAD", lifetime.Token);
        if (entries.Length == 0) { Notice.Text = T("HEAD 没有可追溯文件", "No tracked files in HEAD"); return null; }
        var query = new TextBox { PlaceholderText = T("搜索文件路径", "Filter file paths") };
        var list = new ListView { Height = 260 };
        void Fill()
        {
            list.Items.Clear();
            var q = query.Text.Trim();
            foreach (var entry in entries.Where(e => q.Length == 0 || e.Path.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(400))
                list.Items.Add(new ListViewItem { Content = entry.Path, Tag = entry.Path });
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        query.TextChanged += (_, _) => Fill();
        Fill();
        var accepted = await Ask(T("选择要追溯的文件", "Choose a file to inspect"), Form(query, list), T("打开", "Open"));
        var selected = accepted && list.SelectedItem is ListViewItem { Tag: string s } ? s : null;
        list.Items.Clear();
        ScheduleMemoryTrim();
        return selected;
    }

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:0.0} KB",
        _ => $"{bytes / (1024.0 * 1024.0):0.0} MB"
    };

    private async Task OpenHistoricalSource(string revision, string filePath)
    {
        var file = await repo!.ReadFileAt(revision, filePath, token: lifetime.Token);
        string meta = $"{revision[..Math.Min(10, revision.Length)]}  ·  {filePath}  ·  {FormatBytes(file.ByteSize)}";
        if (file.IsBinary)
        {
            await Ask(T("源码预览", "Source preview"), Note(meta + T("\n二进制文件，无法作为文本预览。", "\nBinary file cannot be previewed as text.")));
            return;
        }
        var header = file.IsTruncated
            ? meta + T("  ·  已截断显示前 1.5 MB", "  ·  Truncated to first 1.5 MB")
            : meta;
        var text = new TextBlock
        {
            Text = file.Text, FontFamily = GitXPalette.MonoFont,
            FontSize = 12, IsTextSelectionEnabled = true
        };
        var scroller = new ScrollViewer
        {
            MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollMode = ScrollMode.Enabled, Content = text
        };
        await Ask(T("历史源码", "Historical source"), Form(Note(header), scroller), T("关闭", "Close"));
        ScheduleMemoryTrim();
    }

    private async Task ConfirmRestoreFile(string revision, string filePath)
    {
        var shortRev = revision[..Math.Min(10, revision.Length)];
        if (!await Ask(T("恢复此版本到工作区？", "Restore this revision to working tree?"),
            Note($"{filePath}\n← {shortRev}\n" + T("将覆盖工作区中的当前文件。", "This overwrites the file in your working tree.")),
            T("恢复", "Restore"))) return;
        await RunGit(() => repo!.RestoreFile(filePath, revision, token: lifetime.Token));
        Notice.Text = T($"已恢复 {filePath} 至 {shortRev}", $"Restored {filePath} from {shortRev}");
    }

    private async Task OpenFileHistory(string filePath, string? revision = null)
    {
        var entries = await repo!.FileHistory(filePath, revision, follow: true, token: lifetime.Token);
        if (entries.Length == 0) { Notice.Text = T("没有找到文件历史", "No file history found"); return; }
        var query = new TextBox { PlaceholderText = T("筛选摘要、作者或路径", "Filter subject, author, or path") };
        var list = new ListView { Height = 260 };
        var action = Choices(T("操作", "Action"),
        [
            T("与当前工作区对比差异", "Diff vs working tree"),
            T("查看该版本源码", "View source at revision"),
            T("在该版本打开 Blame", "Open Blame at revision"),
            T("恢复该版本到工作区", "Restore to working tree")
        ]);
        void Fill()
        {
            list.Items.Clear();
            var q = query.Text.Trim();
            foreach (var entry in entries)
            {
                var date = DateTimeOffset.FromUnixTimeSeconds(entry.Timestamp).ToLocalTime().ToString("yyyy-MM-dd");
                var rename = entry.PreviousPath != null ? $"  ({entry.PreviousPath} → {entry.Path})" : "";
                var label = $"[{entry.Status}] {entry.ShortHash}  {date}  {entry.Author}  —  {entry.Subject}{rename}";
                if (q.Length == 0 || label.Contains(q, StringComparison.OrdinalIgnoreCase))
                    list.Items.Add(new ListViewItem { Content = label, Tag = entry });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        query.TextChanged += (_, _) => Fill();
        Fill();
        var accepted = await Ask(T($"文件历史 · {filePath}", $"File history · {filePath}"), Form(query, list, action), T("执行", "Open"));
        var selected = accepted && list.SelectedItem is ListViewItem { Tag: FileHistoryEntry e } ? e : null;
        list.Items.Clear();
        ScheduleMemoryTrim();
        if (selected == null) return;
        switch (action.SelectedIndex)
        {
            case 0:
                var lines = await repo.FileDiff(filePath, selected.Hash, selected.Path, token: lifetime.Token);
                ShowDiffInPreview($"{filePath}  ·  {selected.ShortHash} → " + T("工作区", "Working"), lines);
                break;
            case 1:
                await OpenHistoricalSource(selected.Hash, selected.Path);
                break;
            case 2:
                await OpenBlame(selected.Path, selected.Hash);
                break;
            case 3:
                await ConfirmRestoreFile(selected.Hash, selected.Path);
                break;
        }
    }

    private async Task OpenBlame(string filePath, string? revision = null)
    {
        var blame = await repo!.Blame(filePath, revision, lifetime.Token);
        if (blame.Length == 0) { Notice.Text = T("没有可追溯的 Blame 行", "No blame lines available"); return; }
        var query = new TextBox { PlaceholderText = T("筛选作者、哈希或代码内容", "Filter author, hash, or code") };
        var list = new ListView { Height = 300 };
        var action = Choices(T("操作", "Action"),
        [
            T("查看该行提交差异", "View commit diff"),
            T("追溯该行上一版本", "Blame previous revision")
        ]);
        void Fill()
        {
            list.Items.Clear();
            var q = query.Text.Trim();
            foreach (var line in blame)
            {
                var date = line.Uncommitted ? "WIP" : DateTimeOffset.FromUnixTimeSeconds(line.Timestamp).ToLocalTime().ToString("yyyy-MM-dd");
                var mark = line.BlockStart ? "│ " : "  ";
                var text = $"{line.FinalLine,5}  {mark}{line.ShortHash,-7}  {date,-10}  {line.Author,-12}  {line.Content}";
                if (q.Length == 0 || text.Contains(q, StringComparison.OrdinalIgnoreCase) || line.Summary.Contains(q, StringComparison.OrdinalIgnoreCase))
                    list.Items.Add(new ListViewItem { Content = text, Tag = line });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        query.TextChanged += (_, _) => Fill();
        Fill();
        var title = revision == null ? $"Blame · {filePath}" : $"Blame · {filePath} @ {revision[..Math.Min(7, revision.Length)]}";
        var accepted = await Ask(title, Form(query, list, action), T("执行", "Open"));
        var selected = accepted && list.SelectedItem is ListViewItem { Tag: BlameLine b } ? b : null;
        list.Items.Clear();
        ScheduleMemoryTrim();
        if (selected == null) return;
        if (action.SelectedIndex == 0)
        {
            if (selected.Uncommitted) { Notice.Text = T("该行尚未提交", "Line is uncommitted"); return; }
            var diff = await repo.Preview(new Commit(selected.Hash, selected.ShortHash, selected.Summary,
                selected.Author, selected.Timestamp, 0, 0, [], [], []), lifetime.Token);
            ShowDiffInPreview($"{selected.ShortHash}  {selected.Summary}", diff);
        }
        else
        {
            if (selected.PreviousHash == null) { Notice.Text = T("没有更早版本可追溯", "No previous revision"); return; }
            await OpenBlame(selected.PreviousPath ?? selected.FilePath, selected.PreviousHash);
        }
    }

    private async Task OpenHistoricalTree(string revision)
    {
        var entries = await repo!.Tree(revision, lifetime.Token);
        if (entries.Length == 0) { Notice.Text = T("该提交没有文件树记录", "No files in commit tree"); return; }
        var query = new TextBox { PlaceholderText = T("筛选文件路径", "Filter file paths") };
        var list = new ListView { Height = 280 };
        var action = Choices(T("操作", "Action"),
        [
            T("查看源码", "View source"),
            T("与当前工作区对比差异", "Diff vs working tree"),
            T("查看文件历史", "Open file history"),
            T("查看逐行追溯 (Blame)", "Open Blame"),
            T("恢复文件到工作区", "Restore to working tree")
        ]);
        void Fill()
        {
            list.Items.Clear();
            var q = query.Text.Trim();
            foreach (var entry in entries.Where(e => q.Length == 0 || e.Path.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(500))
            {
                var size = entry.Size.HasValue ? $"  ({FormatBytes(entry.Size.Value)})" : "";
                list.Items.Add(new ListViewItem { Content = entry.Path + size, Tag = entry });
            }
            if (list.Items.Count > 0) list.SelectedIndex = 0;
        }
        query.TextChanged += (_, _) => Fill();
        Fill();
        var shortRev = revision[..Math.Min(10, revision.Length)];
        var accepted = await Ask(T($"历史文件树 · {shortRev} ({entries.Length})", $"File tree · {shortRev} ({entries.Length})"),
            Form(query, list, action), T("执行", "Open"));
        var selected = accepted && list.SelectedItem is ListViewItem { Tag: TreeEntry e } ? e : null;
        list.Items.Clear();
        ScheduleMemoryTrim();
        if (selected == null) return;
        switch (action.SelectedIndex)
        {
            case 0:
                await OpenHistoricalSource(revision, selected.Path);
                break;
            case 1:
                var diff = await repo.FileDiff(selected.Path, revision, token: lifetime.Token);
                ShowDiffInPreview($"{selected.Path}  ·  {shortRev} → " + T("工作区", "Working"), diff);
                break;
            case 2:
                await OpenFileHistory(selected.Path, revision);
                break;
            case 3:
                await OpenBlame(selected.Path, revision);
                break;
            case 4:
                await ConfirmRestoreFile(revision, selected.Path);
                break;
        }
    }
}
