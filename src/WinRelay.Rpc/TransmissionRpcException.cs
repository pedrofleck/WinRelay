using System.Net;

namespace WinRelay.Rpc;

/// <summary>
/// Exception thrown when a Transmission RPC request fails at the HTTP or protocol level.
/// </summary>
public sealed class TransmissionRpcException : Exception
{
    /// <summary>
    /// Gets the JSON-RPC 2.0 numeric error code, if returned by Transmission.
    /// </summary>
    public int? ErrorCode { get; }

    /// <summary>
    /// Gets the optional detailed <c>error_string</c> returned inside JSON-RPC 2.0 <c>error.data</c>.
    /// </summary>
    public string? ErrorString { get; }

    /// <summary>
    /// Gets the HTTP status code associated with the failure, if applicable.
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// Gets the RPC dialect that was active when the error occurred.
    /// </summary>
    public RpcDialect Dialect { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="TransmissionRpcException"/> class.
    /// </summary>
    /// <param name="message">Human-readable error summary.</param>
    /// <param name="dialect">Active RPC dialect.</param>
    /// <param name="errorCode">Optional JSON-RPC error code.</param>
    /// <param name="errorString">Optional detailed Transmission error string.</param>
    /// <param name="statusCode">Optional HTTP status code.</param>
    /// <param name="innerException">Optional inner exception.</param>
    public TransmissionRpcException(
        string message,
        RpcDialect dialect = RpcDialect.Auto,
        int? errorCode = null,
        string? errorString = null,
        HttpStatusCode? statusCode = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Dialect = dialect;
        ErrorCode = errorCode;
        ErrorString = errorString;
        StatusCode = statusCode;
    }
}
