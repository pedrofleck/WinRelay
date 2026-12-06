using System.Diagnostics.CodeAnalysis;
using WinRelay.Rpc.Models;

namespace WinRelay.Core.Store;

/// <summary>
/// Synchronized in-memory store of Transmission torrents keyed by stable <c>hash_string</c>,
/// maintaining a secondary <c>id -&gt; hash_string</c> map for <c>recently_active</c> removals
/// and a periodic full-refresh safeguard against delta drift.
/// </summary>
public interface ITorrentStore : IDisposable
{
    /// <summary>Gets a value indicating whether an initial full sync has completed.</summary>
    bool HasCompletedInitialSync { get; }

    /// <summary>Gets the number of torrents currently tracked in the store.</summary>
    int Count { get; }

    /// <summary>Gets the configured interval between periodic full-refresh safeguards.</summary>
    TimeSpan FullRefreshInterval { get; }

    /// <summary>Gets the UTC timestamp of the most recent successful sync, if any.</summary>
    DateTimeOffset? LastSyncUtc { get; }

    /// <summary>Gets the UTC timestamp of the most recent full snapshot sync, if any.</summary>
    DateTimeOffset? LastFullSyncUtc { get; }

    /// <summary>Gets the most recent session configuration metadata fetched on connect, if any.</summary>
    SessionInfo? SessionInfo { get; }

    /// <summary>Gets the most recent session statistics, if any.</summary>
    SessionStats? LatestStats { get; }

    /// <summary>
    /// Raised after a full sync, delta poll, or reset updates the store.
    /// </summary>
    event EventHandler<TorrentStoreChangedEventArgs>? Changed;

    /// <summary>
    /// Returns an immutable point-in-time snapshot of the store.
    /// </summary>
    /// <returns>The current <see cref="TorrentStoreSnapshot"/>.</returns>
    TorrentStoreSnapshot GetSnapshot();

    /// <summary>
    /// Looks up a torrent by its stable SHA-1 <c>hash_string</c> (case-insensitive).
    /// </summary>
    /// <param name="hashString">Stable torrent hash string.</param>
    /// <param name="torrent">The matching torrent summary, if found.</param>
    /// <returns><see langword="true"/> if found; otherwise <see langword="false"/>.</returns>
    bool TryGetByHash(string hashString, [NotNullWhen(true)] out TorrentSummary? torrent);

    /// <summary>
    /// Looks up a torrent's stable <c>hash_string</c> from its transient Transmission integer ID.
    /// </summary>
    /// <param name="torrentId">Transient integer torrent ID.</param>
    /// <param name="hashString">The mapped <c>hash_string</c>, if known.</param>
    /// <returns><see langword="true"/> if the ID is currently mapped; otherwise <see langword="false"/>.</returns>
    bool TryGetHashById(int torrentId, [NotNullWhen(true)] out string? hashString);

    /// <summary>
    /// Performs an initial connection handshake: fetches <c>session_get</c> and a full
    /// <c>torrent_get</c> + <c>session_stats</c> snapshot.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Change summary and resulting snapshot.</returns>
    Task<TorrentStoreChangedEventArgs> ConnectAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls Transmission for updates: performs a full sync if the initial sync has not yet run
    /// or <see cref="FullRefreshInterval"/> has elapsed; otherwise polls <c>recently_active</c> deltas.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Change summary and resulting snapshot.</returns>
    Task<TorrentStoreChangedEventArgs> PollAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Forces an immediate full <c>torrent_get</c> + <c>session_stats</c> snapshot refresh,
    /// resetting the 60-second drift safeguard timer.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Change summary and resulting snapshot.</returns>
    Task<TorrentStoreChangedEventArgs> ForceFullRefreshAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears all tracked torrents, ID mappings, and session state (e.g., on disconnect).
    /// </summary>
    void Reset();
}
