using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace GitX.Client;

public sealed record AIProfile(string Name, string Endpoint, string Model, string ApiKey);

public sealed class Assistant
{
    public const string DefaultPrompt = """
        你是一个专业的 Git 提交信息助手。请根据给定的 git diff 生成一条简洁、规范的 Conventional Commits 提交信息。
        要求：
        1. 第一行格式为 `<type>(<scope>): <简明中文描述>`（如 feat(ui): 优化仓库卡片状态徽标）。
        2. 总长度控制在 60 字以内，不要包含 Markdown 代码块、引号或多余解释。
        3. 如改动涉及多个重要点，可空一行后用 `- ` 列出最多 3 条要点。
        """;

    public string Endpoint { get; set; } = "http://localhost:11434/v1";
    public string Model { get; set; } = "qwen2.5-coder:7b";
    public string ApiKey { get; set; } = "";
    public string Prompt { get; set; } = DefaultPrompt;

    private Uri BuildEndpointUri(string resource)
    {
        var path = Endpoint.Trim().TrimEnd('/');
        if (path.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase))
            path = path[..^"/chat/completions".Length];
        path = path.TrimEnd('/') + resource;
        if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 ||
            uri.Fragment.Length > 0 || !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback))
            throw new InvalidOperationException("仅支持 HTTPS 或本机 HTTP。 / Use HTTPS or loopback HTTP.");
        return uri;
    }

    public Uri Destination() => BuildEndpointUri("/chat/completions");

    public Uri ModelsDestination() => BuildEndpointUri("/models");

    public async Task<string> Generate(HttpClient http, string key, string diff, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(diff) || diff.Length > 12000 || string.IsNullOrWhiteSpace(Model))
            throw new ArgumentException("请检查模型和差异。 / Check the model and diff.");
        return await SendChatRequest(http, key, new
        {
            model = Model, stream = false,
            messages = new[] { new { role = "system", content = Prompt }, new { role = "user", content = diff } }
        }, token).ConfigureAwait(false);
    }

    public async Task<string> TestConnection(HttpClient http, string key, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(Model))
            throw new ArgumentException("请填写模型名称。 / Please enter a model name.");
        return await SendChatRequest(http, key, new
        {
            model = Model, stream = false, max_tokens = 16,
            messages = new[] { new { role = "user", content = "Reply with OK" } }
        }, token).ConfigureAwait(false);
    }

    public async Task<string[]> ListModels(HttpClient http, string key, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ModelsDestination());
        var trimmedKey = key.Trim();
        if (trimmedKey.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmedKey);
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        var rawBody = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw BuildApiError((int)response.StatusCode, rawBody, trimmedKey);
        using var json = JsonDocument.Parse(rawBody);
        var result = UnwrapEnvelope(json.RootElement, trimmedKey);
        if (!result.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("接口未返回有效的模型列表。 / The API did not return a valid model list.");
        var models = new List<string>();
        foreach (var item in data.EnumerateArray())
        {
            if (item.TryGetProperty("id", out var idEl) && idEl.GetString()?.Trim() is { Length: > 0 } id)
                models.Add(id);
        }
        return models.Distinct(StringComparer.Ordinal).OrderBy(m => m, StringComparer.Ordinal).ToArray();
    }

    private async Task<string> SendChatRequest(HttpClient http, string key, object payload, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Destination());
        var trimmedKey = key.Trim();
        if (trimmedKey.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", trimmedKey);
        request.Content = JsonContent.Create(payload);
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        var rawBody = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw BuildApiError((int)response.StatusCode, rawBody, trimmedKey);
        using var json = JsonDocument.Parse(rawBody);
        var result = UnwrapEnvelope(json.RootElement, trimmedKey);
        if (result.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0 &&
            choices[0].GetProperty("message").GetProperty("content").GetString()?.Trim() is { Length: > 0 } value)
            return value.Trim('`').Trim();
        throw new InvalidDataException("未返回提交信息。 / No commit message returned.");
    }

    private static JsonElement UnwrapEnvelope(JsonElement root, string apiKey)
    {
        if (root.TryGetProperty("status_code", out var status) && status.GetInt32() is < 200 or >= 300)
        {
            var details = root.TryGetProperty("body", out var errBody)
                ? (errBody.ValueKind == JsonValueKind.String ? errBody.GetString() ?? "" : errBody.GetRawText())
                : "";
            throw BuildApiError(status.GetInt32(), details, apiKey);
        }
        if (root.TryGetProperty("choices", out _) || root.TryGetProperty("data", out _)) return root;
        if (root.TryGetProperty("body", out var body) && body.ValueKind == JsonValueKind.Object) return body;
        return root;
    }

    public static HttpRequestException BuildApiError(int statusCode, string body, string apiKey)
    {
        var summary = $"接口返回错误 {statusCode} / API error {statusCode}";
        if (string.IsNullOrWhiteSpace(body)) return new HttpRequestException(summary);
        var redacted = string.IsNullOrWhiteSpace(apiKey) ? body : body.Replace(apiKey, "[REDACTED]", StringComparison.Ordinal);
        return new HttpRequestException($"{summary}\n{redacted.Trim()}");
    }
}

public sealed partial class Repository
{
    public async Task<string> AssistantDiff(Project project, string? list, CancellationToken token)
    {
        var current = await Status(token);
        var files = current.Changes.Where(c => !c.Conflict && !project.IsProtected(c)
            && (list == null ? c.Staged : project.GroupOf(c) == list)).ToArray();
        if (files.Length == 0) throw new InvalidOperationException("没有可发送的更改。 / No eligible changes.");
        var patch = await Patch(files, list == null, binary: false);
        if (patch.Length == 0) throw new InvalidOperationException("没有差异。 / No diff.");
        return patch[..Math.Min(12000, patch.Length)];
    }
}
