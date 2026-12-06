using System.Diagnostics.CodeAnalysis;
using WinRelay.Rpc;
using WinRelay.Rpc.Models;

namespace WinRelay.Core.Store;

/// <summary>
/// Thread-safe in-memory store synchronizing Transmission torrents by stable <c>hash_string</c>,
/// using a secondary <c>id -&gt; hash_string</c> map for <c>recently_active</c> removals and a
/// periodic full-refresh safeguard against delta drift.
/// </summary>
public sealed class TorrentStore : ITorrentStore
{
    private readonly ITransmissionRpcClient _rpcClient;
    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, TorrentSummary> _torrentsByHash = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _hashById = new();
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly object _stateLock = new();

    private SessionInfo? _sessionInfo;
    private SessionStats? _latestStats;
    private bool _hasCompletedInitialSync;
    private DateTimeOffset? _lastSyncUtc;
    private DateTimeOffset? _lastFullSyncUtc;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="TorrentStore"/> class.
    /// </summary>
    /// <param name="rpcClient">Transmission RPC client used to fetch session and torrent updates.</param>
    /// <param name="options">Optional store configuration (defaults to a 60-second full-refresh interval).</param>
    /// <param name="timeProvider">Optional time provider for deterministic testing.</param>
    public TorrentStore(
        ITransmissionRpcClient rpcClient,
        TorrentStoreOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(rpcClient);

        TimeSpan refreshInterval = options?.FullRefreshInterval ?? TorrentStoreOptions.DefaultFullRefreshInterval;
        if (refreshInterval <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "FullRefreshInterval must be greater than zero.");
        }

        _rpcClient = rpcClient;
        FullRefreshInterval = refreshInterval;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public TimeSpan FullRefreshInterval { get; }

    /// <inheritdoc />
    public bool HasCompletedInitialSync
    {
        get
        {
            lock (_stateLock)
            {
                return _hasCompletedInitialSync;
            }
        }
    }

    /// <inheritdoc />
    public int Count
    {
        get
        {
            lock (_stateLock)
            {
                return _torrentsByHash.Count;
            }
        }
    }

    /// <inheritdoc />
    public DateTimeOffset? LastSyncUtc
    {
        get
        {
            lock (_stateLock)
            {
                return _lastSyncUtc;
            }
        }
    }

    /// <inheritdoc />
    public DateTimeOffset? LastFullSyncUtc
    {
        get
        {
            lock (_stateLock)
            {
                return _lastFullSyncUtc;
            }
        }
    }

    /// <inheritdoc />
    public SessionInfo? SessionInfo
    {
        get
        {
            lock (_stateLock)
            {
                return _sessionInfo;
            }
        }
    }

