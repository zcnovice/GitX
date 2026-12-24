using System.Diagnostics;

namespace GitX.Client;

public sealed record ExternalApp(string Id, string Name, bool IsTerminal, string Executable);

public sealed record ExternalLaunchSpec(string Executable, string[] Arguments, string WorkingDirectory);

public static class ExternalApps
{
    private static ExternalApp[]? cachedApps;

    public static ExternalApp[] DetectInstalled(bool forceRefresh = false)
    {
        if (!forceRefresh && cachedApps != null) return cachedApps;
        if (!OperatingSystem.IsWindows()) return cachedApps = [];

        var pathDirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim('"'))
            .Where(Path.IsPathFullyQualified)
            .ToArray();
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        string? FindExecutable(params string[] candidates)
        {
            foreach (var candidate in candidates)
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                if (Path.IsPathFullyQualified(candidate))
                {
                    if (File.Exists(candidate)) return candidate;
                    continue;
                }
                foreach (var dir in pathDirs)
                {
                    var full = Path.Combine(dir, candidate);
                    if (File.Exists(full)) return full;
                }
            }
            return null;
        }

        string? FindJetBrains(string folderPrefix, string exeName)
        {
            var jetBrainsRoots = new[]
            {
                Path.Combine(programFiles, "JetBrains"),
                Path.Combine(localAppData, "Programs"),
                Path.Combine(localAppData, "JetBrains", "Toolbox", "apps")
            };
            foreach (var root in jetBrainsRoots)
            {
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (var dir in Directory.EnumerateDirectories(root, folderPrefix + "*"))
                    {
                        var direct = Path.Combine(dir, "bin", exeName);
                        if (File.Exists(direct)) return direct;
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            return null;
        }

        var found = new List<ExternalApp>();
        void TryAdd(string id, string name, bool isTerminal, string? exe)
        {
            if (!string.IsNullOrEmpty(exe)) found.Add(new(id, name, isTerminal, exe));
        }

        // Editors
        TryAdd("vscode", "VS Code", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "Microsoft VS Code", "Code.exe"),
            Path.Combine(programFiles, "Microsoft VS Code", "Code.exe"),
            "Code.exe"));
        TryAdd("vscode-insiders", "VS Code Insiders", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "Microsoft VS Code Insiders", "Code - Insiders.exe"),
            "Code - Insiders.exe"));
        TryAdd("cursor", "Cursor", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "cursor", "Cursor.exe"),
            Path.Combine(localAppData, "Programs", "Cursor", "Cursor.exe"),
            "Cursor.exe"));
        TryAdd("windsurf", "Windsurf", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "Windsurf", "Windsurf.exe"),
            "Windsurf.exe"));
        TryAdd("trae", "Trae", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "Trae", "Trae.exe"),
            "Trae.exe"));
        TryAdd("antigravity", "Antigravity", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "Antigravity", "Antigravity.exe"),
            "Antigravity.exe"));
        TryAdd("vscodium", "VSCodium", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "VSCodium", "VSCodium.exe"),
            Path.Combine(programFiles, "VSCodium", "VSCodium.exe"),
            "VSCodium.exe"));
        TryAdd("zed", "Zed", false, FindExecutable(
            Path.Combine(localAppData, "Programs", "Zed", "Zed.exe"),
            "Zed.exe"));
        TryAdd("sublime", "Sublime Text", false, FindExecutable(
            Path.Combine(programFiles, "Sublime Text", "sublime_text.exe"),
            Path.Combine(programFilesX86, "Sublime Text", "sublime_text.exe"),
            "sublime_text.exe"));
        TryAdd("idea", "IntelliJ IDEA", false, FindJetBrains("IntelliJ IDEA", "idea64.exe"));
        TryAdd("webstorm", "WebStorm", false, FindJetBrains("WebStorm", "webstorm64.exe"));
        TryAdd("pycharm", "PyCharm", false, FindJetBrains("PyCharm", "pycharm64.exe"));
        TryAdd("rider", "Rider", false, FindJetBrains("JetBrains Rider", "rider64.exe"));

        // Terminals
        TryAdd("wt", "Windows Terminal", true, FindExecutable(
            Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe"),
            "wt.exe"));
        TryAdd("pwsh", "PowerShell 7", true, FindExecutable(
            Path.Combine(programFiles, "PowerShell", "7", "pwsh.exe"),
            "pwsh.exe"));
        TryAdd("powershell", "Windows PowerShell", true, FindExecutable(
            Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
            "powershell.exe"));
        TryAdd("git-bash", "Git Bash", true, FindExecutable(
            Path.Combine(programFiles, "Git", "git-bash.exe"),
            Path.Combine(localAppData, "Programs", "Git", "git-bash.exe")));
        TryAdd("cmd", "命令提示符 (CMD)", true, FindExecutable(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            "cmd.exe"));

        return cachedApps = found.ToArray();
    }

    public static ExternalLaunchSpec BuildLaunchSpec(ExternalApp app, string directory)
    {
        var dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!app.IsTerminal)
            return new(app.Executable, [dir], dir);
        return app.Id switch
        {
            "wt" => new(app.Executable, ["-d", dir], dir),
            "git-bash" => new(app.Executable, [$"--cd={dir}"], dir),
            "pwsh" or "powershell" => new(app.Executable, ["-NoExit", "-WorkingDirectory", dir], dir),
            "cmd" => new(app.Executable, ["/K", "cd", "/d", dir], dir),
            _ => new(app.Executable, [], dir)
        };
    }

    public static void Launch(ExternalApp app, string directory)
    {
        var spec = BuildLaunchSpec(app, directory);
        var start = new ProcessStartInfo(spec.Executable)
        {
            WorkingDirectory = spec.WorkingDirectory,
            UseShellExecute = false
        };
        foreach (var arg in spec.Arguments) start.ArgumentList.Add(arg);
        Process.Start(start);
    }
}
