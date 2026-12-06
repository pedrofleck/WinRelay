namespace WinRelay.Core;

/// <summary>
/// Marker type for the <c>WinRelay.Core</c> library.
/// Steps 1–5 will add <c>TorrentStore</c>, Bencode parsing, profile management, and <c>DaemonHostService</c> here.
/// </summary>
public static class CoreLibraryInfo
{
    /// <summary>
    /// Gets the default loopback RPC endpoint used for a locally managed <c>transmission-daemon</c>.
    /// </summary>
    public const string DefaultLoopbackHost = "127.0.0.1";
}