    /// <inheritdoc />
    public SessionStats? LatestStats
    {
        get
        {
            lock (_stateLock)
            {
                return _latestStats;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<TorrentStoreChangedEventArgs>? Changed;

    /// <inheritdoc />
    public TorrentStoreSnapshot GetSnapshot()
    {
        lock (_stateLock)
        {
            return BuildSnapshotLocked();
        }
    }

    /// <inheritdoc />
    public bool TryGetByHash(string hashString, [NotNullWhen(true)] out TorrentSummary? torrent)
    {
        if (string.IsNullOrWhiteSpace(hashString))
        {
            torrent = null;
            return false;
        }

        lock (_stateLock)
        {
            return _torrentsByHash.TryGetValue(hashString, out torrent);
        }
    }

    /// <inheritdoc />
    public bool TryGetHashById(int torrentId, [NotNullWhen(true)] out string? hashString)
    {
        lock (_stateLock)
        {
            return _hashById.TryGetValue(torrentId, out hashString);
        }
    }

    /// <inheritdoc />
    public async Task<TorrentStoreChangedEventArgs> ConnectAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        TorrentStoreChangedEventArgs args;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            SessionInfo session = await _rpcClient.GetSessionAsync(cancellationToken).ConfigureAwait(false);
            TorrentBatchPollResult batch = await _rpcClient.PollSummaryAndStatsAsync(TorrentIds.All, cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = _timeProvider.GetUtcNow();

            lock (_stateLock)
            {
                args = ApplyFullSyncLocked(batch, session, now);
            }
        }
        finally
        {
            _syncLock.Release();
        }

        Changed?.Invoke(this, args);
        return args;
    }

    /// <inheritdoc />
    public Task<TorrentStoreChangedEventArgs> PollAsync(CancellationToken cancellationToken = default) =>
        PollInternalAsync(forceFull: false, cancellationToken);

    /// <inheritdoc />
    public Task<TorrentStoreChangedEventArgs> ForceFullRefreshAsync(CancellationToken cancellationToken = default) =>
        PollInternalAsync(forceFull: true, cancellationToken);

    /// <inheritdoc />
    public void Reset()
    {
        TorrentStoreChangedEventArgs args;
        lock (_stateLock)
        {
            List<string> removed = [.. _torrentsByHash.Keys];
            _torrentsByHash.Clear();
            _hashById.Clear();
            _sessionInfo = null;
            _latestStats = null;
            _hasCompletedInitialSync = false;
            _lastSyncUtc = null;
            _lastFullSyncUtc = null;

            args = new TorrentStoreChangedEventArgs(
                TorrentSyncKind.Reset,
                BuildSnapshotLocked(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                removed);
        }

        Changed?.Invoke(this, args);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _syncLock.Dispose();
    }

    private async Task<TorrentStoreChangedEventArgs> PollInternalAsync(
        bool forceFull,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        TorrentStoreChangedEventArgs args;
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            bool runFullSync;
            lock (_stateLock)
            {
                runFullSync = forceFull ||
                    !_hasCompletedInitialSync ||
                    _lastFullSyncUtc is null ||
                    (_timeProvider.GetUtcNow() - _lastFullSyncUtc.Value) >= FullRefreshInterval;
            }

            TorrentIds targetIds = runFullSync ? TorrentIds.All : TorrentIds.RecentlyActive;
            TorrentBatchPollResult batch = await _rpcClient.PollSummaryAndStatsAsync(targetIds, cancellationToken).ConfigureAwait(false);
            DateTimeOffset now = _timeProvider.GetUtcNow();

            lock (_stateLock)
            {
                args = runFullSync
                    ? ApplyFullSyncLocked(batch, sessionInfo: null, now)
                    : ApplyDeltaSyncLocked(batch, now);
            }
        }
        finally
        {
            _syncLock.Release();
        }

        Changed?.Invoke(this, args);
        return args;
    }

    private TorrentStoreChangedEventArgs ApplyFullSyncLocked(
        TorrentBatchPollResult batch,
        SessionInfo? sessionInfo,
        DateTimeOffset now)
    {
        Dictionary<string, TorrentSummary> nextByHash = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<int, string> nextHashById = new();

        foreach (TorrentSummary summary in batch.Torrents.Torrents)
        {
            if (string.IsNullOrWhiteSpace(summary.HashString))
            {
                continue;
            }

            nextByHash[summary.HashString] = summary;
            nextHashById[summary.Id] = summary.HashString;
        }

        List<string> added = [];
        List<string> updated = [];
        List<string> removed = [];

        foreach (KeyValuePair<string, TorrentSummary> kv in nextByHash)
        {
            if (!_torrentsByHash.TryGetValue(kv.Key, out TorrentSummary? previous))
            {
                added.Add(kv.Key);
            }
            else if (!AreSummariesEqual(previous, kv.Value))
            {
                updated.Add(kv.Key);
            }
        }

        foreach (string existingHash in _torrentsByHash.Keys)
        {
            if (!nextByHash.ContainsKey(existingHash))
            {
                removed.Add(existingHash);
            }
        }

        _torrentsByHash.Clear();
        foreach (KeyValuePair<string, TorrentSummary> kv in nextByHash)
        {
            _torrentsByHash[kv.Key] = kv.Value;
        }

        _hashById.Clear();
        foreach (KeyValuePair<int, string> kv in nextHashById)
        {
            _hashById[kv.Key] = kv.Value;
        }

        if (sessionInfo is not null)
        {
            _sessionInfo = sessionInfo;
        }

        _latestStats = batch.Stats;
        _hasCompletedInitialSync = true;
        _lastSyncUtc = now;
        _lastFullSyncUtc = now;

        return new TorrentStoreChangedEventArgs(
            TorrentSyncKind.Full,
            BuildSnapshotLocked(),
            added,
            updated,
            removed);
    }

    private TorrentStoreChangedEventArgs ApplyDeltaSyncLocked(
        TorrentBatchPollResult batch,
        DateTimeOffset now)
    {
        List<string> added = [];
        List<string> updated = [];
        List<string> removed = [];

        foreach (TorrentSummary summary in batch.Torrents.Torrents)
        {
            if (string.IsNullOrWhiteSpace(summary.HashString))
            {
                continue;
            }

            if (_torrentsByHash.TryGetValue(summary.HashString, out TorrentSummary? existing))
            {
                if (existing.Id != summary.Id &&
                    _hashById.TryGetValue(existing.Id, out string? mappedHash) &&
                    StringComparer.OrdinalIgnoreCase.Equals(mappedHash, summary.HashString))
                {
                    _hashById.Remove(existing.Id);
                }

                _torrentsByHash[summary.HashString] = summary;
                _hashById[summary.Id] = summary.HashString;

                if (!AreSummariesEqual(existing, summary))
                {
                    updated.Add(summary.HashString);
                }
            }
            else
            {
                _torrentsByHash[summary.HashString] = summary;
                _hashById[summary.Id] = summary.HashString;
                added.Add(summary.HashString);
            }
        }

        foreach (int removedId in batch.Torrents.RemovedIds)
        {
            if (_hashById.TryGetValue(removedId, out string? removedHash))
            {
                _hashById.Remove(removedId);

                if (_torrentsByHash.TryGetValue(removedHash, out TorrentSummary? current) &&
                    current.Id == removedId)
                {
                    _torrentsByHash.Remove(removedHash);
                    removed.Add(removedHash);
                }
            }
        }

        _latestStats = batch.Stats;
        _lastSyncUtc = now;

        return new TorrentStoreChangedEventArgs(
            TorrentSyncKind.Delta,
            BuildSnapshotLocked(),
            added,
            updated,
            removed);
    }

    private TorrentStoreSnapshot BuildSnapshotLocked() =>
        new(
            Torrents: _torrentsByHash.Values.ToArray(),
            Stats: _latestStats,
            SessionInfo: _sessionInfo,
            LastSyncUtc: _lastSyncUtc,
            LastFullSyncUtc: _lastFullSyncUtc,
            HasCompletedInitialSync: _hasCompletedInitialSync);

    private static bool AreSummariesEqual(TorrentSummary a, TorrentSummary b) =>
        a.Id == b.Id &&
        StringComparer.OrdinalIgnoreCase.Equals(a.HashString, b.HashString) &&
        string.Equals(a.Name, b.Name, StringComparison.Ordinal) &&
        a.Status == b.Status &&
        a.PercentDone.Equals(b.PercentDone) &&
        a.MetadataPercentComplete.Equals(b.MetadataPercentComplete) &&
        a.RateDownload == b.RateDownload &&
        a.RateUpload == b.RateUpload &&
        a.Eta == b.Eta &&
        a.Error == b.Error &&
        string.Equals(a.ErrorString, b.ErrorString, StringComparison.Ordinal) &&
        a.TotalSize == b.TotalSize &&
        a.UploadRatio.Equals(b.UploadRatio) &&
        a.QueuePosition == b.QueuePosition &&
        a.AddedDate == b.AddedDate &&
        string.Equals(a.DownloadDir, b.DownloadDir, StringComparison.Ordinal) &&
        a.Labels.SequenceEqual(b.Labels, StringComparer.Ordinal);
}
