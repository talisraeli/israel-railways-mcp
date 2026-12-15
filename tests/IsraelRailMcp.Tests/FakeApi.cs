using System.Net;
using System.Text;

namespace IsraelRailMcp.Tests;

/// <summary>Answers HTTP calls from a function, and records what was asked.</summary>
internal sealed class FakeApi(Func<HttpRequestMessage, string?, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
{
    public List<(string Method, string PathAndQuery, string? Body)> Calls { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Calls.Add((request.Method.Method, request.RequestUri!.PathAndQuery, body));
        (HttpStatusCode status, string text) = answer(request, body);
        string contentType = text.TrimStart().StartsWith('<') ? "text/html" : "application/json";
        return new HttpResponseMessage(status) { Content = new StringContent(text, Encoding.UTF8, contentType) };
    }
}