using System.Text.Json;
using System.Xml.Linq;

namespace GitX.Client;

public sealed partial class Project
{
    public const double DefaultHistoryGraphFraction = 0.56;
    public const double MinHistoryGraphFraction = 0.22;
    public const double MaxHistoryGraphFraction = 0.82;
    public const double DefaultHistoryFileListWidth = 380;
    public const double MinHistoryFileListWidth = 220;
    public const double MaxHistoryFileListWidth = 520;

    public required string Root { get; init; }
    public string Group { get; set; } = "";
    public string Alias { get; set; } = "";
    public bool Pinned { get; set; }
    public string Draft { get; set; } = "";
    public string HistoryFocus { get; set; } = "both";
    public double? HistoryGraphFraction { get; set; }
    public double? HistoryFileListWidth { get; set; }
    public string Name => Alias.Length > 0 ? Alias : Path.GetFileName(Root);

    public string NormalizedHistoryFocus() =>
        HistoryFocus is "graph" or "both" or "details" ? HistoryFocus : "both";

    public double EffectiveHistoryGraphFraction() =>
        HistoryGraphFraction is double f && double.IsFinite(f) && f > 0 && f < 1
            ? Math.Clamp(f, MinHistoryGraphFraction, MaxHistoryGraphFraction)
            : DefaultHistoryGraphFraction;

    public double EffectiveHistoryFileListWidth() =>
        HistoryFileListWidth is double w && double.IsFinite(w) && w > 0
            ? Math.Clamp(w, MinHistoryFileListWidth, MaxHistoryFileListWidth)
            : DefaultHistoryFileListWidth;

    public void NormalizeHistoryLayout()
    {
        HistoryFocus = NormalizedHistoryFocus();
        HistoryGraphFraction = HistoryGraphFraction is double f && double.IsFinite(f) && f > 0 && f < 1
            ? Math.Clamp(f, MinHistoryGraphFraction, MaxHistoryGraphFraction)
            : null;
        HistoryFileListWidth = HistoryFileListWidth is double w && double.IsFinite(w) && w > 0
            ? Math.Clamp(w, MinHistoryFileListWidth, MaxHistoryFileListWidth)
            : null;
    }
}

public sealed class WorkspaceState
{
    public List<Project> Projects { get; init; } = [];
    public List<string> Groups { get; init; } = [];
    public HashSet<string> CollapsedGroups { get; init; } = [];
    public Assistant Assistant { get; set; } = new();
    public List<AIProfile> AIProfiles { get; init; } = [];
    public bool CheckUpdates { get; set; } = true;
    public bool AutoRefresh { get; set; } = true;
    public string SkippedVersion { get; set; } = "";
    public string Theme { get; set; } = "Default";
    public string Language { get; set; } = "";
    public int WindowWidth { get; set; } = 1320;
    public int WindowHeight { get; set; } = 840;
    public bool WindowMaximized { get; set; }
    public List<string> OpenTabs { get; init; } = [];
    public string ActiveTab { get; set; } = "";

    public AIProfile? CurrentAIProfile() => AIProfiles.FirstOrDefault(p =>
        string.Equals(p.Endpoint, Assistant.Endpoint.Trim(), StringComparison.Ordinal)
        && string.Equals(p.Model, Assistant.Model.Trim(), StringComparison.Ordinal)
        && string.Equals(p.ApiKey, Assistant.ApiKey.Trim(), StringComparison.Ordinal));

    public string SuggestedAIProfileName()
    {
        if (!Uri.TryCreate(Assistant.Endpoint.Trim(), UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host))
            return "";
        var host = uri.Host;
        if (!AIProfiles.Any(p => string.Equals(p.Name, host, StringComparison.OrdinalIgnoreCase))) return host;
        int n = 2;
        while (AIProfiles.Any(p => string.Equals(p.Name, $"{host} ({n})", StringComparison.OrdinalIgnoreCase))) n++;
        return $"{host} ({n})";
    }

    public void SaveAIProfile(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0 || string.IsNullOrWhiteSpace(Assistant.Endpoint) || string.IsNullOrWhiteSpace(Assistant.Model)) return;
        var profile = new AIProfile(trimmed, Assistant.Endpoint.Trim(), Assistant.Model.Trim(), Assistant.ApiKey.Trim());
        var idx = AIProfiles.FindIndex(p => string.Equals(p.Name, trimmed, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) AIProfiles[idx] = profile;
        else AIProfiles.Add(profile);
    }

    public void SelectAIProfile(AIProfile profile)
    {
        Assistant = new Assistant
        {
            Endpoint = profile.Endpoint,
            Model = profile.Model,
            ApiKey = profile.ApiKey,
            Prompt = Assistant.Prompt
        };
    }

