using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace GitX.Client;

public enum PublisherTrust { Verified, UnsignedBuild }

public enum ReleaseCheckStatus { UpToDate, Available, NoWindowsAsset }

public sealed record ReleaseCheckResult(ReleaseCheckStatus Status, Version? LatestVersion, Release? Release);

public sealed class ReleaseCheckCache
{
    private readonly object gate = new();
    private readonly Dictionary<string, (string ETag, string Json)> entries = new(StringComparer.Ordinal);

    public bool TryGet(string key, out string etag, out string json)
    {
        lock (gate)
        {
            if (entries.TryGetValue(key, out var entry))
            {
                etag = entry.ETag;
                json = entry.Json;
                return true;
            }
        }
        etag = "";
        json = "";
        return false;
    }

    public void Set(string key, string? etag, string json)
    {
        lock (gate)
        {
            if (!string.IsNullOrWhiteSpace(etag)) entries[key] = (etag, json);
            else entries.Remove(key);
        }
    }

    public void Clear()
    {
        lock (gate) entries.Clear();
    }
}

public sealed record Release(Version Version, string Notes, Uri Download, long Size, string Digest)
{
    public const string RepositoryUrl = "https://github.com/zcnovice/GitX";
    public const string LatestManifestUrl = RepositoryUrl + "/releases/latest/download/latest.json";
    public const string LatestApiUrl = "https://api.github.com/repos/zcnovice/GitX/releases/latest";
    public const string LatestRedirectUrl = RepositoryUrl + "/releases/latest";
    private const long MaxSize = 1024L * 1024 * 1024;
    private static readonly ReleaseCheckCache DefaultCache = new();

    public static void ClearCache() => DefaultCache.Clear();

    public static Version? ParseVersionFromRedirectUri(Uri? uri)
    {
        if (uri == null) return null;
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 1; i < segments.Length - 1; i++)
        {
            if (!string.Equals(segments[i - 1], "releases", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(segments[i], "tag", StringComparison.OrdinalIgnoreCase))
                continue;
            var tag = Uri.UnescapeDataString(segments[i + 1]).Trim();
            if (!tag.StartsWith('v') || !Version.TryParse(tag[1..], out var version)
                || version.Build < 0 || version.Revision >= 0 || tag != "v" + version)
                return null;
            return version;
        }
        return null;
    }

