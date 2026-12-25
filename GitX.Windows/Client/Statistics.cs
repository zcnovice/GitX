using System.Globalization;

namespace GitX.Client;

public sealed class Activity
{
    public DateOnly Today { get; } = DateOnly.FromDateTime(DateTime.Now);
    public DateOnly Start => Today.AddDays(-364 - ((int)Today.DayOfWeek + 6) % 7);
    public Dictionary<DateOnly, int> Days { get; } = [];
    public Dictionary<string, int> Authors { get; } = [];
    public Dictionary<string, int> Files { get; } = [];
    public List<string> Unavailable { get; } = [];
    public int Projects { get; internal set; }
    public int[] Weeks => Enumerable.Range(0, 53).Select(i =>
        Enumerable.Range(0, 7).Sum(d => Days.GetValueOrDefault(Start.AddDays(i * 7 + d)))).ToArray();

    public (int Current, int Longest) Streaks()
    {
        int current = 0, best = 0;
        var last = Days.ContainsKey(Today) ? Today : Today.AddDays(-1);
        for (var day = Start; day <= last; day = day.AddDays(1))
        {
            current = Days.ContainsKey(day) ? current + 1 : 0;
            best = Math.Max(current, best);
        }
        return (current, best);
    }
}

public sealed partial class Repository
{
    public static async Task<Activity> Statistics(IEnumerable<string> roots, CancellationToken token, bool includeFiles = true)
    {
        var activity = new Activity();
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var sync = new object();
        var pathsToRead = roots.ToArray();
        using var gate = new SemaphoreSlim(4);

        var tasks = pathsToRead.Select(async path =>
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                token.ThrowIfCancellationRequested();
                var fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
                var gitMarker = Path.Combine(fullRoot, ".git");
                var project = (Directory.Exists(gitMarker) || File.Exists(gitMarker))
                    ? new Repository(fullRoot, null)
                    : await Open(fullRoot, token).ConfigureAwait(false);
                var common = (await project.Git(["rev-parse", "--path-format=absolute", "--git-common-dir"], token)
                    .ConfigureAwait(false)).TrimEnd('\r', '\n');
                var canonicalCommon = Path.GetFullPath(common);
                lock (sync)
                {
                    if (!seen.Add(canonicalCommon)) return;
                }

                var historyTask = project.Git(["log", "--all", "--since=375 days ago", "--date=short", "--format=%ad%x09%aN"], token);
                var pathsTask = includeFiles
                    ? project.Git(["log", "--all", "-n", "300", "--name-only", "-z", "--format="], token)
                    : Task.FromResult("");
                await Task.WhenAll(historyTask, pathsTask).ConfigureAwait(false);
                var history = historyTask.Result;
                var paths = pathsTask.Result;

                var localDays = new Dictionary<DateOnly, int>();
                var localAuthors = new Dictionary<string, int>();
                foreach (var line in history.Split('\n'))
                {
                    if (line.Length < 12 || !DateOnly.TryParseExact(line[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date) || date < activity.Start || date > activity.Today) continue;
                    localDays[date] = localDays.GetValueOrDefault(date) + 1;
                    string author = line[11..].TrimEnd('\r');
                    localAuthors[author] = localAuthors.GetValueOrDefault(author) + 1;
                }

                var localFiles = new Dictionary<string, int>();
                if (includeFiles)
                {
                    var repoName = Path.GetFileName(project.Root);
                    foreach (var name in paths.Split('\0', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var key = pathsToRead.Length == 1 ? name : repoName + " / " + name;
                        localFiles[key] = localFiles.GetValueOrDefault(key) + 1;
                    }
                }

                lock (sync)
                {
                    activity.Projects++;
                    foreach (var (d, c) in localDays) activity.Days[d] = activity.Days.GetValueOrDefault(d) + c;
                    foreach (var (a, c) in localAuthors) activity.Authors[a] = activity.Authors.GetValueOrDefault(a) + c;
                    foreach (var (f, c) in localFiles) activity.Files[f] = activity.Files.GetValueOrDefault(f) + c;
                }
            }
            catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
            {
                lock (sync) activity.Unavailable.Add(path);
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return activity;
    }
}
