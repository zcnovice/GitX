namespace GitX.Client;

public record Worktree(string Path, string Branch, bool Main, bool Locked, bool Stale)
{
    public bool Detached { get; init; }
    public bool Occupies(string name) => !Detached && !Stale && Branch == name;
}

public sealed partial class Repository
{
    public async Task<Worktree[]> Worktrees(CancellationToken token)
    {
        var raw = await Git(["worktree", "list", "--porcelain", "-z"], token);
        return raw.Split("\0\0", StringSplitOptions.RemoveEmptyEntries).Select((record, index) =>
        {
            var lines = record.Split('\0');
            string Value(string key) => lines.FirstOrDefault(s => s.StartsWith(key + " "))?[(key.Length + 1)..] ?? "";
            bool Has(string key) => lines.Any(s => s == key || s.StartsWith(key + " "));
            string branch = Value("branch");
            return new Worktree(Path.GetFullPath(Value("worktree")),
                branch.StartsWith("refs/heads/") ? branch[11..] : Value("HEAD")[..Math.Min(10, Value("HEAD").Length)],
                index == 0, Has("locked"), Has("prunable")) { Detached = Has("detached") };
        }).ToArray();
    }

    public async Task AddTree(string destination, string? newBranch, string start, bool detached)
    {
        if (!Path.IsPathFullyQualified(destination) || start.StartsWith('-') || newBranch?.StartsWith('-') == true)
            throw new ArgumentException(nameof(destination));
        List<string> args = ["worktree", "add"];
        if (detached) args.Add("--detach");
        else if (newBranch != null) args.AddRange(["-b", newBranch]);
        args.AddRange(["--", destination, start]);
        await Git(args.ToArray(), default);
    }

    public async Task ManageTree(Worktree tree, string operation, string? destination = null)
    {
        if (tree.Main || !(await Worktrees(default)).Contains(tree) ||
            ((operation is "remove" or "move") && string.Equals(tree.Path, Root, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("无法操作当前或主工作树。 / Can't modify the active or main worktree.");
        string[] args = operation switch
        {
            "lock" or "unlock" or "remove" => ["worktree", operation, "--", tree.Path],
            "move" when Path.IsPathFullyQualified(destination!) => ["worktree", "move", "--", tree.Path, destination!],
            _ => throw new ArgumentException(nameof(operation))
        };
        await Git(args, default);
    }

    public Task<string> PruneTrees() => Git(["worktree", "prune", "--expire=now"], default);

    public static string SuggestWorktreePath(string mainRepoPath, string label)
    {
        if (string.IsNullOrWhiteSpace(mainRepoPath)) return "";
        var cleanRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(mainRepoPath));
        var parent = Directory.GetParent(cleanRoot)?.FullName;
        var repoName = Path.GetFileName(cleanRoot);
        if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(repoName)) return "";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = label.Trim().Select(ch =>
            ch is '/' or '\\' or ' ' or ':' or '*' or '?' or '"' or '<' or '>' or '|'
            || invalid.Contains(ch) ? '-' : ch).ToArray();
        var slug = new string(chars);
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-");
        slug = slug.Trim('-', '.');
        if (slug.Length == 0) slug = "worktree";
        return Path.Combine(parent, $"{repoName}-{slug}");
    }
}
