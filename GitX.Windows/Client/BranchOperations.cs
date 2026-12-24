namespace GitX.Client;

public sealed record BranchRef(string FullRef, string Name, string? Remote, string Hash, string Subject,
    string? Upstream, bool Current)
{
    public string Label => Remote == null ? Name : $"{Remote}/{Name}";
    public string? UpstreamLabel => Upstream?.StartsWith("refs/remotes/", StringComparison.Ordinal) == true
        ? Upstream["refs/remotes/".Length..] : Upstream;

    public static string SuggestedLocalName(string input, BranchRef? previous, BranchRef? next) =>
        string.IsNullOrWhiteSpace(input) || input == previous?.Name ? next?.Name ?? "" : input;
}

public sealed record BranchCatalog(string[] Remotes, BranchRef[] Local, BranchRef[] Tracking)
{
    public BranchRef[] Candidates(BranchRef source, string name) =>
        Local.Where(b => b.Upstream == source.FullRef || string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)).ToArray();

    // Only reuse a unique upstream match. A same-name branch at another remote requires a decision.
    public BranchRef? AutomaticLocal(BranchRef source)
    {
        var matches = Candidates(source, source.Name);
        return matches.Length == 1 && matches[0].Upstream == source.FullRef ? matches[0] : null;
    }
}

public sealed partial class Repository
{
    public async Task<BranchCatalog> Branches(CancellationToken token)
    {
        var remotes = await Names("remote", token);
        var prefixes = remotes.OrderByDescending(r => r.Length).ToArray();
        const string format = "%(refname)%00%(symref)%00%(HEAD)%00%(upstream)%00%(objectname)%00%(subject)";
        var raw = await Git(["for-each-ref", "--format=" + format, "refs/heads", "refs/remotes"], token);
        List<BranchRef> local = [], tracking = [];
        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.TrimEnd('\r').Split('\0', 6);
            if (f.Length != 6 || f[1].Length != 0) continue;
            if (f[0].StartsWith("refs/heads/", StringComparison.Ordinal))
                local.Add(new(f[0], f[0]["refs/heads/".Length..], null, f[4], f[5],
                    f[3].Length == 0 ? null : f[3], f[2] == "*"));
            else
            {
                var remote = prefixes.FirstOrDefault(r => f[0].StartsWith($"refs/remotes/{r}/", StringComparison.Ordinal));
                if (remote != null)
                    tracking.Add(new(f[0], f[0][$"refs/remotes/{remote}/".Length..], remote, f[4], f[5], null, false));
            }
        }
        return new(remotes, local.ToArray(), tracking.ToArray());
    }

    public async Task ValidateBranchName(string name, IEnumerable<string> locals, CancellationToken token)
    {
        const string invalid = "分支名称不合法，请检查空格、特殊字符或斜杠。 / Invalid branch name.";
        if (string.IsNullOrWhiteSpace(name) || name == "HEAD" || name.StartsWith('-') || name.Contains('\0') || name.Contains("@{"))
            throw new ArgumentException(invalid);
        foreach (var other in locals)
        {
            if (name.Equals(other, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"本地分支已存在。 / Branch already exists: {other}");
            if (name.StartsWith(other + "/", StringComparison.OrdinalIgnoreCase) ||
                other.StartsWith(name + "/", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"分支路径冲突。 / Branch path conflict: {other}");
        }
        try { await Git(["check-ref-format", "--branch", name], token); }
        catch (IOException ex) { throw new ArgumentException(invalid, ex); }
    }

    public async Task<(string Hash, string Subject)> BranchCommit(string hash, CancellationToken token)
    {
        const string invalid = "请输入有效且唯一的提交哈希。 / Enter an unambiguous commit hash.";
        if (hash.Length is < 4 or > 64 || !hash.All(char.IsAsciiHexDigit)) throw new ArgumentException(invalid);
        var resolved = (await Git(["rev-parse", "--verify", "--quiet", "--end-of-options", hash + "^{commit}"],
            token, allowDifference: true)).Trim();
        if (!resolved.StartsWith(hash, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException(invalid);
        return (resolved, (await Git(["show", "-s", "--format=%s", resolved, "--"], token)).TrimEnd());
    }

    public async Task<DateTime?> LastFetch(CancellationToken token)
    {
        var path = (await Git(["rev-parse", "--git-path", "FETCH_HEAD"], token)).TrimEnd('\r', '\n');
        var info = new FileInfo(Path.GetFullPath(path, Root));
        return info.Exists && info.Length > 0 ? info.LastWriteTime : null;
    }

    public async Task FetchBranches(string remote, CancellationToken token, BranchRef? selected = null)
    {
        if (!(await Names("remote", token)).Contains(remote) || (selected != null && selected.Remote != remote))
            throw new InvalidOperationException("请重新选择远端。 / Select the remote again.");
        // Keep manually fetched PR refs. Explicitly request a selected head to detect upstream deletion.
        List<string> args = ["fetch", "--no-prune", "--no-tags", "--", remote];
        if (selected != null) args.Add("refs/heads/" + selected.Name);
        await Git(args.ToArray(), token);
        if (selected == null) return;
        var hashes = (await Git(["rev-parse", "FETCH_HEAD", selected.FullRef], token))
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (hashes.Length != 2 || hashes[0] != hashes[1])
            throw new InvalidOperationException("抓取结果不一致，请刷新后重试。 / Fetched tip changed. Refresh and retry.");
    }

    public async Task CreateBranch(string name, bool checkout, BranchRef? remote = null, bool track = true,
        string? commit = null)
    {
        await ValidateBranchName(name, await Names("local", default), default);
        List<string> args = [checkout ? "switch" : "branch"];
        string start = "HEAD";
        if (remote != null)
        {
            if (commit != null || remote.Remote == null || remote.FullRef != $"refs/remotes/{remote.Remote}/{remote.Name}")
                throw new ArgumentException("请选择远程分支。 / Select a remote branch.");
            args.Add(track ? "--track" : "--no-track");
            start = remote.FullRef;
        }
        else if (commit != null) start = (await BranchCommit(commit, default)).Hash;
        args.AddRange([checkout ? "-c" : "--", name, start]);
        await Git(args.ToArray(), default);
    }

    public async Task SetMissingUpstream(BranchRef local, BranchRef remote)
    {
        if (local.Remote != null || local.Upstream != null || remote.Remote == null)
            throw new ArgumentException("请选择未跟踪的本地分支。 / Choose an untracked local branch.");
        foreach (string key in new[] { "remote", "merge" })
        {
            var setting = await Git(["config", "--get-all", $"branch.{local.Name}.{key}"], default, allowDifference: true);
            if (setting.Length > 0)
                throw new InvalidOperationException("已有跟踪配置，未更改上游。 / Existing upstream left unchanged.");
        }
        await Git(["branch", "--set-upstream-to=" + remote.FullRef, "--", local.Name], default);
    }
}
