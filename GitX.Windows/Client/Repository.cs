using System.Text.Json;

namespace GitX.Client;

public record Edge(int From, int To, int Color);
public record Commit(string Hash, string ShortHash, string Subject, string Author, long Timestamp,
    int Lane, int Color, Edge[] Incoming, Edge[] Outgoing, Edge[] Through, string[]? Refs = null);
public record DiffLine(string Kind, string Text, int? Old, int? New);
public record Change(string Path, string? Original, char Code, bool Staged, string? IndexEntry = null)
{
    public bool Conflict => Code == 'U';
    public string Label => Original == null ? Path : $"{Original} → {Path}";
}

public record Snapshot(string Branch, string Head, List<Change> Changes)
{
    public bool Unborn => Head == "(initial)";

    public static Snapshot Parse(string data)
    {
        string branch = "HEAD";
        string head = "";
        List<Change> changes = [];
        string[] records = data.Split('\0');
        for (int i = 0; i < records.Length; i++)
        {
            var row = records[i];
            if (row.StartsWith("# branch.head ")) branch = row["# branch.head ".Length..];
            else if (row.StartsWith("# branch.oid ")) head = row["# branch.oid ".Length..];
            else if (row.StartsWith("? ")) changes.Add(new(row[2..], null, '?', false));
            else if (row.Length > 1 && row[0] is '1' or '2' or 'u')
            {
                int count = row[0] switch { '1' => 9, '2' => 10, _ => 11 };
                var fields = row.Split(' ', count);
                if (fields.Length != count || fields[1].Length != 2 || fields[^1].Length == 0)
                    throw new InvalidDataException("git status --porcelain=v2");
                string path = fields[^1];
                if (row[0] == 'u') { changes.Add(new(path, null, 'U', false, string.Join(":", fields[7..10]))); continue; }
                string? old = null;
                if (row[0] == '2')
                {
                    if (++i >= records.Length || records[i].Length == 0)
                        throw new InvalidDataException("git status: rename");
                    old = records[i];
                }
                string xy = fields[1];
                // Include index mode and object id so a second git add on the same path invalidates confirmation.
                if (xy[0] != '.') changes.Add(new(path, xy[0] is 'R' or 'C' ? old : null, xy[0], true,
                    fields[4] + ":" + fields[7]));
                if (xy[1] != '.') changes.Add(new(path, xy[1] is 'R' or 'C' ? old : null, xy[1], false));
            }
        }
        return new(branch, head, changes);
    }
}

public sealed partial class Repository
{
    private readonly string git = Commands.FindGit();
    private readonly string bridge;
    public string Root { get; private set; }

    private Repository(string path, string? bridgePath)
    {
        Root = Path.GetFullPath(path);
        var isolated = Path.Combine(AppContext.BaseDirectory, "bridge", "GitXBridge.exe");
        bridge = bridgePath ?? (File.Exists(isolated) ? isolated : Path.Combine(AppContext.BaseDirectory, "GitXBridge.exe"));
    }

    public static async Task<Repository> Open(string path, CancellationToken token, string? bridgePath = null)
    {
        var repo = new Repository(path, bridgePath);
        var root = await repo.Git(["rev-parse", "--show-toplevel"], token);
        repo.Root = Path.GetFullPath(root.TrimEnd('\r', '\n'));
        return repo;
    }

    private Task<string> Git(string[] args, CancellationToken token, string? input = null,
        bool allowDifference = false, int limit = 8_000_000) =>
        // stash -u invokes git clean internally with its own pathspec magic.
        Commands.Run(git, Root, ["--no-pager", .. (args[0] == "stash" ? Array.Empty<string>() : new[] { "--literal-pathspecs" }), "-c", "core.quotePath=false",
            "-c", "i18n.logOutputEncoding=UTF-8", .. args], token, input, allowDifference, limit);

    private async Task<T[]> Parse<T>(string command, string input, CancellationToken token)
    {
        if (input.Length == 0) return [];
        var json = await Commands.Run(bridge, AppContext.BaseDirectory, [command], token, input, limit: 16_000_000).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T[]>(json, JsonSerializerOptions.Web)
            ?? throw new InvalidDataException("GitXBridge");
    }

    public async Task<Snapshot> Status(CancellationToken token) =>
        Snapshot.Parse(await Git(["--no-optional-locks", "status", "--porcelain=v2", "--branch", "-z", "-uall"], token).ConfigureAwait(false));

    public async Task<Commit[]> History(CancellationToken token, int limit = 200)
    {
        var count = Math.Clamp(limit, 1, 5000).ToString();
        var log = await Git(["log", "--all", "--topo-order", "-n", count, "-z",
            "--format=%H%x00%h%x00%P%x00%an%x00%at%x00%s%x00%D"], token);
        return await Parse<Commit>("history", log, token);
    }

    public async Task<Commit?> LookupCommit(string revision, CancellationToken token = default)
    {
        ValidateRevision(revision);
        try
        {
            var log = await Git(["log", "-1", "-z",
                "--format=%H%x00%h%x00%P%x00%an%x00%at%x00%s%x00%D",
                "--end-of-options", revision, "--"], token).ConfigureAwait(false);
            var parsed = await Parse<Commit>("history", log, token).ConfigureAwait(false);
            return parsed.FirstOrDefault();
        }
        catch (IOException)
        {
            return null;
        }
    }

