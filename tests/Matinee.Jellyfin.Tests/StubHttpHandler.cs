using System.Net;
using System.Text;

namespace Matinee.Jellyfin.Tests;

/// <summary>Records every request (with its body read as a string) and replies with queued responses
/// or queued exceptions (connection failures, timeouts). Thread-safe.</summary>
public sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly Lock _gate = new();
    private readonly Queue<(HttpStatusCode Status, string Json, Exception? Error, Task? After)> _responses = new();
    private readonly List<RecordedRequest> _requests = [];

    public IReadOnlyList<RecordedRequest> Requests
    {
        get { lock (_gate) return _requests.ToList(); }
    }

    public StubHttpHandler Enqueue(HttpStatusCode status, string json = "")
    {
        lock (_gate) _responses.Enqueue((status, json, null, null));
        return this;
    }

    public StubHttpHandler EnqueueOk(string json) => Enqueue(HttpStatusCode.OK, json);

    /// <summary>The next request fails with <paramref name="error"/>, once <paramref name="after"/> is done if given.</summary>
    public StubHttpHandler EnqueueException(Exception error, Task? after = null)
    {
        lock (_gate) _responses.Enqueue((default, "", error, after));
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        (HttpStatusCode Status, string Json, Exception? Error, Task? After) next;
        lock (_gate)
        {
            _requests.Add(new RecordedRequest(request, body));
            if (_responses.Count == 0) throw new InvalidOperationException($"No queued response for {request.Method} {request.RequestUri}");
            next = _responses.Dequeue();
        }
        if (next.After is not null) await next.After.WaitAsync(cancellationToken);
        if (next.Error is not null) throw next.Error;
        return new HttpResponseMessage(next.Status) { Content = new StringContent(next.Json, Encoding.UTF8, "application/json") };
    }
}

public sealed record RecordedRequest(HttpRequestMessage Message, string? Body)
{
    public string Path => Message.RequestUri!.AbsolutePath;
    public string Query => Message.RequestUri!.Query;
    public string? Authorization =>
        Message.Headers.TryGetValues("Authorization", out var values) ? string.Join(",", values) : null;
}
