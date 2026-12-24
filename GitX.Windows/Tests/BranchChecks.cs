using GitX.Client;

internal static class BranchChecks
{
    private static async Task<bool> Rejects<T>(Func<Task> action) where T : Exception
    {
        try { await action(); return false; }
        catch (T) { return true; }
    }

    public static async Task Run(string root, Func<string[], Task> git, Action<bool, string> check)
    {
        string path = Directory.CreateDirectory(Path.Combine(root, ".git", "分支 test")).FullName;
        Task RunGit(params string[] args) => git(["-C", path, .. args]);
        await RunGit("init", "-q", "-b", "main");
        await RunGit("config", "user.name", "GitX Tester");
        await RunGit("config", "user.email", "gitx@example.invalid");
        await RunGit("config", "commit.gpgsign", "false");
        await RunGit("config", "branch.autoSetupMerge", "always");
        var file = Path.Combine(path, "notes.txt");
        await File.WriteAllTextAsync(file, "base");
        await RunGit("add", "notes.txt");
        await RunGit("commit", "-qm", "base");
        await RunGit("init", "--bare", "-q", "-b", "main", "server.git");
        await RunGit("remote", "add", "team/fork", "server.git");
        await RunGit("remote", "add", "origin", ".");
        await RunGit("push", "-q", "server.git", "HEAD:refs/heads/feat/demo");
        await RunGit("update-ref", "refs/remotes/origin/feat/demo", "HEAD");
        await RunGit("update-ref", "refs/remotes/team/fork/pr/14", "HEAD");
        var repo = await Repository.Open(path, default);
        await repo.FetchBranches("team/fork", default);
        await RunGit("symbolic-ref", "refs/remotes/team/fork/HEAD", "refs/remotes/team/fork/feat/demo");
        var branches = await repo.Branches(default);
        var source = branches.Tracking.Single(b => b.Label == "team/fork/feat/demo");
        check(source.Name == "feat/demo" && branches.Tracking.Length == 3 && await repo.LastFetch(default) != null,
            "slash remote, no symbolic HEAD, manual PR ref retained and fetch time recorded");
        await File.WriteAllTextAsync(file, "local");
        await RunGit("commit", "-qam", "local");
        await RunGit("branch", "--no-track", source.Label);
        await RunGit("branch", "--no-track", "feat/demo");
        var names = await repo.Names("local", default);
        foreach (var invalid in new[] { "", "MAIN", "feat", "feat/demo/more", "-bad", "a..b", "a b", "@{-1}", "HEAD" })
            check(await Rejects<ArgumentException>(() => repo.ValidateBranchName(invalid, names, default)), "reject name '" + invalid + "'");
        await repo.ValidateBranchName("feature/测试", names, default);
        var collision = await repo.Branches(default);
        var untracked = collision.Local.Single(b => b.Name == "feat/demo");
        check(collision.AutomaticLocal(source) == null, "name alone never implies tracking");
        await repo.SetMissingUpstream(untracked, source);
        var tracked = await repo.Branches(default);
        var other = branches.Tracking.Single(b => b.Remote == "origin");
        check(tracked.AutomaticLocal(source)?.Name == "feat/demo" && tracked.AutomaticLocal(other) == null &&
            await Rejects<InvalidOperationException>(() => repo.SetMissingUpstream(untracked, other)), "preserve existing tracking with stale selection");
        var nextSource = branches.Tracking.Single(b => b.Name == "pr/14");
        check(BranchRef.SuggestedLocalName(source.Name, source, nextSource) == "pr/14"
            && BranchRef.SuggestedLocalName("my-work", source, nextSource) == "my-work"
            && BranchRef.SuggestedLocalName("my-work", source, null) == "my-work",
            "remote selection only updates an untouched name");
        string sibling = Path.Combine(path, "occupied");
        await repo.AddTree(sibling, null, "feat/demo", false);
        var occupied = (await repo.Worktrees(default)).Single(w => w.Occupies("feat/demo"));
        check(occupied.Path == (await Repository.Open(sibling, default)).Root && tracked.AutomaticLocal(source)?.Name == occupied.Branch,
            "unique upstream points to the existing worktree");
        await repo.ManageTree(occupied, "remove");
        await repo.AddTree(sibling, null, "HEAD", true);
        var detached = (await repo.Worktrees(default)).Single(w => w.Detached);
        check(!detached.Occupies(detached.Branch), "detached worktree does not occupy a branch named after its short hash");
        await repo.ManageTree(detached, "remove");
        await repo.CreateBranch("plain", false, source, track: false);
        await repo.CreateBranch("pinned", false, commit: source.Hash[..10]);
        var after = await repo.Branches(default);
        check(after.Local.Single(b => b.Name == "plain") is { Upstream: null } plain && plain.Hash == source.Hash &&
            after.Local.Single(b => b.Name == "pinned").Hash == source.Hash &&
            await Rejects<ArgumentException>(() => repo.BranchCommit("HEAD~1", default)), "no-track opt-out, explicit ref and commit preview");
        await File.WriteAllTextAsync(file, "unsaved");
        check(await Rejects<IOException>(() => repo.CreateBranch("retry", true, source)), "checkout blocked by local edits");
        await repo.CreateBranch("retry", false, source);
        check((await repo.Status(default)).Branch == "main" && await File.ReadAllTextAsync(file) == "unsaved"
            && (await repo.Branches(default)).AutomaticLocal(source) == null, "retry without checkout keeps edits and multiple upstream matches require confirmation");
        await RunGit("restore", "notes.txt");
        await RunGit("push", "-q", "server.git", "HEAD:refs/heads/feat/demo");
        await repo.FetchBranches("team/fork", default, source);
        await repo.CreateBranch("alias", true, source);
        var active = (await repo.Branches(default)).Local.Single(b => b.Current);
        check(active.Name == "alias" && active.Upstream == source.FullRef && active.Subject == "local",
            "fetch selected latest tip and switch with tracking despite ambiguous short name");
        var plan = await repo.PreparePush(default);
        check(plan.NeedsChoice && plan.UpstreamLabel == "team/fork/feat/demo" && plan.SameNameLabel == "team/fork/alias"
            && await Rejects<InvalidOperationException>(() => repo.Push("team/fork", "alias", false, false)),
            "mismatched branch requires an explicit target");
        await RunGit("commit", "-qm", "ahead", "--allow-empty");
        check(await Rejects<InvalidOperationException>(() => repo.Push(plan, PushDestination.Upstream, false, false)),
            "reject confirmation after the tip changes");
        var latest = await repo.PreparePush(default);
        await repo.Push(latest, PushDestination.Upstream, false, true);
        await RunGit("--git-dir=server.git", "show-ref", "--verify", "--quiet", "refs/heads/feat/demo");
        var pushed = await repo.Branches(default);
        check(pushed.Tracking.Single(b => b.FullRef == source.FullRef).Hash == latest.Tip &&
            !pushed.Tracking.Any(b => b.Label == latest.SameNameLabel), "lease push only to upstream");
        await RunGit("tag", "push-test");
        await repo.Push(latest, PushDestination.CreateSameName, true, false);
        await RunGit("--git-dir=server.git", "show-ref", "--verify", "--quiet", "refs/tags/push-test");
        check((await repo.Branches(default)).Tracking.Single(b => b.Label == latest.SameNameLabel).Hash == latest.Tip
            && (await repo.PreparePush(default)).Upstream == source.FullRef, "publish same-name branch with tags without changing upstream");
        await RunGit("commit", "-qm", "later", "--allow-empty");
        var next = await repo.PreparePush(default);
        check(await Rejects<IOException>(() => repo.Push(next, PushDestination.CreateSameName, false, true)),
            "create-only push cannot update an existing remote branch");
        await repo.Action("detach", source.Label);
        check((await repo.Status(default)).Head == latest.Tip &&
            await Rejects<InvalidOperationException>(() => repo.PreparePush(default)), "explicit detached checkout and push guard");
        await repo.Action("switch", "alias");
        await RunGit("--git-dir=server.git", "update-ref", "-d", "refs/heads/feat/demo");
        check(await Rejects<IOException>(() => repo.FetchBranches("team/fork", default, source)), "deleted remote source fails explicit fetch");
    }
}