    public void DeleteAIProfile(string name)
    {
        var current = CurrentAIProfile();
        if (current != null && string.Equals(current.Name, name, StringComparison.OrdinalIgnoreCase))
        {
            Assistant = new Assistant { Endpoint = "", Model = "", ApiKey = "", Prompt = Assistant.Prompt };
        }
        AIProfiles.RemoveAll(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public void AddGroup(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return;
        if (!Groups.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
            Groups.Add(trimmed);
    }

    public void RenameGroup(string oldName, string newName)
    {
        var from = oldName.Trim();
        var to = newName.Trim();
        if (from.Length == 0 || to.Length == 0 || string.Equals(from, to, StringComparison.Ordinal)) return;
        var idx = Groups.FindIndex(g => string.Equals(g, from, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0) Groups[idx] = to;
        else if (!Groups.Contains(to, StringComparer.OrdinalIgnoreCase)) Groups.Add(to);
        for (int i = Groups.Count - 1; i >= 0; i--)
            if (i != idx && string.Equals(Groups[i], to, StringComparison.OrdinalIgnoreCase) && idx >= 0)
                Groups.RemoveAt(i);
        foreach (var p in Projects)
            if (string.Equals(p.Group, from, StringComparison.OrdinalIgnoreCase))
                p.Group = to;
        if (CollapsedGroups.Remove(from)) CollapsedGroups.Add(to);
    }

    public void DeleteGroup(string name)
    {
        var target = name.Trim();
        if (target.Length == 0) return;
        Groups.RemoveAll(g => string.Equals(g, target, StringComparison.OrdinalIgnoreCase));
        foreach (var p in Projects)
            if (string.Equals(p.Group, target, StringComparison.OrdinalIgnoreCase))
                p.Group = "";
        CollapsedGroups.Remove(target);
    }

    public Project Remember(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var p = Projects.Find(x => string.Equals(x.Root, root, StringComparison.OrdinalIgnoreCase));
        if (p == null) { p = new Project { Root = root }; Projects.Add(p); }
        return p;
    }

    public static WorkspaceState Load(string file)
    {
        if (!File.Exists(file)) return new();
        var state = JsonSerializer.Deserialize<WorkspaceState>(File.ReadAllBytes(file)) ?? new();
        state.Assistant.ApiKey = SecretStore.Unprotect(state.Assistant.ApiKey);
        for (int i = 0; i < state.AIProfiles.Count; i++)
        {
            var p = state.AIProfiles[i];
            state.AIProfiles[i] = p with { ApiKey = SecretStore.Unprotect(p.ApiKey) };
        }
        foreach (var p in state.Projects)
            p.NormalizeHistoryLayout();
        return state;
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var persisted = new WorkspaceState
        {
            Projects = Projects,
            Groups = Groups,
            CollapsedGroups = CollapsedGroups,
            Assistant = new Assistant
            {
                Endpoint = Assistant.Endpoint,
                Model = Assistant.Model,
                ApiKey = SecretStore.Protect(Assistant.ApiKey),
                Prompt = Assistant.Prompt
            },
            AIProfiles = AIProfiles.Select(p => p with { ApiKey = SecretStore.Protect(p.ApiKey) }).ToList(),
            CheckUpdates = CheckUpdates,
            AutoRefresh = AutoRefresh,
            SkippedVersion = SkippedVersion,
            Theme = Theme,
            Language = Language,
            WindowWidth = WindowWidth,
            WindowHeight = WindowHeight,
            WindowMaximized = WindowMaximized,
            OpenTabs = [.. OpenTabs],
            ActiveTab = ActiveTab
        };
        var tmp = file + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, JsonSerializer.SerializeToUtf8Bytes(persisted));
            File.Move(tmp, file, true);
        }
        finally { File.Delete(tmp); }
    }

    private static readonly HashSet<string> IgnoredScanDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "bin", "obj", "dist", "build", "out", "target", "vendor",
        "Pods", "DerivedData", "venv", "__pycache__", "packages", "coverage",
        "tmp", "temp", "logs", "$RECYCLE.BIN", "System Volume Information", "AppData"
    };

    private static readonly EnumerationOptions ScanEnumerationOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
    };

