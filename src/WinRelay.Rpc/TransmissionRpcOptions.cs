using System.Net.Http.Headers;
using System.Text;

namespace WinRelay.Rpc;

/// <summary>
/// Connection and protocol options for <see cref="TransmissionRpcClient"/>.
/// WinRelay never connects to BitTorrent peers directly; all requests go exclusively to
/// the Transmission RPC HTTP endpoint configured here.
/// </summary>
public sealed class TransmissionRpcOptions
{
    /// <summary>
    /// Gets or sets the Transmission RPC endpoint URL (default: <c>http://127.0.0.1:9091/transmission/rpc</c>).
    /// </summary>
    public Uri Endpoint { get; set; } = new("http://127.0.0.1:9091/transmission/rpc");

    /// <summary>
    /// Gets or sets the optional HTTP Basic authentication username.
    /// </summary>
    public string? Username { get; set; }

    /// <summary>
    /// Gets or sets the optional HTTP Basic authentication password.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    /// Gets or sets the preferred RPC dialect. Defaults to <see cref="RpcDialect.Auto"/>,
    /// which negotiates JSON-RPC 2.0 (4.1+) vs. Legacy (3.x/4.0.x) from the HTTP 409 response.
    /// </summary>
    public RpcDialect PreferredDialect { get; set; } = RpcDialect.Auto;

    /// <summary>
    /// Gets or sets the HTTP request timeout (default: 15 seconds).
    /// </summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Builds an HTTP Basic <see cref="AuthenticationHeaderValue"/> when credentials are configured.
    /// </summary>
    /// <returns>The Basic auth header, or <see langword="null"/> if neither username nor password is configured.</returns>
    public AuthenticationHeaderValue? CreateBasicAuthHeader()
    {
        if (string.IsNullOrEmpty(Username) && string.IsNullOrEmpty(Password))
        {
            return null;
        }

        string raw = $"{Username ?? string.Empty}:{Password ?? string.Empty}";
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(raw));
        return new AuthenticationHeaderValue("Basic", encoded);
    }
}
