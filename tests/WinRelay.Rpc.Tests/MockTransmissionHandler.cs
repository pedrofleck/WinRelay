using System.Net;
using System.Text;
using WinRelay.Rpc.Protocol;

namespace WinRelay.Rpc.Tests;

internal sealed class MockTransmissionHandler : HttpMessageHandler
{
    private readonly string? _rpcVersionHeader;
    private readonly Func<string, HttpRequestMessage, HttpResponseMessage> _responder;
    private readonly Func<HttpRequestMessage, HttpResponseMessage?>? _preAuthFilter;

    public string ExpectedSessionId { get; set; }
    public List<string> ReceivedBodies { get; } = [];
    public List<HttpRequestMessage> ReceivedRequests { get; } = [];
    public int ConflictCount { get; private set; }

    public MockTransmissionHandler(
        string expectedSessionId,
        string? rpcVersionHeader,
        Func<string, HttpRequestMessage, HttpResponseMessage> responder,
        Func<HttpRequestMessage, HttpResponseMessage?>? preAuthFilter = null)
    {
        ExpectedSessionId = expectedSessionId;
        _rpcVersionHeader = rpcVersionHeader;
        _responder = responder;
        _preAuthFilter = preAuthFilter;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        string body = request.Content is not null
            ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
            : string.Empty;

        ReceivedRequests.Add(request);
        ReceivedBodies.Add(body);

        if (_preAuthFilter is not null)
        {
            HttpResponseMessage? preResponse = _preAuthFilter(request);
            if (preResponse is not null)
            {
                return preResponse;
            }
        }

        string? providedId = request.Headers.TryGetValues(SessionIdHandler.SessionIdHeaderName, out IEnumerable<string>? values)
            ? values.FirstOrDefault()
            : null;

        if (!string.Equals(providedId, ExpectedSessionId, StringComparison.Ordinal))
        {
            ConflictCount++;
            HttpResponseMessage conflict = new(HttpStatusCode.Conflict);
            conflict.Headers.Add(SessionIdHandler.SessionIdHeaderName, ExpectedSessionId);
            if (!string.IsNullOrEmpty(_rpcVersionHeader))
            {
                conflict.Headers.Add(SessionIdHandler.RpcVersionHeaderName, _rpcVersionHeader);
            }

            return conflict;
        }

        return _responder(body, request);
    }

    public static HttpResponseMessage JsonOk(string json) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
}
