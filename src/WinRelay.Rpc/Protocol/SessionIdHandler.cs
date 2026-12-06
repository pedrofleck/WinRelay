using System.Net;
using System.Net.Http.Headers;

namespace WinRelay.Rpc.Protocol;

/// <summary>
/// <see cref="DelegatingHandler"/> that manages Transmission's CSRF session token
/// (<c>X-Transmission-Session-Id</c>), HTTP Basic authentication, and automatic protocol dialect
/// detection via the <c>X-Transmission-Rpc-Version</c> header returned on HTTP 409 responses.
/// </summary>
public sealed class SessionIdHandler : DelegatingHandler
{
    /// <summary>HTTP header name used by Transmission for CSRF session protection.</summary>
    public const string SessionIdHeaderName = "X-Transmission-Session-Id";

    /// <summary>HTTP header name introduced in Transmission 4.1.0 (<c>rpc_version_semver</c> 6.0.0).</summary>
    public const string RpcVersionHeaderName = "X-Transmission-Rpc-Version";

    private readonly AuthenticationHeaderValue? _authHeader;
    private readonly object _stateLock = new();
    private string? _sessionId;
    private string? _detectedRpcVersionHeader;
    private RpcDialect _detectedDialect;

    /// <summary>
    /// Gets the most recent <c>X-Transmission-Session-Id</c> token received from the daemon.
    /// </summary>
    public string? SessionId
    {
        get
        {
            lock (_stateLock)
            {
                return _sessionId;
            }
        }
    }

    /// <summary>
    /// Gets the raw <c>X-Transmission-Rpc-Version</c> header observed during the 409 handshake, if any.
    /// </summary>
    public string? DetectedRpcVersionHeader
    {
        get
        {
            lock (_stateLock)
            {
                return _detectedRpcVersionHeader;
            }
        }
    }

    /// <summary>
    /// Gets the negotiated RPC dialect (or <see cref="RpcDialect.Auto"/> if no handshake has occurred yet).
    /// </summary>
    public RpcDialect DetectedDialect
    {
        get
        {
            lock (_stateLock)
            {
                return _detectedDialect;
            }
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SessionIdHandler"/> class.
    /// </summary>
    /// <param name="options">Connection options supplying optional Basic Auth credentials and preferred dialect.</param>
    /// <param name="innerHandler">Optional inner HTTP handler (defaults to <see cref="HttpClientHandler"/>).</param>
    public SessionIdHandler(TransmissionRpcOptions options, HttpMessageHandler? innerHandler = null)
        : base(innerHandler ?? new HttpClientHandler())
    {
        ArgumentNullException.ThrowIfNull(options);
        _authHeader = options.CreateBasicAuthHeader();
        _detectedDialect = options.PreferredDialect;
    }

    /// <summary>
    /// Updates the stored session token and detected dialect from a Transmission HTTP 409 response.
    /// </summary>
    /// <param name="response">The HTTP 409 response returned by Transmission.</param>
    /// <returns><see langword="true"/> if a valid session ID header was extracted.</returns>
    internal bool UpdateFromConflictResponse(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(SessionIdHeaderName, out IEnumerable<string>? idValues))
        {
            return false;
        }

        string? newSessionId = idValues.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(newSessionId))
        {
            return false;
        }

        string? rpcVersion = response.Headers.TryGetValues(RpcVersionHeaderName, out IEnumerable<string>? verValues)
            ? verValues.FirstOrDefault()
            : null;

        lock (_stateLock)
        {
            _sessionId = newSessionId;
            _detectedRpcVersionHeader = rpcVersion;
            if (_detectedDialect == RpcDialect.Auto)
            {
                _detectedDialect = RpcNameMapper.DetectDialectFromHeader(rpcVersion);
            }
        }

        return true;
    }

    /// <summary>
    /// Persists the negotiated RPC dialect when determined outside an HTTP 409 response
    /// (for example, when a CSRF-disabled proxy or daemon returns HTTP 200 on the probe).
    /// </summary>
    /// <param name="dialect">Detected RPC dialect.</param>
    /// <param name="rpcVersionHeader">Optional <c>X-Transmission-Rpc-Version</c> header value.</param>
    internal void SetDetectedDialect(RpcDialect dialect, string? rpcVersionHeader = null)
    {
        lock (_stateLock)
        {
            if (rpcVersionHeader is not null)
            {
                _detectedRpcVersionHeader = rpcVersionHeader;
            }

            if (_detectedDialect == RpcDialect.Auto)
            {
                _detectedDialect = dialect;
            }
        }
    }

    /// <inheritdoc />
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        byte[]? cachedBody = request.Content is not null
            ? await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)
            : null;
        MediaTypeHeaderValue? contentType = request.Content?.Headers.ContentType;

        ApplyHeaders(request);

        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.Conflict)
        {
            return response;
        }

        bool updated = UpdateFromConflictResponse(response);
        if (!updated)
        {
            return response;
        }

        // If the caller explicitly asked to inspect the 409 (e.g. initial dialect probe), do not auto-retry.
        if (request.Options.TryGetValue(ProbeOnlyOptionKey, out bool probeOnly) && probeOnly)
        {
            return response;
        }

        response.Dispose();

        using HttpRequestMessage retry = CloneRequest(request, cachedBody, contentType);
        ApplyHeaders(retry);
        return await base.SendAsync(retry, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Request option key used internally when performing an initial dialect-negotiation probe.
    /// </summary>
    internal static readonly HttpRequestOptionsKey<bool> ProbeOnlyOptionKey = new("WinRelay.Rpc.ProbeOnly");

    private void ApplyHeaders(HttpRequestMessage request)
    {
        if (_authHeader is not null && request.Headers.Authorization is null)
        {
            request.Headers.Authorization = _authHeader;
        }

        string? token = SessionId;
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Remove(SessionIdHeaderName);
            request.Headers.Add(SessionIdHeaderName, token);
        }
    }

    private static HttpRequestMessage CloneRequest(
        HttpRequestMessage original,
        byte[]? bodyBytes,
        MediaTypeHeaderValue? contentType)
    {
        HttpRequestMessage clone = new(original.Method, original.RequestUri)
        {
            Version = original.Version,
        };

        foreach (KeyValuePair<string, IEnumerable<string>> header in original.Headers)
        {
            clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        if (bodyBytes is not null)
        {
            ByteArrayContent content = new(bodyBytes);
            if (contentType is not null)
            {
                content.Headers.ContentType = contentType;
            }

            clone.Content = content;
        }

        return clone;
    }
}
