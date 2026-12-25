using System.Security.Cryptography;
using System.Text.Json;

namespace GitX.Client;

public enum PublisherTrust { Verified, UnsignedBuild }

public enum ReleaseCheckStatus { UpToDate, Available, NoWindowsAsset }

public sealed record ReleaseCheckResult(ReleaseCheckStatus Status, Version? LatestVersion, Release? Release);

public sealed record Release(Version Version, string Notes, Uri Download, long Size, string Digest)
{
    public const string RepositoryUrl = "https://github.com/zcnovice/GitX";
    private const long MaxSize = 1024L * 1024 * 1024;

    public static ReleaseCheckResult ParseCheck(string json, Version installed)
    {
        using var data = JsonDocument.Parse(json);
        var root = data.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            return new(ReleaseCheckStatus.UpToDate, null, null);
        string? tag = root.GetProperty("tag_name").GetString();
        if (tag == null || !tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version)
            || version.Build < 0 || version.Revision >= 0 || tag != "v" + version)
            return new(ReleaseCheckStatus.UpToDate, null, null);
        if (version <= installed)
            return new(ReleaseCheckStatus.UpToDate, version, null);
        string name = $"GitX-{tag}-Windows-x64.exe";
        string url = $"{RepositoryUrl}/releases/download/{tag}/{name}";
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name || asset.GetProperty("browser_download_url").GetString() != url) continue;
            long size = asset.GetProperty("size").GetInt64();
            if (size is <= 0 or > MaxSize || !asset.TryGetProperty("digest", out var d) ||
                d.GetString() is not string digest || !digest.StartsWith("sha256:") || digest.Length != 71 ||
                !digest[7..].All(Uri.IsHexDigit)) throw new InvalidDataException("安装包校验信息无效。 / Invalid installer metadata.");
            var release = new Release(version, root.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "", new Uri(url), size, digest[7..]);
            return new(ReleaseCheckStatus.Available, version, release);
        }
        return new(ReleaseCheckStatus.NoWindowsAsset, version, null);
    }

    public static Release? Parse(string json, Version installed) => ParseCheck(json, installed).Release;

    public static async Task<ReleaseCheckResult> CheckLatest(HttpClient http, Version installed, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/zcnovice/GitX/releases/latest");
        request.Headers.UserAgent.ParseAdd("GitX-Windows/" + installed);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new IOException("暂未找到已发布的正式版本。 / No published release found.");
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
            || (response.StatusCode == System.Net.HttpStatusCode.Forbidden
                && response.Headers.TryGetValues("X-RateLimit-Remaining", out var rem)
                && rem.Contains("0")))
            throw new IOException("GitHub API 请求频率已达上限，请稍后重试或直接打开发布页下载。 / GitHub API rate limit reached.");
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        return ParseCheck(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false), installed);
    }

    public static async Task<Release?> Latest(HttpClient http, Version installed, CancellationToken token) =>
        (await CheckLatest(http, installed, token).ConfigureAwait(false)).Release;

    public async Task<string> DownloadVerified(HttpClient http, IProgress<int>? progress, CancellationToken token,
        IProgress<(long Downloaded, long Total)>? byteProgress = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        token = timeout.Token;
        using var response = await http.GetAsync(Download, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var directory = Directory.CreateTempSubdirectory("GitX-update-");
        string path = Path.Combine(directory.FullName, "GitX-Setup.exe");
        try
        {
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            int n, reported = -1;
            long total = 0;
            while ((n = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                total += n;
                if (total > Size)
                    throw new InvalidDataException($"安装包大小超出预期（预期 {Size} 字节），远程安装包可能已更新，请重新检查更新后重试。 / Installer size exceeded expected metadata ({Size} bytes).");
                hash.AppendData(buffer, 0, n);
                await file.WriteAsync(buffer.AsMemory(0, n), token).ConfigureAwait(false);
                int percent = (int)(total * 100 / Size);
                if (percent != reported)
                {
                    reported = percent;
                    progress?.Report(percent);
                    byteProgress?.Report((total, Size));
                }
            }
            if (total != Size)
                throw new InvalidDataException($"安装包下载不完整（已接收 {total} / {Size} 字节），可能是网络中断或远程安装包已更新，请重新检查更新后重试。 / Incomplete installer download ({total}/{Size} bytes).");
            if (!string.Equals(Convert.ToHexString(hash.GetHashAndReset()), Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 校验失败，远程安装包可能已更新或文件受损，请重新检查更新后重试。 / SHA-256 mismatch. Please recheck for updates and retry.");
            return path;
        }
        catch { File.Delete(path); directory.Delete(); throw; }
    }

    public static PublisherTrust ClassifySignatureStatus(string statusOutput) => statusOutput.Trim() switch
    {
        "verified" => PublisherTrust.Verified,
        "unsigned" => PublisherTrust.UnsignedBuild,
        _ => throw new InvalidDataException(
            "发布者数字签名校验未通过，为确保安全已取消安装。请从 GitHub Releases 手动下载。 / Publisher signature verification failed. Please update manually from Releases.")
    };

    public static async Task<PublisherTrust> VerifyPublisher(string installer, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        // Both paths come from the process, never the release description. Read via stdin as Base64 UTF-8.
        var paths = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(Environment.ProcessPath + "\n" + installer));
        const string script = """
            $ErrorActionPreference = 'Stop'
            $files = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([Console]::ReadLine())).Split([char]10)
            $app = Get-AuthenticodeSignature -LiteralPath $files[0]
            $setup = Get-AuthenticodeSignature -LiteralPath $files[1]
            if ($app.Status -eq 'Valid' -and $setup.Status -eq 'Valid' -and
                $app.SignerCertificate.Thumbprint -eq $setup.SignerCertificate.Thumbprint) { 'verified' }
            elseif ($app.Status -eq 'NotSigned' -and $setup.Status -eq 'NotSigned') { 'unsigned' }
            else { 'mismatch' }
            """;
        var result = await Commands.Run(powershell, Environment.SystemDirectory,
            ["-NoProfile", "-NonInteractive", "-Command", script], token, paths + "\n");
        return ClassifySignatureStatus(result);
    }
}
