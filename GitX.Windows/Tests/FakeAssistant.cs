sealed class FakeAssistant : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath;
        if (path == "/v1/models")
        {
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status_code":200,"body":{"data":[{"id":"gpt-4o-mini"},{"id":"deepseek-chat"},{"id":"gpt-4o-mini"}]}}""")
            });
        }
        if (path == "/v1/chat/completions")
        {
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status_code":200,"body":{"choices":[{"message":{"content":"feat: example"}}]}}""")
            });
        }
        throw new Exception("Wrong endpoint: " + path);
    }
}
