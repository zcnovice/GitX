sealed class FakeReleaseServer(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    public List<(Uri Uri, string? IfNoneMatch)> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var ifNoneMatch = request.Headers.TryGetValues("If-None-Match", out var vals)
            ? string.Join(",", vals)
            : null;
        Requests.Add((request.RequestUri!, ifNoneMatch));
        return Task.FromResult(responder(request));
    }
}
