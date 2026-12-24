namespace GitX.Client;

public enum PushDestination { Normal, Upstream, CreateSameName }

public sealed record BranchPush(string Local, string Tip, string Upstream, string Remote, string RemoteRef, string PushRemote)
{
    public bool NeedsChoice => Remote.Length != 0 && Remote != "." && RemoteRef.StartsWith("refs/heads/", StringComparison.Ordinal)
        && RemoteRef != "refs/heads/" + Local;
    public string UpstreamLabel => $"{Remote}/{RemoteRef["refs/heads/".Length..]}";
    public string SameNameLabel => $"{PushRemote}/{Local}";
}

public sealed partial class Repository
{
    public async Task<BranchPush> PreparePush(CancellationToken token)
    {
        var head = (await Git(["symbolic-ref", "--quiet", "HEAD"], token, allowDifference: true)).TrimEnd();
        if (!head.StartsWith("refs/heads/", StringComparison.Ordinal))
            throw new InvalidOperationException("请先切换本地分支。 / Switch to a local branch first.");
        const string format = "%(refname)%00%(objectname)%00%(upstream)%00%(upstream:remotename)%00%(upstream:remoteref)%00%(push:remotename)";
        var fields = (await Git(["for-each-ref", "--format=" + format, head], token)).TrimEnd('\n', '\r').Split('\0');
        if (fields.Length != 6 || fields[0] != head)
            throw new InvalidOperationException("无法确认当前分支，请先提交。 / Create a commit before pushing.");
        return new(head["refs/heads/".Length..], fields[1], fields[2], fields[3], fields[4],
            fields[5].Length == 0 ? fields[3] : fields[5]);
    }

    public async Task<string> Push(string remote, string branch, bool tags, bool lease)
    {
        var plan = await PreparePush(default);
        if (plan.Local != branch) throw new InvalidOperationException("分支已变化。 / Branch changed.");
        return await Push(plan, PushDestination.Normal, tags, lease, remote);
    }

    public async Task<string> Push(BranchPush plan, PushDestination target, bool tags, bool lease, string? normalRemote = null)
    {
        if (await PreparePush(default) != plan)
            throw new InvalidOperationException("分支、提交或上游已变化，请重新推送。 / Branch, commit or upstream changed. Start again.");
        var (remote, dest) = target switch
        {
            PushDestination.Normal when !plan.NeedsChoice && normalRemote != null => (normalRemote, "refs/heads/" + plan.Local),
            PushDestination.Upstream when plan.NeedsChoice => (plan.Remote, plan.RemoteRef),
            PushDestination.CreateSameName when plan.NeedsChoice => (plan.PushRemote, "refs/heads/" + plan.Local),
            _ => throw new InvalidOperationException("请选择推送目标。 / Choose a push destination.")
        };
        if (!(await Names("remote", default)).Contains(remote))
            throw new InvalidOperationException("远端已变化，请重新选择。 / Remote changed. Select again.");
        List<string> args = ["push"];
        if (tags) args.Add("--tags");
        // An empty lease requires an absent ref, even if a fast-forward push would otherwise succeed.
        if (target == PushDestination.CreateSameName) args.Add($"--force-with-lease={dest}:");
        else if (lease) args.Add($"--force-with-lease={dest}");
        bool publish = target == PushDestination.Normal && plan.Upstream.Length == 0;
        if (publish) args.Add("--set-upstream");
        args.AddRange(["--", remote, (publish ? "refs/heads/" + plan.Local : plan.Tip) + ":" + dest]);
        return await Git(args.ToArray(), default);
    }
}