    public async Task<DiffLine[]> Preview(Change change, CancellationToken token)
    {
        List<string> args = ["diff", "--no-color", "--no-ext-diff", "--no-textconv"];
        if (change.Staged) args.Add("--cached");
        if (change.Conflict) args.Add("--ours");
        if (change.Code == '?') args.AddRange(["--no-index", "--", "/dev/null", change.Path]);
        else
        {
            args.AddRange(["--", change.Path]);
            if (change.Original != null) args.Add(change.Original);
        }
        var text = await Git(args.ToArray(), token, allowDifference: change.Code == '?', limit: 2_000_000);
        return await Parse<DiffLine>("diff", text, token);
    }

    public async Task<DiffLine[]> Preview(Commit commit, CancellationToken token)
    {
        var text = await Git(["show", "--format=", "--no-color", "--no-ext-diff", "--no-textconv",
            "--diff-merges=first-parent", "--end-of-options", commit.Hash, "--"], token, limit: 2_000_000);
        return await Parse<DiffLine>("diff", text, token);
    }

    public async Task<CompareFile[]> CommitFiles(string commitHash, CancellationToken token = default)
    {
        ValidateRevision(commitHash);
        var numstatTask = Git(["show", "--format=", "--numstat", "-M", "-z", "--first-parent",
            "--end-of-options", commitHash, "--"], token, allowDifference: true);
        var nameStatusTask = Git(["show", "--format=", "--name-status", "-M", "-z", "--first-parent",
            "--end-of-options", commitHash, "--"], token, allowDifference: true);
        await Task.WhenAll(numstatTask, nameStatusTask).ConfigureAwait(false);
        return ParseCompareFiles(numstatTask.Result, nameStatusTask.Result);
    }

    public async Task<DiffLine[]> PreviewCommitFile(string commitHash, string filePath,
        string? oldPath = null, CancellationToken token = default)
    {
        ValidateRevision(commitHash);
        if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException(nameof(filePath));
        var args = new List<string>
        {
            "show", "--format=", "--no-color", "--no-ext-diff", "--no-textconv",
            "--diff-merges=first-parent", "--end-of-options", commitHash, "--", filePath
        };
        if (!string.IsNullOrEmpty(oldPath) && oldPath != filePath) args.Add(oldPath);
        var text = await Git(args.ToArray(), token, allowDifference: true, limit: 2_000_000).ConfigureAwait(false);
        return await Parse<DiffLine>("diff", text, token).ConfigureAwait(false);
    }

    public async Task ToggleStage(Change change)
    {
        var current = await Status(CancellationToken.None);
        if (change.Conflict || !current.Changes.Contains(change))
            throw new InvalidOperationException("文件状态已变化或有冲突，请刷新。 / Refresh the workspace or resolve conflicts.");
        List<string> args = !change.Staged ? ["add", "--"] :
            current.Unborn ? ["rm", "--cached", "--"] : ["restore", "--staged", "--"];
        args.Add(change.Path);
        if (change.Code == 'R' && change.Original != null) args.Add(change.Original);
        await Git(args.ToArray(), CancellationToken.None);
    }

    public async Task StageBatch(IEnumerable<Change> changes, bool targetStaged, CancellationToken token = default)
    {
        var requested = changes.Where(c => !c.Conflict && c.Staged != targetStaged).ToArray();
        if (requested.Length == 0) return;
        var current = await Status(token).ConfigureAwait(false);
        var currentSet = current.Changes.ToHashSet();
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in requested)
        {
            if (!currentSet.Contains(change)) continue;
            if (seen.Add(change.Path)) paths.Add(change.Path);
            if (change.Code == 'R' && change.Original != null && seen.Add(change.Original))
                paths.Add(change.Original);
        }
        if (paths.Count == 0) return;

        string[] command = targetStaged
            ? ["add", "--"]
            : current.Unborn
                ? ["rm", "--cached", "--"]
                : ["restore", "--staged", "--"];
        const int batchSize = 100;
        for (int i = 0; i < paths.Count; i += batchSize)
        {
            var chunk = paths.Skip(i).Take(batchSize);
            await Git([.. command, .. chunk], token).ConfigureAwait(false);
        }
    }

    public async Task<string> LastCommitMessage(CancellationToken token = default)
    {
        try { return (await Git(["log", "-1", "--format=%B"], token).ConfigureAwait(false)).TrimEnd('\r', '\n'); }
        catch (IOException) { return ""; }
    }

    public async Task CommitStaged(string message, Snapshot shown, bool amend = false)
    {
        if (string.IsNullOrWhiteSpace(message)) throw new ArgumentException(nameof(message));
        var current = await Status(CancellationToken.None);
        bool hasStaged = current.Changes.Any(c => c.Staged);
        if ((!amend && !hasStaged) || (amend && current.Unborn) || current.Changes.Any(c => c.Conflict) ||
            current.Branch != shown.Branch || current.Head != shown.Head ||
            !current.Changes.Where(c => c.Staged).SequenceEqual(shown.Changes.Where(c => c.Staged)))
            throw new InvalidOperationException("请刷新并检查暂存区。 / Refresh and review the index.");
        string[] args = amend ? ["commit", "--amend", "-F", "-"] : ["commit", "-F", "-"];
        await Git(args, CancellationToken.None, input: message);
    }
}
