using WinRelay.Rpc.Models;

namespace WinRelay.Core.Store;

/// <summary>
/// Indicates the synchronization mode that produced a <see cref="TorrentStoreChangedEventArgs"/> update.
/// </summary>
public enum TorrentSyncKind
{
    /// <summary>Full <c>torrent_get</c> snapshot (initial sync, 60 s drift safeguard, or forced refresh).</summary>
    Full = 0,

    /// <summary>Incremental <c>recently_active</c> / <c>recently-active</c> delta sync.</summary>
    Delta = 1,

    /// <summary>Store state was cleared (for example, on disconnect or profile switch).</summary>
    Reset = 2,
}

/// <summary>
/// Configuration options for <see cref="TorrentStore"/>.
/// </summary>
public sealed class TorrentStoreOptions
{
    /// <summary>
    /// Default interval between periodic full-refresh safeguards against delta drift (60 seconds).
    /// </summary>
    public static readonly TimeSpan DefaultFullRefreshInterval = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Gets or sets the interval after which <see cref="ITorrentStore.PollAsync"/> performs a
    /// full <c>torrent_get</c> refresh instead of a <c>recently_active</c> delta.
    /// </summary>
    public TimeSpan FullRefreshInterval { get; set; } = DefaultFullRefreshInterval;
}

/// <summary>
/// Immutable point-in-time snapshot of the torrents and session metadata held by <see cref="ITorrentStore"/>.
/// </summary>
/// <param name="Torrents">Current torrent summaries in the store.</param>
/// <param name="Stats">Most recent session statistics, if available.</param>
/// <param name="SessionInfo">Most recent session configuration metadata, if available.</param>
/// <param name="LastSyncUtc">UTC timestamp of the most recent successful sync (full or delta).</param>
/// <param name="LastFullSyncUtc">UTC timestamp of the most recent full snapshot sync.</param>
/// <param name="HasCompletedInitialSync">Whether at least one full sync has completed since creation or reset.</param>
public sealed record TorrentStoreSnapshot(
    IReadOnlyList<TorrentSummary> Torrents,
    SessionStats? Stats,
    SessionInfo? SessionInfo,
    DateTimeOffset? LastSyncUtc,
    DateTimeOffset? LastFullSyncUtc,
    bool HasCompletedInitialSync)
{
    /// <summary>
    /// Gets a value indicating whether any torrent or session counter reports active transfer or verification work.
    /// Useful for power-aware polling schedulers to throttle when idle.
    /// </summary>
    public bool HasActiveTransfers
    {
        get
        {
            if (Stats is { DownloadSpeed: > 0 } or { UploadSpeed: > 0 } or { ActiveTorrentCount: > 0 })
            {
                return true;
            }

            foreach (TorrentSummary torrent in Torrents)
            {
                if (torrent.RateDownload > 0 ||
                    torrent.RateUpload > 0 ||
                    torrent.Status is TorrentStatus.Download or TorrentStatus.Check or TorrentStatus.CheckWait)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

/// <summary>
/// Event arguments raised whenever <see cref="ITorrentStore"/> completes a sync or reset.
/// </summary>
public sealed class TorrentStoreChangedEventArgs : EventArgs
{
    /// <summary>
    /// Initializes a new instance of the <see cref="TorrentStoreChangedEventArgs"/> class.
    /// </summary>
    /// <param name="syncKind">The synchronization kind that produced this update.</param>
    /// <param name="snapshot">Immutable snapshot of the store after applying the update.</param>
    /// <param name="addedHashes">Stable <c>hash_string</c> keys of newly added torrents.</param>
    /// <param name="updatedHashes">Stable <c>hash_string</c> keys of torrents whose summary changed.</param>
    /// <param name="removedHashes">Stable <c>hash_string</c> keys of removed torrents.</param>
    public TorrentStoreChangedEventArgs(
        TorrentSyncKind syncKind,
        TorrentStoreSnapshot snapshot,
        IReadOnlyList<string> addedHashes,
        IReadOnlyList<string> updatedHashes,
        IReadOnlyList<string> removedHashes)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(addedHashes);
        ArgumentNullException.ThrowIfNull(updatedHashes);
        ArgumentNullException.ThrowIfNull(removedHashes);

        SyncKind = syncKind;
        Snapshot = snapshot;
        AddedHashes = addedHashes;
        UpdatedHashes = updatedHashes;
        RemovedHashes = removedHashes;
    }

    /// <summary>Gets the synchronization kind that produced this update.</summary>
    public TorrentSyncKind SyncKind { get; }

    /// <summary>Gets the immutable store snapshot after the update.</summary>
    public TorrentStoreSnapshot Snapshot { get; }

    /// <summary>Gets the stable <c>hash_string</c> keys of newly added torrents.</summary>
    public IReadOnlyList<string> AddedHashes { get; }

    /// <summary>Gets the stable <c>hash_string</c> keys of updated torrents.</summary>
    public IReadOnlyList<string> UpdatedHashes { get; }

    /// <summary>Gets the stable <c>hash_string</c> keys of removed torrents.</summary>
    public IReadOnlyList<string> RemovedHashes { get; }

    /// <summary>Gets a value indicating whether any torrents were added, updated, or removed.</summary>
    public bool HasTorrentChanges =>
        AddedHashes.Count > 0 || UpdatedHashes.Count > 0 || RemovedHashes.Count > 0;
}