    public static IEnumerable<string> Scan(string root, int depth = 3, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(root)) yield break;
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (!Directory.Exists(full)) yield break;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var match in ScanCore(full, depth, token))
            if (seen.Add(match)) yield return match;
    }

    private static IEnumerable<string> ScanCore(string root, int depth, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var gitPath = Path.Combine(root, ".git");
        if (Directory.Exists(gitPath) || File.Exists(gitPath))
        {
            yield return root;
            yield break;
        }
        if (depth < 1) yield break;
        IEnumerable<string> children;
        try { children = Directory.EnumerateDirectories(root, "*", ScanEnumerationOptions); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var path in children)
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(path);
            if (string.IsNullOrEmpty(name) || name.StartsWith('.') || IgnoredScanDirectories.Contains(name))
                continue;
            foreach (var match in ScanCore(Path.TrimEndingDirectorySeparator(path), depth - 1, token))
                yield return match;
        }
    }

    public static ImportCandidate[] ImportBookmarkCandidates(string file)
    {
        var xml = XDocument.Load(file);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<ImportCandidate>();
        foreach (var node in xml.Descendants().Where(n => n.Name.LocalName == "Path"))
        {
            var raw = node.Value.Trim();
            if (raw.Length == 0 || !Path.IsPathFullyQualified(raw)) continue;
            string full;
            try { full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(raw)); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { continue; }
            if (!seen.Add(full)) continue;
            var groups = node.Ancestors()
                .Where(a => a.Name.LocalName.Contains("Folder", StringComparison.OrdinalIgnoreCase)
                    || a.Attributes().Any(attr => attr.Name.LocalName == "type"
                        && attr.Value.Contains("Folder", StringComparison.OrdinalIgnoreCase)))
                .Select(a => a.Elements().FirstOrDefault(e => e.Name.LocalName == "Name")?.Value?.Trim())
                .Where(s => !string.IsNullOrEmpty(s)).Reverse();
            var name = Path.GetFileName(full);
            if (string.IsNullOrEmpty(name)) name = full;
            result.Add(new ImportCandidate(name, full, string.Join(" / ", groups), Directory.Exists(full)));
        }
        return [.. result];
    }

    public static IEnumerable<(string Path, string Group)> ImportBookmarks(string file) =>
        ImportBookmarkCandidates(file).Where(c => c.Exists).Select(c => (c.Path, c.Group));
}

public sealed record ImportCandidate(string Name, string Path, string Group, bool Exists);

public sealed record RepoSummary(string Root, bool Available, string Branch, int DirtyCount,
    int ConflictCount, int Ahead, int Behind, string LastSubject, long LastTimestamp);

public sealed partial class Repository
{
    public static async Task<RepoSummary> QuickSummary(string root, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new(root, false, "", 0, 0, 0, 0, "", 0);
        try
        {
            var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
            var gitMarker = Path.Combine(fullRoot, ".git");
            var repo = (Directory.Exists(gitMarker) || File.Exists(gitMarker))
                ? new Repository(fullRoot, null)
                : await Open(fullRoot, token).ConfigureAwait(false);

            async Task<(string Subject, long Timestamp)> ReadLatestCommitAsync()
            {
                try
                {
                    var log = await repo.Git(["log", "-1", "--format=%at%x1f%s"], token).ConfigureAwait(false);
                    var fields = log.Trim('\r', '\n').Split('\u001f', 2);
                    if (fields.Length >= 2)
                    {
                        long.TryParse(fields[0], out var parsedTs);
                        return (fields[1], parsedTs);
                    }
                }
                catch (IOException) { }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { }
                return ("", 0);
            }

            var statusTask = repo.Git(["--no-optional-locks", "status", "--porcelain=v2", "--branch", "-z", "-uall"], token);
            var logTask = ReadLatestCommitAsync();
            var rawStatus = await statusTask.ConfigureAwait(false);
            var (subject, ts) = await logTask.ConfigureAwait(false);

            var snap = Snapshot.Parse(rawStatus);
            int ahead = 0, behind = 0;
            foreach (var rec in rawStatus.Split('\0'))
            {
                if (!rec.StartsWith("# branch.ab ")) continue;
                foreach (var part in rec["# branch.ab ".Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (part.StartsWith('+')) int.TryParse(part[1..], out ahead);
                    else if (part.StartsWith('-')) int.TryParse(part[1..], out behind);
                }
            }
            int dirty = snap.Changes.Select(c => c.Path).Distinct(StringComparer.Ordinal).Count();
            int conflicts = snap.Changes.Count(c => c.Conflict);
            return new(repo.Root, true, snap.Branch, dirty, conflicts, ahead, behind, subject, ts);
        }
        catch (Exception e) when (e is IOException or FileNotFoundException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            return new(root, false, "", 0, 0, 0, 0, "", 0);
        }
    }

    public static async Task<(string Path, string Version)> GitEnvironment(CancellationToken token = default)
    {
        string git;
        try { git = Commands.FindGit(); }
        catch (FileNotFoundException) { return ("", ""); }
        try
        {
            var version = (await Commands.Run(git, Environment.CurrentDirectory, ["--version"], token).ConfigureAwait(false)).Trim();
            return (git, version);
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception)
        {
            return (git, "");
        }
    }

    public async Task<string[]> WatchPaths(CancellationToken token)
    {
        var metadata = await Git(["rev-parse", "--path-format=absolute", "--git-dir", "--git-common-dir"], token);
        return new[] { Root }.Concat(metadata.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(Path.GetFullPath).Where(p => !p.StartsWith(Root + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