    public static string? FormatRateLimitReset(HttpResponseMessage response, DateTimeOffset? now = null)
    {
        if (!response.Headers.TryGetValues("X-RateLimit-Reset", out var values)) return null;
        var raw = values.FirstOrDefault()?.Trim();
        if (!long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix) || unix <= 0)
            return null;
        var resetLocal = DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime();
        var nowLocal = (now ?? DateTimeOffset.Now).ToLocalTime();
        var format = resetLocal.Date == nowLocal.Date ? "HH:mm" : "yyyy-MM-dd HH:mm";
        return resetLocal.ToString(format, CultureInfo.InvariantCulture);
    }

    private static bool IsRateLimited(HttpResponseMessage response) =>
        response.StatusCode == HttpStatusCode.TooManyRequests
        || (response.StatusCode == HttpStatusCode.Forbidden
            && response.Headers.TryGetValues("X-RateLimit-Remaining", out var rem)
            && rem.Contains("0"));

    private static string? ReadETag(HttpResponseMessage response)
    {
        if (response.Headers.ETag != null) return response.Headers.ETag.ToString();
        if (response.Headers.TryGetValues("ETag", out var values)) return values.FirstOrDefault();
        return null;
    }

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

    public static Task<ReleaseCheckResult> CheckLatest(HttpClient http, Version installed, CancellationToken token) =>
        CheckLatest(http, installed, token, DefaultCache);

    public static async Task<ReleaseCheckResult> CheckLatest(
        HttpClient http,
        Version installed,
        CancellationToken token,
        ReleaseCheckCache? cache)
    {
        var userAgent = "GitX-Windows/" + installed;

        // 1. Primary: static latest.json release asset (bypasses api.github.com IP rate limits)
        try
        {
            using var manifestRequest = new HttpRequestMessage(HttpMethod.Get, LatestManifestUrl);
            manifestRequest.Headers.UserAgent.ParseAdd(userAgent);
            manifestRequest.Headers.Accept.ParseAdd("application/json");
            string cachedManifestETag = "", cachedManifestJson = "";
            var hasManifestCache = cache != null && cache.TryGet("manifest", out cachedManifestETag, out cachedManifestJson);
            if (hasManifestCache)
                manifestRequest.Headers.TryAddWithoutValidation("If-None-Match", cachedManifestETag);

            using var manifestResponse = await http.SendAsync(manifestRequest, token).ConfigureAwait(false);
            if (manifestResponse.StatusCode == HttpStatusCode.NotModified && hasManifestCache)
                return ParseCheck(cachedManifestJson, installed);
            if (manifestResponse.IsSuccessStatusCode)
            {
                var manifestJson = await manifestResponse.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                var result = ParseCheck(manifestJson, installed);
                cache?.Set("manifest", ReadETag(manifestResponse), manifestJson);
                return result;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidDataException or InvalidOperationException or TaskCanceledException)
        {
            // Fall through to GitHub REST API for older releases without latest.json or transient manifest failures.
        }

        // 2. Fallback: GitHub REST API (with ETag cache and rate-limit fallback)
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestApiUrl);
        request.Headers.UserAgent.ParseAdd(userAgent);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        string apiETag = "", apiCachedJson = "";
        var hasApiCache = cache != null && cache.TryGet("api", out apiETag, out apiCachedJson);
        if (hasApiCache)
            request.Headers.TryAddWithoutValidation("If-None-Match", apiETag);

        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotModified && hasApiCache)
            return ParseCheck(apiCachedJson, installed);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new IOException("暂未找到已发布的正式版本。 / No published release found.");
        if (IsRateLimited(response))
        {
            var resetText = FormatRateLimitReset(response);
            var detectedVersion = await ProbeLatestVersionViaRedirect(http, userAgent, token).ConfigureAwait(false);
            if (detectedVersion != null)
            {
                if (detectedVersion <= installed)
                    return new(ReleaseCheckStatus.UpToDate, detectedVersion, null);
                if (resetText != null)
                    throw new IOException(
                        $"发现新版本 v{detectedVersion}，但 GitHub API 请求频率已达上限（预计 {resetText} 恢复），请稍后重试或直接打开发布页下载。 / Found v{detectedVersion}, but GitHub API rate limit reached (resets around {resetText}).");
                throw new IOException(
                    $"发现新版本 v{detectedVersion}，但 GitHub API 请求频率已达上限，请稍后重试或直接打开发布页下载。 / Found v{detectedVersion}, but GitHub API rate limit reached.");
            }
            if (resetText != null)
                throw new IOException(
                    $"GitHub API 请求频率已达上限（预计 {resetText} 恢复），请稍后重试或直接打开发布页下载。 / GitHub API rate limit reached (resets around {resetText}).");
            throw new IOException("GitHub API 请求频率已达上限，请稍后重试或直接打开发布页下载。 / GitHub API rate limit reached.");
        }
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}", null, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        var apiResult = ParseCheck(json, installed);
        cache?.Set("api", ReadETag(response), json);
        return apiResult;
    }

    private static async Task<Version?> ProbeLatestVersionViaRedirect(HttpClient http, string userAgent, CancellationToken token)
    {
        try
        {
            using var headRequest = new HttpRequestMessage(HttpMethod.Head, LatestRedirectUrl);
            headRequest.Headers.UserAgent.ParseAdd(userAgent);
            using var headResponse = await http.SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            var redirectUri = headResponse.Headers.Location is { } location
                ? (location.IsAbsoluteUri ? location : new Uri(new Uri(LatestRedirectUrl), location))
                : headResponse.RequestMessage?.RequestUri;
            return ParseVersionFromRedirectUri(redirectUri);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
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
