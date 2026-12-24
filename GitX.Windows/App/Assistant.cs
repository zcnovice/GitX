using GitX.Client;
using Microsoft.UI.Xaml.Controls;

namespace GitX.Desktop;

public sealed partial class MainWindow
{
    private static readonly HttpClient AssistantHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(40), MaxResponseContentBufferSize = 1024 * 1024 };

    private async Task GenerateMessage()
    {
        string[] endpoints = ["http://localhost:11434/v1", "https://api.openai.com/v1", "https://api.deepseek.com/v1", ""];
        string[] models = ["qwen2.5-coder:7b", "gpt-4o-mini", "deepseek-chat", ""];
        var saved = State.Assistant;
        int index = Array.IndexOf(endpoints, saved.Endpoint);
        var provider = Choices(T("服务", "Provider"), ["Ollama", "OpenAI", "DeepSeek", T("自定义", "Custom")], index < 0 ? 3 : index);
        var endpoint = new TextBox { Header = "URL", Text = saved.Endpoint };
        var model = new TextBox { Header = T("模型", "Model"), Text = saved.Model };
        var key = new PasswordBox { Header = T("API 密钥（可在设置中保存）", "API key (saved in Settings)"), Password = saved.ApiKey };
        var prompt = new TextBox { Header = T("提示词", "Prompt"), Text = saved.Prompt, AcceptsReturn = true, TextWrapping = Microsoft.UI.Xaml.TextWrapping.Wrap };
        static string HostOf(string url) =>
            Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) ? uri.Host : url.Trim();
        var currentHost = HostOf(saved.Endpoint);
        provider.SelectionChanged += (_, _) =>
        {
            if (provider.SelectedIndex < 0) return;
            endpoint.Text = endpoints[provider.SelectedIndex];
            model.Text = models[provider.SelectedIndex];
        };
        endpoint.TextChanged += (_, _) =>
        {
            var nextHost = HostOf(endpoint.Text);
            if (!string.Equals(currentHost, nextHost, StringComparison.OrdinalIgnoreCase))
            {
                key.Password = "";
                currentHost = nextHost;
            }
        };
        string[] lists = ["", .. ActiveProject.Lists];
        var scope = Choices(T("范围", "Scope"), [T("仅已暂存", "Staged only"), .. lists.Select(ListName)]);
        if (!await Ask(T("生成提交说明", "Generate commit message"), Form(scope, provider, endpoint, model, key, prompt),
            T("预览发送内容", "Review request"))) return;
        var settings = new Assistant { Endpoint = endpoint.Text.Trim(), Model = model.Text.Trim(), ApiKey = key.Password, Prompt = prompt.Text };
        var destination = settings.Destination();
        var list = scope.SelectedIndex == 0 ? null : lists[scope.SelectedIndex - 1];
        var diff = await repo!.AssistantDiff(ActiveProject, list, lifetime.Token);
        var previewText = Note(diff);
        if (!await Ask(T("确认发送以下内容？", "Send this content?"),
            Form(Note(destination.AbsoluteUri + "\n" + settings.Model), Note(settings.Prompt),
                Note(T("最多 12,000 字符。请检查敏感信息。", "Up to 12,000 characters. Check for sensitive data.")), previewText),
            T("发送", "Send"))) return;
        State.Assistant = settings;
        Save();
        var generated = await settings.Generate(AssistantHttp, key.Password, diff, lifetime.Token);
        if (!await Ask(T("使用以下提交说明？", "Use this message?"), Note(generated))) return;
        if (list == null) Message.Text = generated;
        else
        {
            ActiveProject.Drafts[list] = generated;
            Notice.Text = T("已保存分组草稿：", "List draft saved: ") + ListName(list);
            Save();
        }
    }
}
