using System.Diagnostics;
using GitX.Client;

string bridge = Path.GetFullPath(args.Single());
string root = Directory.CreateTempSubdirectory("GitX 内部测试 ").FullName;
string file = Path.Combine(root, "-文件 [1].txt");
var token = CancellationToken.None;
int checks = 0;

void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"ok {++checks} - {name}");
}

async Task Git(params string[] arguments)
{
    var start = new ProcessStartInfo("git") { WorkingDirectory = root, UseShellExecute = false };
    foreach (var arg in arguments) start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    await process.WaitForExitAsync();
    if (process.ExitCode != 0) throw new Exception(string.Join(" ", arguments));
}

try
{
    await Git("init", "-q", "-b", "main");
    await Git("config", "user.name", "GitX Test");
    await Git("config", "user.email", "gitx@example.invalid");
    await Git("config", "commit.gpgsign", "false");
    await Git("config", "core.autocrlf", "false");
    await Git("config", "core.hooksPath", ".git/empty-hooks");
    var nested = Directory.CreateDirectory(Path.Combine(root, "nested"));
    var repo = await Repository.Open(nested.FullName, token, bridge);
    var initial = await repo.Status(token);
    Check(initial.Unborn && initial.Branch == "main" && (await repo.History(token)).Length == 0, "unborn branch");
    await File.WriteAllTextAsync(file, "第一行\r\n第二行\r\n");
    var added = (await repo.Status(token)).Changes.Single();
    Check(added.Code == '?' && added.Path == Path.GetFileName(file), "UTF-8, spaces and literal pathspecs");
    Check((await repo.Preview(added, token)).Count(l => l.Kind == "addition") == 2, "untracked CRLF preview");
    await repo.ToggleStage(added);
    var staged = (await repo.Status(token)).Changes.Single();
    Check(staged.Staged && staged.Code == 'A', "stage on unborn branch");
    await repo.ToggleStage(staged);
    Check(File.Exists(file) && (await repo.Status(token)).Changes.Single() == added, "unstage preserves new file");
    await repo.ToggleStage(added);
    await repo.CommitStaged("初次提交 🚀", await repo.Status(token));
    var initialCommit = (await repo.History(token)).Single();
    Check(initialCommit.Subject == "初次提交 🚀" && initialCommit.Lane == 0, "Swift commit graph and title");
    Check((await repo.Preview(initialCommit, token)).Any(l => l.Text == "第二行"), "commit details");
    await File.AppendAllTextAsync(file, "third\r\n");
    await repo.ToggleStage((await repo.Status(token)).Changes.Single());
    await File.AppendAllTextAsync(file, "fourth\r\n");
    var split = await repo.Status(token);
    Check(split.Changes.Count == 2, "same file staged and unstaged");
    var cached = await repo.Preview(split.Changes.Single(c => c.Staged), token);
    Check(cached.Any(l => l.Text == "third") && cached.All(l => l.Text != "fourth"), "index diff");
    await repo.CommitStaged("only staged", split);
    Check((await repo.Status(token)).Changes.Single().Staged == false, "commit leaves unstaged changes");
    await Git("add", "-A");
    await repo.CommitStaged("fourth", await repo.Status(token));
    await Git("mv", "--", Path.GetFileName(file), "renamed.txt");
    var rename = (await repo.Status(token)).Changes.Single();
    Check(rename.Original == Path.GetFileName(file) && rename.Code == 'R', "rename pair");
    await repo.ToggleStage(rename);
    Check((await repo.Status(token)).Changes.All(c => !c.Staged) && File.Exists(Path.Combine(root, "renamed.txt")), "unstage both rename paths");
    await Git("add", "-A");
    var before = await repo.Status(token);
    await File.AppendAllTextAsync(Path.Combine(root, "renamed.txt"), "index change\n");
    await Git("add", "-A");
    try
    {
        await repo.CommitStaged("should be rejected", before);
        throw new Exception("Expected stale index rejection");
    }
    catch (InvalidOperationException) { Check(true, "reject modified index after review"); }
    await repo.CommitStaged("rename", await repo.Status(token));
    await Git("switch", "-q", "-c", "feature");
    await File.WriteAllTextAsync(Path.Combine(root, "feature.txt"), "feature");
    await Git("add", "-A");
    await repo.CommitStaged("feature", await repo.Status(token));
    await Git("switch", "-q", "main");
    await Git("merge", "-q", "--no-ff", "-m", "merge", "feature");
    var merged = await repo.History(token);
    Check(merged[0].Outgoing.Length == 2 && merged.Any(row => row.Lane == 1), "merged history lanes");
    Check((await repo.Preview(merged[0], token)).Any(l => l.Text == "feature"), "merge first-parent preview");
    var conflict = Snapshot.Parse("u UU N... 100644 100644 100644 100644 aaa bbb ccc a b.txt\0").Changes.Single();
    Check(conflict.Conflict && conflict.Path == "a b.txt", "conflict file with spaces");
    await File.WriteAllBytesAsync(Path.Combine(root, "binary.bin"), [0, 255, 1, 0]);
    var binary = (await repo.Status(token)).Changes.Single();
    Check((await repo.Preview(binary, token)).All(l => l.Kind != "addition"), "binary preview");
    await File.WriteAllTextAsync(Path.Combine(root, "long.txt"), string.Concat(Enumerable.Repeat("line\n", 6100)));
    var longFile = (await repo.Status(token)).Changes.Single(c => c.Path == "long.txt");
    var truncated = await repo.Preview(longFile, token);
    Check(truncated.Any(l => l.Kind == "truncated") && truncated.Count(l => l.Kind == "addition") == 6000, "long diff limit");
    var state = new WorkspaceState();
    state.Remember(root).Group = "团队";
    state.Remember(root + Path.DirectorySeparatorChar).Pinned = true;
    string settings = Path.Combine(root, "local", "state.json");
    state.Save(settings);
    var project = WorkspaceState.Load(settings).Projects.Single();
    Check(project.Pinned && project.Group == "团队", "persistent groups and normalized tab identity");
    Check(WorkspaceState.Scan(root).Single() == root, "repository discovery");
    Check((await repo.WatchPaths(token)).Contains(repo.Root), "watch active working tree");
    var remote = Path.Combine(root, ".git", "upstream.git");
    await Git("init", "--bare", "-q", "-b", "main", remote);
    await repo.Action("remote", "origin", remote);
    await repo.Push("origin", "main", false, false);
    string clonePath = Path.Combine(root, ".git", "clone");
    await Repository.Create(clonePath, remote, token);
    var clone = await Repository.Open(clonePath, token, bridge);
    Check((await clone.History(token)).First().Hash == merged[0].Hash, "local push and clone");
    await repo.Action("create", "test-branch");
    await repo.Action("tag", "test-v1");
    Check((await repo.Names("tag", token)).Contains("test-v1"), "create tag");
    await repo.Action("untag", "test-v1");
    await repo.Action("switch", "main");
    await repo.Action("delete", "test-branch");
    await File.AppendAllTextAsync(Path.Combine(root, "feature.txt"), " change");
    await repo.Action("stash", "test-stash");
    Check((await repo.Status(token)).Changes.Count == 0, "stash including untracked files");
    await repo.Action("pop", (await repo.Names("stash", token)).Single());
    await Git("add", "feature.txt");
    await repo.CommitStaged("test pull", await repo.Status(token));
    await repo.Push("origin", "main", false, false);
    await clone.Fetch(token);
    await clone.Pull(false);
    Check((await clone.History(token)).First().Subject == "test pull", "fetch and pull local upstream");
    await File.WriteAllTextAsync(Path.Combine(root, "lines.txt"), string.Join("\n", Enumerable.Range(0, 40)) + "\n");
    await Git("add", "lines.txt");
    await repo.CommitStaged("base", await repo.Status(token));
    var linesPath = Path.Combine(root, "lines.txt");
    await File.WriteAllTextAsync(linesPath, (await File.ReadAllTextAsync(linesPath)).Replace("\n1\n", "\none\n").Replace("\n35\n", "\nlast\n"));
    var change = (await repo.Status(token)).Changes.Single(c => c.Path == "lines.txt");
    var hunks = await repo.Hunks(change);
    Check(hunks.Length == 2, "independent hunks");
    await repo.ApplyHunk(change, hunks[0], false);
    var pending = await repo.Status(token);
    Check(pending.Changes.Count(c => c.Path == "lines.txt") == 2, "stage single hunk");
    var partial = pending.Changes.Single(c => c.Path == "lines.txt" && c.Staged);
    await repo.ApplyHunk(partial, (await repo.Hunks(partial)).Single(), false);
    await repo.ApplyHunk(change, hunks[1], true);
    Check((await repo.Hunks(change)).Length == 1, "unstage and discard single hunk");
    await Git("add", "lines.txt");
    var groups = state.Remember(root);
    var groupSnapshot = await repo.Status(token);
    var selected = groupSnapshot.Changes.Single(c => c.Path == "long.txt");
    groups.Assign(selected, "docs");
    groups.Assign(change, Project.Protected);
    Check(groups.IsProtected(partial) && (await repo.Patch([selected])).Contains("+line"), "protected path and new file patch");
    var suggestion = await repo.AssistantDiff(groups, "docs", token);
    Check(suggestion.Length == 12000 && !suggestion.Contains("lines.txt"), "only selected non-protected files are sent");
    var ai = new Assistant();
    using var http = new HttpClient(new FakeAssistant());
    Check(await ai.Generate(http, "", suggestion, token) == "feat: example", "offline assistant with gateway response");
    ai.Endpoint = "http://example.invalid/v1";
    try { ai.Destination(); throw new Exception("Expected HTTPS enforcement"); }
    catch (InvalidOperationException) { Check(true, "reject non-local HTTP endpoint"); }
    await repo.CommitList(groups, "docs", "only docs", groupSnapshot);
    Check((await repo.Status(token)).Changes.Any(c => c.Path == "lines.txt" && c.Staged)
        && (await repo.Preview((await repo.History(token)).First(), token)).All(l => l.Text != "lines.txt"), "list-only commit preserves other index entries");
    var treesRoot = Path.Combine(root, "tree 另一个");
    await repo.AddTree(treesRoot, "temporary-tree", "HEAD", false);
    var trees = await repo.Worktrees(token);
    var tree = trees.Single(t => !t.Main);
    Check(tree.Branch == "temporary-tree" && (await Repository.Open(treesRoot, token, bridge)).Root == tree.Path, "create and open linked worktree");
    var stats = await Repository.Statistics([root, treesRoot], token);
    Check(stats.Projects == 1 && stats.Weeks.Length == 53 && stats.Weeks.Sum() == stats.Authors.Values.Sum()
        && stats.Files.Keys.Any(k => k.EndsWith("lines.txt")), "deduplicate worktrees in statistics");
    var statsNoFiles = await Repository.Statistics([root, treesRoot], token, includeFiles: false);
    Check(statsNoFiles.Projects == 1 && statsNoFiles.Weeks.Sum() > 0 && statsNoFiles.Files.Count == 0,
        "statistics without file scan skips hot files while keeping commit counts");
    await repo.ManageTree(tree, "lock");
    var locked = (await repo.Worktrees(token)).Single(t => !t.Main);
    Check(locked.Locked, "lock worktree");
    await repo.ManageTree(locked, "unlock");
    await repo.ManageTree(tree, "move", treesRoot + "-moved");
    await repo.ManageTree((await repo.Worktrees(token)).Single(t => !t.Main), "remove");
    Check((await repo.Worktrees(token)).Length == 1, "move and safely remove worktree");
    var diff3 = ConflictText.Parse("before\r\n<<<<<<< A\r\nleft\r\n||||||| base\r\nbase\r\n=======\r\nright\r\n>>>>>>> B\r\nafter");
    Check(diff3.Blocks.Single().Base == "base\r\n" && diff3.Resolve(["ok\r\n"]) == "before\r\nok\r\nafter", "diff3 preserves CRLF and context");
    await Git("add", "-A");
    await Git("commit", "-qm", "before conflict");
    await repo.Action("create", "incoming");
    await File.WriteAllTextAsync(linesPath, "incoming\n");
    await Git("commit", "-qam", "incoming");
    await repo.Action("switch", "main");
    await File.WriteAllTextAsync(linesPath, "ours\n");
    await Git("commit", "-qam", "ours");
    async Task Conflict()
    {
        try { await repo.Action("merge", "incoming"); throw new Exception("missing merge conflict"); }
        catch (IOException) { Check(await repo.Operation(token) == "merge", "detect interrupted merge"); }
    }
    await Conflict();
    await repo.Finish("merge", true);
    Check(await repo.Operation(token) == null && await File.ReadAllTextAsync(linesPath) == "ours\n", "abort merge");
    await Conflict();
    var unresolved = (await repo.Status(token)).Changes.Single(c => c.Conflict);
    var doc = (await repo.ReadConflict(unresolved))!;
    await repo.Resolve(unresolved, "edit", doc, doc.Resolve(["combined\n"]));
    await repo.Finish("merge", false);
    Check(await repo.Operation(token) == null && await File.ReadAllTextAsync(linesPath) == "combined\n", "resolve, stage and finish merge");
    var installed = new Version(0, 1, 4, 0);
    string ReleaseJson(string tag, bool draft, bool prerelease, string assetsJson) => $$"""
        {"tag_name":"{{tag}}","draft":{{draft.ToString().ToLowerInvariant()}},"prerelease":{{prerelease.ToString().ToLowerInvariant()}},"body":"notes","assets":[{{assetsJson}}]}
        """;
    string AssetJson(string name, string url, long size, string? digest = null) => digest == null
        ? $$"""{"name":"{{name}}","browser_download_url":"{{url}}","size":{{size}}}"""
        : $$"""{"name":"{{name}}","browser_download_url":"{{url}}","size":{{size}},"digest":"{{digest}}"}""";
    var payload = "GitX-Windows-test-installer"u8.ToArray();
    var validDigest = "sha256:" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)).ToLowerInvariant();
    var dmgAsset = AssetJson("GitX-v0.1.5.dmg", $"{Release.RepositoryUrl}/releases/download/v0.1.5/GitX-v0.1.5.dmg", 1024, validDigest);
    var winName = "GitX-v0.1.5-Windows-x64.exe";
    var winUrl = $"{Release.RepositoryUrl}/releases/download/v0.1.5/{winName}";
    var winAsset = AssetJson(winName, winUrl, payload.Length, validDigest);
    Check(Release.Parse(ReleaseJson("v0.1.5", false, false, dmgAsset), installed) == null, "ignore macOS-only release");
    Check(Release.Parse(ReleaseJson("v0.1.5", true, false, winAsset), installed) == null
        && Release.Parse(ReleaseJson("v0.1.5", false, true, winAsset), installed) == null
        && Release.Parse(ReleaseJson("v0.1.4", false, false, AssetJson("GitX-v0.1.4-Windows-x64.exe", $"{Release.RepositoryUrl}/releases/download/v0.1.4/GitX-v0.1.4-Windows-x64.exe", payload.Length, validDigest)), installed) == null,
        "ignore draft, prerelease and current version");
    foreach (var badAsset in new[] { AssetJson(winName, winUrl, payload.Length), AssetJson(winName, winUrl, payload.Length, "sha256:invalid") })
    {
        try
        {
            Release.Parse(ReleaseJson("v0.1.5", false, false, badAsset), installed);
            throw new Exception("Expected invalid digest rejection");
        }
        catch (InvalidDataException) { }
    }
    Check(true, "reject missing or invalid release digest");
    var parsedRelease = Release.Parse(ReleaseJson("v0.1.5", false, false, $"{dmgAsset},{winAsset}"), installed)!;
    Check(parsedRelease.Version == new Version(0, 1, 5) && parsedRelease.Download.AbsoluteUri == winUrl, "select Windows installer alongside macOS asset");
    var upToDateCheck = Release.ParseCheck(ReleaseJson("v0.1.4", false, false, winAsset), installed);
    var noWinCheck = Release.ParseCheck(ReleaseJson("v0.1.5", false, false, dmgAsset), installed);
    var availCheck = Release.ParseCheck(ReleaseJson("v0.1.5", false, false, $"{dmgAsset},{winAsset}"), installed);
    Check(upToDateCheck.Status == ReleaseCheckStatus.UpToDate && upToDateCheck.Release == null
        && noWinCheck.Status == ReleaseCheckStatus.NoWindowsAsset && noWinCheck.LatestVersion == new Version(0, 1, 5)
        && availCheck.Status == ReleaseCheckStatus.Available && availCheck.Release != null,
        "parse check distinguishes up-to-date, missing Windows asset and available update");
    var manifestJson = ReleaseJson("v0.1.5", false, false, $"{dmgAsset},{winAsset}");
    var manifestCache = new ReleaseCheckCache();
    var manifestCalls = 0;
    var manifestServer = new FakeReleaseServer(req =>
    {
        if (req.RequestUri!.AbsoluteUri == Release.LatestManifestUrl)
        {
            manifestCalls++;
            if (manifestCalls == 1)
            {
                var ok = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(manifestJson) };
                ok.Headers.TryAddWithoutValidation("ETag", "\"m-v015\"");
                return ok;
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotModified);
        }
        throw new Exception("Unexpected fallback request: " + req.RequestUri);
    });
    using (var manifestHttp = new HttpClient(manifestServer))
    {
        var first = await Release.CheckLatest(manifestHttp, installed, token, manifestCache);
        var second = await Release.CheckLatest(manifestHttp, installed, token, manifestCache);
        Check(first.Status == ReleaseCheckStatus.Available && second.Status == ReleaseCheckStatus.Available
            && manifestServer.Requests.Count == 2
            && manifestServer.Requests[0].Uri.AbsoluteUri == Release.LatestManifestUrl
            && manifestServer.Requests[1].IfNoneMatch == "\"m-v015\"",
            "check latest prefers static manifest and reuses ETag cache on 304");
    }
    var fallbackCache = new ReleaseCheckCache();
    var apiCalls = 0;
    var fallbackServer = new FakeReleaseServer(req =>
    {
        if (req.RequestUri!.AbsoluteUri == Release.LatestManifestUrl)
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        if (req.RequestUri!.AbsoluteUri == Release.LatestApiUrl)
        {
            apiCalls++;
            if (apiCalls == 1)
            {
                var ok = new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(manifestJson) };
                ok.Headers.TryAddWithoutValidation("ETag", "\"api-v015\"");
                return ok;
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotModified);
        }
        throw new Exception("Unexpected request: " + req.RequestUri);
    });
    using (var fallbackHttp = new HttpClient(fallbackServer))
    {
        var first = await Release.CheckLatest(fallbackHttp, installed, token, fallbackCache);
        var second = await Release.CheckLatest(fallbackHttp, installed, token, fallbackCache);
        Check(first.Status == ReleaseCheckStatus.Available && second.Status == ReleaseCheckStatus.Available
            && fallbackServer.Requests.Any(r => r.Uri.AbsoluteUri == Release.LatestApiUrl && r.IfNoneMatch == "\"api-v015\""),
            "check latest falls back to GitHub API on 404 and caches API ETag");
    }
    var resetUnix = DateTimeOffset.UtcNow.AddMinutes(30).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture);
    HttpResponseMessage RateLimitedResponse()
    {
        var res = new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden);
        res.Headers.Add("X-RateLimit-Remaining", "0");
        res.Headers.Add("X-RateLimit-Reset", resetUnix);
        return res;
    }
    var rateLimitUpToDateServer = new FakeReleaseServer(req =>
    {
        if (req.RequestUri!.AbsoluteUri == Release.LatestManifestUrl)
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        if (req.RequestUri!.AbsoluteUri == Release.LatestApiUrl)
            return RateLimitedResponse();
        if (req.Method == HttpMethod.Head && req.RequestUri!.AbsoluteUri == Release.LatestRedirectUrl)
        {
            var redir = new HttpResponseMessage(System.Net.HttpStatusCode.Found);
            redir.Headers.Location = new Uri($"{Release.RepositoryUrl}/releases/tag/v0.1.4");
            return redir;
        }
        throw new Exception("Unexpected request: " + req.RequestUri);
    });
    using (var rlHttp = new HttpClient(rateLimitUpToDateServer))
    {
        var upToDateRes = await Release.CheckLatest(rlHttp, installed, token, new ReleaseCheckCache());
        Check(upToDateRes.Status == ReleaseCheckStatus.UpToDate && upToDateRes.LatestVersion == new Version(0, 1, 4),
            "rate limit falls back to redirect probe and reports up-to-date");
    }
    var rateLimitNewerServer = new FakeReleaseServer(req =>
    {
        if (req.RequestUri!.AbsoluteUri == Release.LatestManifestUrl)
            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        if (req.RequestUri!.AbsoluteUri == Release.LatestApiUrl)
            return RateLimitedResponse();
        if (req.Method == HttpMethod.Head && req.RequestUri!.AbsoluteUri == Release.LatestRedirectUrl)
        {
            var redir = new HttpResponseMessage(System.Net.HttpStatusCode.Found);
            redir.Headers.Location = new Uri($"{Release.RepositoryUrl}/releases/tag/v0.2.0");
            return redir;
        }
        throw new Exception("Unexpected request: " + req.RequestUri);
    });
    using (var rlHttp = new HttpClient(rateLimitNewerServer))
    {
        string? rlMessage = null;
        try { await Release.CheckLatest(rlHttp, installed, token, new ReleaseCheckCache()); }
        catch (IOException ex) { rlMessage = ex.Message; }
        Check(rlMessage != null && rlMessage.Contains("v0.2.0") && rlMessage.Contains(":"),
            "rate limit error includes detected newer version and reset time");
    }
    Check(Release.ParseVersionFromRedirectUri(new Uri($"{Release.RepositoryUrl}/releases/tag/v0.2.0")) == new Version(0, 2, 0)
        && Release.ParseVersionFromRedirectUri(new Uri(Release.LatestRedirectUrl)) == null,
        "parse version from GitHub releases redirect URI");
    var mismatchRejected = false;
    try { Release.ClassifySignatureStatus("mismatch"); } catch (InvalidDataException) { mismatchRejected = true; }
    var emptyRejected = false;
    try { Release.ClassifySignatureStatus(""); } catch (InvalidDataException) { emptyRejected = true; }
    Check(Release.ClassifySignatureStatus("verified") == PublisherTrust.Verified
        && Release.ClassifySignatureStatus("unsigned") == PublisherTrust.UnsignedBuild
        && mismatchRejected && emptyRejected,
        "classify signature status allows matching signed or both-unsigned and rejects mismatch");
    var gitEnv = await Repository.GitEnvironment(token);
    Check(File.Exists(gitEnv.Path) && gitEnv.Version.Contains("git version", StringComparison.OrdinalIgnoreCase),
        "git environment returns executable path and version");
    var connAi = new Assistant();
    using (var testHttp = new HttpClient(new FakeAssistant()))
    {
        Check(await connAi.TestConnection(testHttp, "", token) == "feat: example", "assistant test connection succeeds with gateway response");
        var models = await connAi.ListModels(testHttp, "", token);
        Check(models.SequenceEqual(["deepseek-chat", "gpt-4o-mini"]), "assistant list models deduplicates and sorts gateway response");
    }
    var redactedErr = Assistant.BuildApiError(401, "invalid key sk-secret-12345", "sk-secret-12345");
    Check(redactedErr.Message.Contains("[REDACTED]") && !redactedErr.Message.Contains("sk-secret-12345"),
        "assistant api error redacts secret API key");
    var profState = new WorkspaceState();
    profState.Assistant = new Assistant { Endpoint = "https://api.openai.com/v1", Model = "gpt-4o-mini", ApiKey = "sk-a" };
    var firstSuggested = profState.SuggestedAIProfileName();
    profState.SaveAIProfile(firstSuggested);
    var dupSuggested = profState.SuggestedAIProfileName();
    profState.Assistant = new Assistant { Endpoint = "https://api.deepseek.com/v1", Model = "deepseek-chat", ApiKey = "sk-b" };
    profState.SaveAIProfile("DeepSeek");
    profState.SelectAIProfile(profState.AIProfiles.First());
    Check(firstSuggested == "api.openai.com" && dupSuggested == "api.openai.com (2)"
        && profState.CurrentAIProfile()?.Name == "api.openai.com"
        && profState.Assistant.Model == "gpt-4o-mini",
        "workspace saves, suggests unique names and switches AI profiles");
    profState.DeleteAIProfile("api.openai.com");
    Check(profState.AIProfiles.Count == 1 && profState.Assistant.Endpoint == "" && profState.Assistant.ApiKey == "",
        "deleting active AI profile clears current credentials");
    connAi.Endpoint = "http://example.invalid/v1";
    try { using var badConnHttp = new HttpClient(new FakeAssistant()); await connAi.TestConnection(badConnHttp, "", token); throw new Exception("Expected HTTPS enforcement"); }
    catch (InvalidOperationException) { Check(true, "assistant test connection rejects non-local HTTP endpoint"); }
    var progressValues = new List<int>();
    var progressDone = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
    using (var downloadHttp = new HttpClient(new FakeDownload(payload)))
    {
        var downloaded = await parsedRelease.DownloadVerified(downloadHttp, new Progress<int>(p =>
        {
            lock (progressValues) progressValues.Add(p);
            if (p == 100) progressDone.TrySetResult(p);
        }), token);
        try
        {
            Check((await File.ReadAllBytesAsync(downloaded)).SequenceEqual(payload), "download verified installer payload");
            Check(await progressDone.Task.WaitAsync(TimeSpan.FromSeconds(2)) == 100 && progressValues.Contains(100), "report download progress to 100%");
        }
        finally
        {
            if (File.Exists(downloaded)) File.Delete(downloaded);
            var tempDir = Path.GetDirectoryName(downloaded);
            if (tempDir != null && Directory.Exists(tempDir)) Directory.Delete(tempDir);
        }
    }
    var tampered = payload.ToArray();
    tampered[0] ^= 0xFF;
    using (var badHttp = new HttpClient(new FakeDownload(tampered)))
    {
        try
        {
            await parsedRelease.DownloadVerified(badHttp, null, token);
            throw new Exception("Expected SHA-256 mismatch rejection");
        }
        catch (InvalidDataException) { Check(true, "reject tampered installer payload"); }
    }
    using (var shortHttp = new HttpClient(new FakeDownload(payload[..^1])))
    {
        try
        {
            await parsedRelease.DownloadVerified(shortHttp, null, token);
            throw new Exception("Expected incomplete download rejection");
        }
        catch (InvalidDataException ex)
        {
            Check(ex.Message.Contains("Incomplete installer download", StringComparison.Ordinal),
                "distinguish incomplete installer download from sha256 mismatch");
        }
    }
    var inspectRoot = Path.Combine(root, ".git", "inspect-repo");
    Directory.CreateDirectory(inspectRoot);
    async Task InspectGit(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = inspectRoot, UseShellExecute = false };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new Exception("inspect git: " + string.Join(" ", arguments));
    }
    await InspectGit("init", "-q", "-b", "main");
    await InspectGit("config", "user.name", "Inspect Tester");
    await InspectGit("config", "user.email", "inspect@example.invalid");
    await InspectGit("config", "commit.gpgsign", "false");
    await InspectGit("config", "core.autocrlf", "false");
    await InspectGit("config", "core.hooksPath", ".git/empty-hooks");
    await File.WriteAllTextAsync(Path.Combine(inspectRoot, "alpha.txt"), "line1\nline2\nline3\nline4\nline5\n");
    await File.WriteAllBytesAsync(Path.Combine(inspectRoot, "blob.bin"), [0x01, 0x00, 0x02, 0xFF]);
    await File.WriteAllTextAsync(Path.Combine(inspectRoot, "big.txt"), string.Concat(Enumerable.Repeat("0123456789abcdef\n", 100)));
    await InspectGit("add", "-A");
    await InspectGit("commit", "-qm", "initial inspect commit");
    var inspectFirst = (await Repository.Open(inspectRoot, token, bridge));
    var c1 = (await inspectFirst.History(token)).Single().Hash;
    await InspectGit("mv", "alpha.txt", "beta.txt");
    await File.WriteAllTextAsync(Path.Combine(inspectRoot, "beta.txt"), "line1\nline2-edited\nline3\nline4\nline5\nline6\n");
    await InspectGit("add", "-A");
    await InspectGit("commit", "-qm", "rename alpha to beta and edit");
    var c2 = (await inspectFirst.History(token)).First().Hash;
    var fHistory = await inspectFirst.FileHistory("beta.txt", follow: true, token: token);
    Check(fHistory.Length == 2 && fHistory[0].Status == "R" && fHistory[0].PreviousPath == "alpha.txt" && fHistory[1].Path == "alpha.txt",
        "file history follows rename across commits");
    await File.WriteAllTextAsync(Path.Combine(inspectRoot, "beta.txt"), "line1\nline2-edited\nline3\nline4\nline5\nline6\nwip-line\n");
    var blameLines = await inspectFirst.Blame("beta.txt", token: token);
    Check(blameLines.Length == 7
        && blameLines[0].Hash == c1 && blameLines[0].BlockStart
        && blameLines[1].Hash == c2 && blameLines[1].BlockStart && blameLines[1].PreviousHash == c1 && blameLines[1].PreviousPath == "alpha.txt"
        && blameLines[2].Hash == c1 && blameLines[2].BlockStart
        && blameLines[5].Hash == c2 && blameLines[5].BlockStart
        && blameLines[6].Uncommitted && blameLines[6].ShortHash == "WIP" && blameLines[6].Content == "wip-line",
        "blame parses committed, previous, block starts and WIP lines");
    var treeEntries = await inspectFirst.Tree(c2, token);
    Check(treeEntries.Any(e => e.Path == "beta.txt" && e.Size > 0) && treeEntries.All(e => e.Path != "alpha.txt"),
        "historical tree lists blobs at commit");
    var textBlob = await inspectFirst.ReadFileAt(c1, "alpha.txt", token: token);
    var binBlob = await inspectFirst.ReadFileAt(c1, "blob.bin", token: token);
    var truncBlob = await inspectFirst.ReadFileAt(c1, "big.txt", maxBytes: 128, token: token);
    Check(!textBlob.IsBinary && !textBlob.IsTruncated && textBlob.Text == "line1\nline2\nline3\nline4\nline5\n"
        && binBlob.IsBinary && truncBlob.IsTruncated && truncBlob.ByteSize > 128,
        "read historical text, binary and truncated files");
    var revDiff = await inspectFirst.FileDiff("beta.txt", c1, "alpha.txt", c2, token);
    var workDiff = await inspectFirst.FileDiff("beta.txt", c2, token: token);
    Check(revDiff.Any(l => l.Kind == "addition" && l.Text == "line2-edited")
        && workDiff.Any(l => l.Kind == "addition" && l.Text == "wip-line"),
        "file diff between revisions and vs working tree");
    await inspectFirst.RestoreFile("beta.txt", c2, token: token);
    Check(await File.ReadAllTextAsync(Path.Combine(inspectRoot, "beta.txt")) == "line1\nline2-edited\nline3\nline4\nline5\nline6\n",
        "restore file from historical revision");
    try
    {
        await inspectFirst.RestoreFile("beta.txt", c2, "../escape.txt", token);
        throw new Exception("Expected path traversal rejection");
    }
    catch (InvalidOperationException) { Check(true, "reject path traversal in RestoreFile"); }
    var compareRoot = Path.Combine(root, ".git", "compare-repo");
    Directory.CreateDirectory(compareRoot);
    async Task CompareGit(params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = compareRoot, UseShellExecute = false };
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new Exception("compare git: " + string.Join(" ", arguments));
    }
    await CompareGit("init", "-q", "-b", "main");
    await CompareGit("config", "user.name", "Compare Tester");
    await CompareGit("config", "user.email", "compare@example.invalid");
    await CompareGit("config", "commit.gpgsign", "false");
    await CompareGit("config", "core.autocrlf", "false");
    await CompareGit("config", "core.hooksPath", ".git/empty-hooks");
    await File.WriteAllTextAsync(Path.Combine(compareRoot, "common.txt"), "base1\nbase2\nbase3\nbase4\n");
    await CompareGit("add", "-A");
    await CompareGit("commit", "-qm", "base");
    await CompareGit("switch", "-q", "-c", "topic");
    await CompareGit("mv", "common.txt", "renamed-common.txt");
    await File.WriteAllTextAsync(Path.Combine(compareRoot, "topic.txt"), "topic line\n");
    await File.WriteAllBytesAsync(Path.Combine(compareRoot, "asset.bin"), [0, 1, 2, 3]);
    await CompareGit("add", "-A");
    await CompareGit("commit", "-qm", "topic changes");
    await CompareGit("switch", "-q", "main");
    await File.WriteAllTextAsync(Path.Combine(compareRoot, "main-only.txt"), "main line\n");
    await CompareGit("add", "-A");
    await CompareGit("commit", "-qm", "main diverges");
    var cmpRepo = await Repository.Open(compareRoot, token, bridge);
    var mainEnd = new CompareEndpoint("branch", "main", "main");
    var topicEnd = new CompareEndpoint("branch", "topic", "topic");
    var workEnd = CompareEndpoint.WorkingTree("Working");
    var twoDot = await cmpRepo.Compare(mainEnd, topicEnd, false, token);
    var threeDot = await cmpRepo.Compare(mainEnd, topicEnd, true, token);
    Check(twoDot.Files.Any(f => f.Path == "main-only.txt")
        && threeDot.Files.All(f => f.Path != "main-only.txt")
        && threeDot.Files.Any(f => f.Path == "renamed-common.txt" && f.Status == "R" && f.OldPath == "common.txt")
        && threeDot.Files.Any(f => f.Path == "asset.bin" && f.IsBinary)
        && twoDot.Ahead.Length == 1 && twoDot.BehindCount == 1
        && threeDot.Ahead.Length == 1 && threeDot.BehindCount == 1,
        "compare distinguishes two-dot vs three-dot, renames, binary, ahead/behind");
    await File.WriteAllTextAsync(Path.Combine(compareRoot, "main-only.txt"), "main line\nworking edit\n");
    var branchToWork = await cmpRepo.Compare(mainEnd, workEnd, false, token);
    var workToBranch = await cmpRepo.Compare(workEnd, mainEnd, false, token);
    var forwardDiff = await cmpRepo.CompareFileDiff(mainEnd, workEnd, false, "main-only.txt", token: token);
    var reverseDiff = await cmpRepo.CompareFileDiff(workEnd, mainEnd, false, "main-only.txt", token: token);
    Check(branchToWork.Files.Any(f => f.Path == "main-only.txt" && f.Additions == 1)
        && workToBranch.Files.Any(f => f.Path == "main-only.txt" && f.Deletions == 1)
        && forwardDiff.Any(l => l.Kind == "addition" && l.Text == "working edit")
        && reverseDiff.Any(l => l.Kind == "deletion" && l.Text == "working edit"),
        "compare working tree forward and reverse (-R)");
    var parsedCompare = Repository.ParseCompareFiles("2\t1\t\0old.txt\0new.txt\0-\t-\timg.png\0", "R100\0old.txt\0new.txt\0A\0img.png\0");
    Check(parsedCompare.Length == 2 && parsedCompare[0].OldPath == "old.txt" && parsedCompare[0].Path == "new.txt"
        && parsedCompare[0].Additions == 2 && parsedCompare[0].Deletions == 1 && parsedCompare[1].IsBinary,
        "parse NUL-delimited numstat and name-status rename/binary");
    var topicCommit = (await cmpRepo.History(token)).First(c => c.Subject == "topic changes");
    var commitFiles = await cmpRepo.CommitFiles(topicCommit.Hash, token);
    var singleFileDiff = await cmpRepo.PreviewCommitFile(topicCommit.Hash, "topic.txt", token: token);
    Check(commitFiles.Any(f => f.Path == "topic.txt" && f.Additions == 1)
        && commitFiles.Any(f => f.Path == "renamed-common.txt" && f.Status == "R" && f.OldPath == "common.txt")
        && commitFiles.Any(f => f.Path == "asset.bin" && f.IsBinary)
        && singleFileDiff.Any(l => l.Kind == "addition" && l.Text == "topic line")
        && singleFileDiff.All(l => l.Text != "common.txt"),
        "list commit files and preview single commit file diff");
    var groupState = new WorkspaceState();
    groupState.AddGroup("Tools");
    var gp = groupState.Remember(compareRoot);
    gp.Group = "Tools";
    groupState.CollapsedGroups.Add("Tools");
    groupState.RenameGroup("Tools", "Utilities");
    Check(groupState.Groups.Contains("Utilities") && !groupState.Groups.Contains("Tools")
        && gp.Group == "Utilities" && groupState.CollapsedGroups.Contains("Utilities"),
        "rename group updates projects and collapsed state");
    groupState.DeleteGroup("Utilities");
    Check(groupState.Groups.Count == 0 && gp.Group == "" && groupState.CollapsedGroups.Count == 0,
        "delete group clears group assignment and collapsed state");
    var clProject = new Project { Root = compareRoot };
    var clFile = new Change("src/app.cs", null, 'M', false);
    clProject.AddList("feature");
    clProject.Assign(clFile, "feature");
    clProject.Drafts["feature"] = "feat: wip";
    clProject.CollapsedLists.Add("feature");
    clProject.RenameList("feature", "backend");
    Check(clProject.Lists.Contains("backend") && !clProject.Lists.Contains("feature")
        && clProject.GroupOf(clFile) == "backend"
        && clProject.Drafts.GetValueOrDefault("backend") == "feat: wip"
        && clProject.CollapsedLists.Contains("backend"),
        "rename changelist migrates assignments, drafts and collapsed state");
    clProject.DeleteList("backend");
    Check(clProject.Lists.Count == 0 && clProject.GroupOf(clFile) == ""
        && clProject.Drafts.Count == 0 && clProject.CollapsedLists.Count == 0,
        "delete changelist resets assignments and clears metadata");
    var okSummary = await Repository.QuickSummary(compareRoot, token);
    var missingSummary = await Repository.QuickSummary(Path.Combine(compareRoot, "does-not-exist"), token);
    Check(okSummary.Available && okSummary.Branch == "main" && okSummary.DirtyCount == 1
        && okSummary.LastSubject == "main diverges" && !missingSummary.Available,
        "quick summary reports branch, dirty count, commit and missing path");
    var scanRoot = Path.Combine(root, ".git", "scan-fixture");
    var goodRepo = Path.Combine(scanRoot, "good-repo");
    var nestedRepo = Path.Combine(scanRoot, "group", "nested-repo");
    Directory.CreateDirectory(Path.Combine(goodRepo, ".git"));
    Directory.CreateDirectory(nestedRepo);
    await File.WriteAllTextAsync(Path.Combine(nestedRepo, ".git"), "gitdir: ../.git/worktrees/nested\n");
    foreach (var ignored in new[] { "node_modules", ".hidden", "dist", "target", "bin" })
        Directory.CreateDirectory(Path.Combine(scanRoot, ignored, "fake-repo", ".git"));
    var scanned = WorkspaceState.Scan(scanRoot, 3, token).ToArray();
    Check(scanned.Length == 2
        && scanned.Contains(Path.TrimEndingDirectorySeparator(Path.GetFullPath(goodRepo)), StringComparer.OrdinalIgnoreCase)
        && scanned.Contains(Path.TrimEndingDirectorySeparator(Path.GetFullPath(nestedRepo)), StringComparer.OrdinalIgnoreCase),
        "scan skips build/cache/hidden directories and finds valid repos");
    var bookmarkXml = Path.Combine(root, ".git", "bookmarks.xml");
    var missingRepo = Path.Combine(scanRoot, "missing-repo");
    await File.WriteAllTextAsync(bookmarkXml, $"""
        <ArrayOfTreeViewNode>
          <TreeViewNode xsi:type="BookmarkFolderNode" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
            <Name>Work</Name>
            <Children>
              <TreeViewNode xsi:type="BookmarkFolderNode">
                <Name>Backend</Name>
                <Children>
                  <TreeViewNode xsi:type="BookmarkNode"><Path>{System.Security.SecurityElement.Escape(goodRepo)}</Path></TreeViewNode>
                  <TreeViewNode xsi:type="BookmarkNode"><Path>{System.Security.SecurityElement.Escape(goodRepo + Path.DirectorySeparatorChar)}</Path></TreeViewNode>
                  <TreeViewNode xsi:type="BookmarkNode"><Path>{System.Security.SecurityElement.Escape(missingRepo)}</Path></TreeViewNode>
                  <TreeViewNode xsi:type="BookmarkNode"><Path>relative/path</Path></TreeViewNode>
                </Children>
              </TreeViewNode>
            </Children>
          </TreeViewNode>
        </ArrayOfTreeViewNode>
        """);
    var candidates = WorkspaceState.ImportBookmarkCandidates(bookmarkXml);
    Check(candidates.Length == 2
        && candidates.Any(c => c.Name == "good-repo" && c.Group == "Work / Backend" && c.Exists)
        && candidates.Any(c => c.Name == "missing-repo" && c.Group == "Work / Backend" && !c.Exists),
        "import bookmark candidates deduplicate, preserve groups and flag missing paths");
    Check(Repository.DeriveRepoFolderName("https://github.com/zcnovice/GitX.git") == "GitX"
        && Repository.DeriveRepoFolderName("https://github.com/zcnovice/GitX/") == "GitX"
        && Repository.DeriveRepoFolderName("git@github.com:zcnovice/my-repo.git") == "my-repo"
        && Repository.DeriveRepoFolderName("https://example.com/team/app") == "app",
        "derive repository folder name from HTTPS and SSH URLs");
    var suggestedWt = Repository.SuggestWorktreePath(Path.Combine(root, "MainRepo"), "feat/worktree ui:test");
    Check(suggestedWt == Path.Combine(root, "MainRepo-feat-worktree-ui-test"),
        "suggest safe sibling worktree path from branch label");
    await repo.Action("branch", "no-checkout-branch");
    Check((await repo.Names("local", token)).Contains("no-checkout-branch")
        && (await repo.Status(token)).Branch == "main",
        "create branch without switching checkout");
    await repo.Action("delete", "no-checkout-branch");
    await repo.CreateTag("v-ann", "HEAD", "release note");
    Check((await repo.Names("tag", token)).Contains("v-ann"), "create annotated tag");
    await repo.Action("untag", "v-ann");
    await File.AppendAllTextAsync(Path.Combine(root, "feature.txt"), " stash-opt");
    await repo.Stash("", includeUntracked: false);
    var optStash = (await repo.Names("stash", token)).First();
    await repo.Action("pop", optStash);
    Check((await File.ReadAllTextAsync(Path.Combine(root, "feature.txt"))).EndsWith("stash-opt"),
        "stash without message and without untracked flag");
    await Git("checkout", "--", "feature.txt");
    var batchA = Path.Combine(root, "batch-one.txt");
    var batchB = Path.Combine(root, "batch two.txt");
    await File.WriteAllTextAsync(batchA, "a");
    await File.WriteAllTextAsync(batchB, "b");
    try
    {
        var preBatch = (await repo.Status(token)).Changes
            .Where(c => c.Path is "batch-one.txt" or "batch two.txt").ToArray();
        await repo.StageBatch(preBatch, true, token);
        var stagedBatch = (await repo.Status(token)).Changes
            .Where(c => c.Path is "batch-one.txt" or "batch two.txt").ToArray();
        bool allStaged = stagedBatch.Length == 2 && stagedBatch.All(c => c.Staged);
        await repo.StageBatch(stagedBatch, false, token);
        var unstagedBatch = (await repo.Status(token)).Changes
            .Where(c => c.Path is "batch-one.txt" or "batch two.txt").ToArray();
        Check(allStaged && unstagedBatch.Length == 2 && unstagedBatch.All(c => !c.Staged),
            "stage batch stages and unstages multiple files including spaces");
    }
    finally
    {
        if (File.Exists(batchA)) File.Delete(batchA);
        if (File.Exists(batchB)) File.Delete(batchB);
    }
    var editorSpec = ExternalApps.BuildLaunchSpec(new ExternalApp("vscode", "VS Code", false, "C:\\Apps\\Code.exe"), root);
    var wtSpec = ExternalApps.BuildLaunchSpec(new ExternalApp("wt", "Windows Terminal", true, "wt.exe"), root);
    var bashSpec = ExternalApps.BuildLaunchSpec(new ExternalApp("git-bash", "Git Bash", true, "git-bash.exe"), root);
    var pwshSpec = ExternalApps.BuildLaunchSpec(new ExternalApp("pwsh", "PowerShell 7", true, "pwsh.exe"), root);
    var cleanRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    Check(editorSpec.Arguments.SequenceEqual([cleanRoot])
        && wtSpec.Arguments.SequenceEqual(["-d", cleanRoot])
        && bashSpec.Arguments.SequenceEqual([$"--cd={cleanRoot}"])
        && pwshSpec.Arguments.SequenceEqual(["-NoExit", "-WorkingDirectory", cleanRoot]),
        "external app launch specs build safe arguments for editors and terminals");
    await BranchChecks.Run(root, Git, Check);
    var sampleMd = """
        ## GitX v0.2.0

        本版本包含 **macOS** 与 `Windows` 升级，详见 [Release](https://github.com/zcnovice/GitX/releases)。

        > **提示**：早期版本请随时反馈。

        ### 更新列表

        - **AI 配置**：支持 `/models` 拉取
          - 二级缩进项
        1. 第一步

        ```bash
        git push origin main
        ```

        ---
        """;
    var mdBlocks = ReleaseNotes.Parse(sampleMd, "0.2.0");
    Check(mdBlocks.Length == 8
        && mdBlocks[0].Kind == ReleaseNoteBlockKind.Paragraph
        && mdBlocks[0].Spans.Any(s => s.Bold && s.Text == "macOS")
        && mdBlocks[0].Spans.Any(s => s.Code && s.Text == "Windows")
        && mdBlocks[0].Spans.Any(s => s.LinkUrl == "https://github.com/zcnovice/GitX/releases")
        && mdBlocks[1].Kind == ReleaseNoteBlockKind.Quote
        && mdBlocks[2].Kind == ReleaseNoteBlockKind.Heading && mdBlocks[2].Level == 3
        && mdBlocks[3].Kind == ReleaseNoteBlockKind.ListItem && mdBlocks[3].Level == 0
        && mdBlocks[4].Kind == ReleaseNoteBlockKind.ListItem && mdBlocks[4].Level == 1
        && mdBlocks[5].Kind == ReleaseNoteBlockKind.ListItem && mdBlocks[5].Marker == "1."
        && mdBlocks[6].Kind == ReleaseNoteBlockKind.CodeBlock && mdBlocks[6].RawText == "git push origin main"
        && mdBlocks[7].Kind == ReleaseNoteBlockKind.Divider,
        "release notes parser strips duplicate title and parses headings, quotes, lists, code and links");
    var unsafeSpans = ReleaseNotes.ParseInline("[bad](javascript:alert(1)) **unclosed `code");
    Check(unsafeSpans.All(s => s.LinkUrl == null) && unsafeSpans.Any(s => s.Text.Contains("**unclosed")),
        "release notes parser blocks unsafe link schemes and preserves unclosed markers");
    var dpapiRoundTripOk = OperatingSystem.IsWindows()
        ? SecretStore.Protect("sk-test-secret-123") is var enc
            && enc.StartsWith(SecretStore.Prefix, StringComparison.Ordinal)
            && !enc.Contains("sk-test-secret-123", StringComparison.Ordinal)
            && SecretStore.Unprotect(enc) == "sk-test-secret-123"
        : SecretStore.Protect("sk-test-secret-123") == "sk-test-secret-123";
    Check(SecretStore.Protect("") == ""
        && SecretStore.Unprotect("") == ""
        && SecretStore.Unprotect("legacy-plain-key") == "legacy-plain-key"
        && SecretStore.Unprotect("dpapi:!!!") == ""
        && dpapiRoundTripOk,
        "secret store handles legacy plaintext, corrupt payloads, and DPAPI protection on Windows");
    var secretFile = Path.Combine(root, ".git", "secret-workspace.json");
    var legacyJson = """
        {
          "Assistant": { "Endpoint": "https://api.example.com/v1", "Model": "gpt-4o", "ApiKey": "sk-legacy-123", "Prompt": "custom" },
          "AIProfiles": [{ "Name": "api.example.com", "Endpoint": "https://api.example.com/v1", "Model": "gpt-4o", "ApiKey": "sk-profile-456" }]
        }
        """;
    await File.WriteAllTextAsync(secretFile, legacyJson);
    var loadedSecretState = WorkspaceState.Load(secretFile);
    bool legacyLoaded = loadedSecretState.Assistant.ApiKey == "sk-legacy-123"
        && loadedSecretState.AIProfiles.Count == 1
        && loadedSecretState.AIProfiles[0].ApiKey == "sk-profile-456";
    loadedSecretState.WindowWidth = 1480;
    loadedSecretState.WindowHeight = 920;
    loadedSecretState.WindowMaximized = true;
    loadedSecretState.OpenTabs.Add(root);
    loadedSecretState.ActiveTab = root;
    loadedSecretState.Save(secretFile);
    var rawSavedJson = await File.ReadAllTextAsync(secretFile);
    var reloadedSecretState = WorkspaceState.Load(secretFile);
    bool persistedEncryptedOk = !OperatingSystem.IsWindows()
        || (!rawSavedJson.Contains("sk-legacy-123", StringComparison.Ordinal)
            && !rawSavedJson.Contains("sk-profile-456", StringComparison.Ordinal)
            && rawSavedJson.Contains("dpapi:", StringComparison.Ordinal));
    Check(legacyLoaded
        && loadedSecretState.Assistant.ApiKey == "sk-legacy-123"
        && loadedSecretState.AIProfiles[0].ApiKey == "sk-profile-456"
        && reloadedSecretState.Assistant.ApiKey == "sk-legacy-123"
        && reloadedSecretState.AIProfiles[0].ApiKey == "sk-profile-456"
        && reloadedSecretState.Assistant.Prompt == "custom"
        && reloadedSecretState.WindowWidth == 1480
        && reloadedSecretState.WindowHeight == 920
        && reloadedSecretState.WindowMaximized
        && reloadedSecretState.OpenTabs.SequenceEqual([root])
        && reloadedSecretState.ActiveTab == root
        && persistedEncryptedOk,
        "workspace state migrates legacy plaintext keys and preserves profiles and session across save/load");
    var fullHist = await repo.History(token);
    var oneHist = await repo.History(token, limit: 1);
    Check(fullHist.Length > 1
        && oneHist.Length == 1
        && fullHist.Any(c => c.Refs is { Length: > 0 } refs && refs.Any(r => r.Contains("main", StringComparison.Ordinal))),
        "history returns ref badges and respects pagination limit");
    var oldestHist = fullHist[^1];
    var lookedUpCommit = await repo.LookupCommit(oldestHist.Hash, token);
    var missingCommit = await repo.LookupCommit("0000000000000000000000000000000000000000", token);
    Check(lookedUpCommit != null
        && lookedUpCommit.Hash == oldestHist.Hash
        && lookedUpCommit.Subject == oldestHist.Subject
        && missingCommit == null,
        "lookup commit resolves existing revision and returns null for missing commit");
    var layoutFile = Path.Combine(root, ".git", "history-layout-workspace.json");
    var layoutState = new WorkspaceState();
    var validProj = layoutState.Remember(root);
    validProj.HistoryFocus = "details";
    validProj.HistoryGraphFraction = 0.65;
    validProj.HistoryFileListWidth = 420;
    layoutState.Save(layoutFile);
    var reloadedLayout = WorkspaceState.Load(layoutFile);
    var reloadedProj = reloadedLayout.Remember(root);
    Check(reloadedProj.HistoryFocus == "details"
        && reloadedProj.HistoryGraphFraction == 0.65
        && reloadedProj.HistoryFileListWidth == 420,
        "workspace state persists valid per-repo history layout");
    var corruptLayoutJson = $$"""
        {
          "Projects": [
            {
              "Root": {{System.Text.Json.JsonSerializer.Serialize(root)}},
              "HistoryFocus": "invalid",
              "HistoryGraphFraction": 1.5,
              "HistoryFileListWidth": -20
            },
            {
              "Root": {{System.Text.Json.JsonSerializer.Serialize(Path.Combine(root, "clamp"))}},
              "HistoryFocus": "graph",
              "HistoryGraphFraction": 0.05,
              "HistoryFileListWidth": 900
            }
          ]
        }
        """;
    await File.WriteAllTextAsync(layoutFile, corruptLayoutJson);
    var normalizedLayout = WorkspaceState.Load(layoutFile);
    var invalidProj = normalizedLayout.Projects[0];
    var clampedProj = normalizedLayout.Projects[1];
    Check(invalidProj.HistoryFocus == "both"
        && invalidProj.HistoryGraphFraction == null
        && invalidProj.EffectiveHistoryGraphFraction() == Project.DefaultHistoryGraphFraction
        && invalidProj.HistoryFileListWidth == null
        && invalidProj.EffectiveHistoryFileListWidth() == Project.DefaultHistoryFileListWidth
        && clampedProj.HistoryFocus == "graph"
        && clampedProj.HistoryGraphFraction == Project.MinHistoryGraphFraction
        && clampedProj.HistoryFileListWidth == Project.MaxHistoryFileListWidth,
        "workspace state normalizes invalid and out-of-range per-repo history layout values");
    var amendFile = Path.Combine(root, "amend-test.txt");
    await File.WriteAllTextAsync(amendFile, "amend");
    var amendSnap = await repo.Status(token);
    await repo.StageBatch(amendSnap.Changes.Where(c => c.Path == "amend-test.txt"), true, token);
    await repo.CommitStaged("before amend", await repo.Status(token));
    var beforeAmendMsg = await repo.LastCommitMessage(token);
    await repo.CommitStaged("after amend", await repo.Status(token), amend: true);
    var afterAmendMsg = await repo.LastCommitMessage(token);
    Check(beforeAmendMsg == "before amend" && afterAmendMsg == "after amend",
        "last commit message reads HEAD and amend updates message without staged files");
    using var cancelled = new CancellationTokenSource();
    cancelled.Cancel();
    try { await repo.History(cancelled.Token); throw new Exception("Expected cancellation"); }
    catch (OperationCanceledException) { Check(true, "cancelled read"); }
}
finally
{
    // Windows Git marks object files read-only.
    if (OperatingSystem.IsWindows())
        foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            File.SetAttributes(path, FileAttributes.Normal);
    Directory.Delete(root, true);
}
