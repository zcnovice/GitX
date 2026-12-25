using System.Diagnostics;
using System.Text;

namespace GitX.Client;

internal static class Commands
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false);
    private static string? cachedGit;

    public static string FindGit()
    {
        if (cachedGit != null && File.Exists(cachedGit)) return cachedGit;
        string name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        var directories = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified).ToList();
        if (OperatingSystem.IsWindows())
        {
            directories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git", "cmd"));
            directories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "cmd"));
        }
        return cachedGit = directories.Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("请先安装 Git for Windows。 / Install Git for Windows first.");
    }

    public static async Task<string> Run(string executable, string directory, IEnumerable<string> args,
        CancellationToken token, string? input = null, bool allowDifference = false, int limit = 8_000_000)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Utf8, StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_EDITOR"] = "true";
        using var process = Process.Start(start) ?? throw new IOException(executable);
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        using var registration = token.Register(Stop);
        async Task<string> Read(StreamReader stream, int max)
        {
            var text = new StringBuilder();
            var buffer = new char[8192];
            int n;
            while ((n = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                if (text.Length + n > max)
                {
                    Stop();
                    throw new InvalidDataException("输出过大，已停止加载。 / Output exceeds the preview limit.");
                }
                text.Append(buffer, 0, n);
            }
            return text.ToString();
        }
        var output = Read(process.StandardOutput, limit);
        var error = Read(process.StandardError, 256_000);
        try
        {
            using (var writer = process.StandardInput)
                if (input != null) await writer.WriteAsync(input.AsMemory(), token).ConfigureAwait(false);
            await Task.WhenAll(output, error, process.WaitForExitAsync(token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0 && !(allowDifference && process.ExitCode == 1))
                throw new IOException(string.IsNullOrWhiteSpace(error.Result)
                    ? $"{Path.GetFileName(executable)} ({process.ExitCode})" : error.Result.Trim());
            return output.Result;
        }
        catch
        {
            Stop();
            token.ThrowIfCancellationRequested();
            throw;
        }
    }

    public static async Task<(byte[] Data, bool Truncated)> RunBytes(string executable, string directory,
        IEnumerable<string> args, CancellationToken token, int maxBytes = 0)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = directory,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardErrorEncoding = Utf8
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_EDITOR"] = "true";
        using var process = Process.Start(start) ?? throw new IOException(executable);
        process.StandardInput.Close();
        void Stop()
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
        using var registration = token.Register(Stop);
        var error = Task.Run(async () =>
        {
            var text = new StringBuilder();
            var buf = new char[4096];
            int n;
            while ((n = await process.StandardError.ReadAsync(buf, token).ConfigureAwait(false)) > 0 && text.Length < 256_000)
                text.Append(buf, 0, Math.Min(n, 256_000 - text.Length));
            return text.ToString();
        }, token);
        using var memory = new MemoryStream();
        bool truncated = false;
        try
        {
            var stream = process.StandardOutput.BaseStream;
            var buffer = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                if (maxBytes > 0 && memory.Length + read > maxBytes)
                {
                    int take = (int)(maxBytes - memory.Length);
                    if (take > 0) memory.Write(buffer, 0, take);
                    truncated = true;
                    Stop();
                    break;
                }
                memory.Write(buffer, 0, read);
            }
            if (truncated)
            {
                try { await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false); }
                catch (InvalidOperationException) { }
                try { await error.ConfigureAwait(false); }
                catch (Exception ex) when (ex is IOException or OperationCanceledException) { }
                token.ThrowIfCancellationRequested();
                return (memory.ToArray(), true);
            }
            await Task.WhenAll(error, process.WaitForExitAsync(token)).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new IOException(string.IsNullOrWhiteSpace(error.Result)
                    ? $"{Path.GetFileName(executable)} ({process.ExitCode})" : error.Result.Trim());
            return (memory.ToArray(), false);
        }
        catch
        {
            Stop();
            token.ThrowIfCancellationRequested();
            throw;
        }
    }
}
