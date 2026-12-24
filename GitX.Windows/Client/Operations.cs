namespace GitX.Client;

public sealed partial class Repository
{
    public static async Task<string> Create(string path, string? source, CancellationToken token)
    {
        path = Path.GetFullPath(path);
        var parent = Directory.GetParent(path)?.FullName ?? throw new ArgumentException(nameof(path));
        Directory.CreateDirectory(parent);
        string[] args = ["init", "--", path];
        if (!string.IsNullOrWhiteSpace(source))
        {
            if (!(Path.IsPathFullyQualified(source) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || source.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase)
                || System.Text.RegularExpressions.Regex.IsMatch(source, @"^[\w.-]+@[\w.-]+:.+$")))
                throw new ArgumentException("HTTPS / SSH / local path");
            args = ["clone", "--", source, path];
        }
        await Commands.Run(Commands.FindGit(), parent, args, token);
        return path;
    }

    public Task<string> Fetch(CancellationToken token) => Git(["fetch", "--all", "--prune"], token);
    public Task<string> Pull(bool rebase) => Git(["pull", rebase ? "--rebase" : "--no-rebase", "--no-edit"], default);
    public Task<string> Push(string remote, string branch, bool tags, bool lease)
    {
        if (branch == "(detached)" || branch.StartsWith('-') || remote.StartsWith('-'))
            throw new ArgumentException("请先切换本地分支。 / Switch to a local branch first.");
        List<string> args = ["push", "--set-upstream"];
        if (tags) args.Add("--tags");
        if (lease) args.Add("--force-with-lease");
        args.AddRange(["--", remote, $"refs/heads/{branch}:refs/heads/{branch}"]);
        return Git(args.ToArray(), default);
    }

    public async Task<string[]> Names(string kind, CancellationToken token)
    {
        if (kind == "tracking") return (await Branches(token)).Tracking.Select(b => b.Label).ToArray();
        string[] args = kind switch
        {
            "remote" => ["remote"],
            "local" => ["for-each-ref", "--format=%(refname:strip=2)", "refs/heads"],
            "tag" => ["tag", "--list"],
            "stash" => ["stash", "list", "--format=%gd %s"],
            _ => throw new ArgumentException(nameof(kind))
        };
        return (await Git(args, token)).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    }

    public Task<string> Action(string operation, string name, string start = "HEAD")
    {
        if (name.StartsWith('-') || start.StartsWith('-') || string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("名称无效。 / Invalid name.");
        string[] args = operation switch
        {
            "create" => ["switch", "-c", name, start],
            "branch" => ["branch", "--", name, start],
            "switch" => ["switch", "--no-guess", "--", name],
            "detach" => ["switch", "--detach", "refs/remotes/" + name],
            "track" => ["switch", "--track", name],
            "merge" => ["merge", "--no-edit", name],
            "delete" => ["branch", "-d", "--", name],
            "tag" => ["tag", "--", name, start],
            "untag" => ["tag", "-d", "--", name],
            "publish" => ["push", "origin", "refs/tags/" + name],
            "stash" => ["stash", "push", "-u", "-m", name],
            "apply" or "pop" or "drop" => ["stash", operation, name.Split(' ')[0]],
            "pick" => ["cherry-pick", name],
            "revert" => ["revert", "--no-edit", name],
            "soft" or "mixed" or "hard" => ["reset", "--" + operation, name, "--"],
            "remote" => ["remote", "add", name, start],
            _ => throw new ArgumentException(nameof(operation))
        };
        return Git(args, default);
    }

    public Task<string> Stash(string? message, bool includeUntracked)
    {
        List<string> args = ["stash", "push"];
        if (includeUntracked) args.Add("-u");
        if (!string.IsNullOrWhiteSpace(message)) args.AddRange(["-m", message.Trim()]);
        return Git(args.ToArray(), default);
    }

    public Task<string> CreateTag(string name, string start = "HEAD", string? annotation = null)
    {
        if (string.IsNullOrWhiteSpace(name) || name.StartsWith('-') || start.StartsWith('-'))
            throw new ArgumentException("名称无效。 / Invalid name.");
        var trimmed = name.Trim();
        if (!string.IsNullOrWhiteSpace(annotation))
            return Git(["tag", "-a", "-m", annotation.Trim(), "--", trimmed, start], default);
        return Git(["tag", "--", trimmed, start], default);
    }

    public static string DeriveRepoFolderName(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var trimmed = url.Trim().TrimEnd('/', '\\');
        var sepIdx = Math.Max(trimmed.LastIndexOf('/'), Math.Max(trimmed.LastIndexOf('\\'), trimmed.LastIndexOf(':')));
        var leaf = sepIdx >= 0 ? trimmed[(sepIdx + 1)..] : trimmed;
        if (leaf.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
            leaf = leaf[..^4];
        leaf = leaf.Trim();
        if (leaf is "" or "." or ".." || leaf.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "";
        return leaf;
    }
}
