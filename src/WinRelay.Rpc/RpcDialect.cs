namespace WinRelay.Rpc;

/// <summary>
/// Represents the wire protocol dialect used to communicate with a Transmission RPC endpoint.
/// </summary>
public enum RpcDialect
{
    /// <summary>
    /// Automatically detect the dialect from the <c>X-Transmission-Rpc-Version</c> header
    /// returned on the initial HTTP 409 CSRF handshake.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Transmission 4.1.0+ (<c>rpc_version_semver &gt;= 6.0.0</c>) JSON-RPC 2.0 protocol
    /// using <c>snake_case</c> method and parameter names.
    /// </summary>
    JsonRpc2 = 1,

    /// <summary>
    /// Legacy Transmission 3.x / 4.0.x bespoke RPC protocol using <c>kebab-case</c> method
    /// names and mixed <c>camelCase</c> / <c>kebab-case</c> parameters.
    /// </summary>
    Legacy = 2,
}
