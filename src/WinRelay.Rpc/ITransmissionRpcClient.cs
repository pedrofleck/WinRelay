using System.Text.Json.Nodes;
using WinRelay.Rpc.Models;

namespace WinRelay.Rpc;

/// <summary>
/// High-level asynchronous client for the Transmission HTTP RPC protocol.
/// Supports Transmission 4.1+ JSON-RPC 2.0 (<c>snake_case</c>) and legacy 3.x / 4.0.x servers.
/// </summary>
public interface ITransmissionRpcClient : IDisposable
{
    /// <summary>
    /// Gets the currently negotiated RPC dialect.
    /// </summary>
    RpcDialect ActiveDialect { get; }

    /// <summary>
    /// Fetches core session settings and Transmission version metadata (<c>session_get</c>).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The current <see cref="SessionInfo"/>.</returns>
    Task<SessionInfo> GetSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates one or more mutable session settings (<c>session_set</c>).
    /// Keys must be supplied in canonical Transmission 4.1+ <c>snake_case</c>; they are
    /// translated automatically for legacy servers.
    /// </summary>
    /// <param name="canonicalSettings">Dictionary of canonical <c>snake_case</c> session keys and JSON values.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SetSessionAsync(IReadOnlyDictionary<string, JsonNode?> canonicalSettings, CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves global transfer speeds and session statistics (<c>session_stats</c>).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The current <see cref="SessionStats"/>.</returns>
    Task<SessionStats> GetSessionStatsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Requests a clean shutdown of the Transmission daemon (<c>session_close</c>).
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task CloseSessionAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Retrieves torrent summaries (<c>torrent_get</c>) using <c>format: "table"</c> by default.
    /// </summary>
    /// <param name="ids">Target torrents (<see cref="TorrentIds.All"/>, <see cref="TorrentIds.RecentlyActive"/>, or specific IDs/hashes).</param>
    /// <param name="canonicalFields">Optional canonical <c>snake_case</c> fields (defaults to <see cref="TorrentFieldSets.Summary"/>).</param>
    /// <param name="useTableFormat">Whether to request columnar <c>format: "table"</c> (default: <see langword="true"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The parsed <see cref="TorrentGetResult"/>.</returns>
    Task<TorrentGetResult> GetTorrentsAsync(
        TorrentIds? ids = null,
        IReadOnlyList<string>? canonicalFields = null,
        bool useTableFormat = true,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls both <c>torrent_get</c> and <c>session_stats</c> in a single JSON-RPC 2.0 HTTP batch
    /// on 4.1+ servers, or as two standard requests on legacy 3.x / 4.0.x servers.
    /// </summary>
    /// <param name="ids">Target torrents for <c>torrent_get</c>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Combined torrent summaries and session statistics.</returns>
    Task<TorrentBatchPollResult> PollSummaryAndStatsAsync(
        TorrentIds? ids = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds a torrent via magnet URI, URL, or Base64 <c>.torrent</c> metainfo (<c>torrent_add</c>).
    /// </summary>
    /// <param name="request">Torrent add parameters.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Metadata for the newly added or duplicate torrent.</returns>
    Task<TorrentAddResult> AddTorrentAsync(TorrentAddRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Mutates one or more properties on the targeted torrents (<c>torrent_set</c>).
    /// </summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="canonicalProperties">Dictionary of canonical <c>snake_case</c> properties.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SetTorrentAsync(
        TorrentIds ids,
        IReadOnlyDictionary<string, JsonNode?> canonicalProperties,
        CancellationToken cancellationToken = default);

    /// <summary>Starts the targeted torrents (<c>torrent_start</c>).</summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task StartTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default);

    /// <summary>Starts the targeted torrents immediately, bypassing queue limits (<c>torrent_start_now</c>).</summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task StartTorrentsNowAsync(TorrentIds ids, CancellationToken cancellationToken = default);

    /// <summary>Stops/pauses the targeted torrents (<c>torrent_stop</c>).</summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task StopTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default);

    /// <summary>Triggers local data verification for the targeted torrents (<c>torrent_verify</c>).</summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task VerifyTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default);

    /// <summary>Forces an immediate tracker re-announce for the targeted torrents (<c>torrent_reannounce</c>).</summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task ReannounceTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default);

    /// <summary>Removes the targeted torrents from Transmission (<c>torrent_remove</c>).</summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="deleteLocalData">If <see langword="true"/>, Transmission deletes downloaded files on disk.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task RemoveTorrentsAsync(TorrentIds ids, bool deleteLocalData = false, CancellationToken cancellationToken = default);

    /// <summary>Moves or re-points the targeted torrents to a new directory (<c>torrent_set_location</c>).</summary>
    /// <param name="ids">Target torrents.</param>
    /// <param name="location">New directory path.</param>
    /// <param name="move">If <see langword="true"/>, move existing data; otherwise search the new location.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SetTorrentLocationAsync(TorrentIds ids, string location, bool move = true, CancellationToken cancellationToken = default);

    /// <summary>Renames a file or folder within a single torrent (<c>torrent_rename_path</c>).</summary>
    /// <param name="singleTorrent">Target containing exactly one torrent ID or hash.</param>
    /// <param name="path">Existing relative path inside the torrent.</param>
    /// <param name="newName">New file or folder name.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The confirmed <see cref="TorrentRenameResult"/>.</returns>
    Task<TorrentRenameResult> RenameTorrentPathAsync(
        TorrentIds singleTorrent,
        string path,
        string newName,
        CancellationToken cancellationToken = default);

    /// <summary>Queries available disk space on the Transmission host (<c>free_space</c>).</summary>
    /// <param name="path">Directory path on the Transmission host.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Disk space availability report.</returns>
    Task<FreeSpaceResult> GetFreeSpaceAsync(string path, CancellationToken cancellationToken = default);

    /// <summary>Tests whether Transmission's incoming peer port is reachable (<c>port_test</c>).</summary>
    /// <param name="ipProtocol">Optional <c>"ipv4"</c> or <c>"ipv6"</c> (Transmission 4.1+).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Port reachability result.</returns>
    Task<PortTestResult> TestPortAsync(string? ipProtocol = null, CancellationToken cancellationToken = default);
}
