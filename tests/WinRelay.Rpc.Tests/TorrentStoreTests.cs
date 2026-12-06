using System.Text.Json.Nodes;
using WinRelay.Core.Store;
using WinRelay.Rpc;
using WinRelay.Rpc.Models;
using Xunit;

namespace WinRelay.Rpc.Tests;

public sealed class TorrentStoreTests
{
    [Fact]
    public async Task ConnectAsync_PerformsInitialFullSync_AndRaisesChangedEvent()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll(
            [CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Download, rateDownload: 1024)],
            CreateStats(activeCount: 1, downloadSpeed: 1024));

        using TorrentStore store = new(rpc, timeProvider: clock);
        TorrentStoreChangedEventArgs? eventArgs = null;
        store.Changed += (_, e) => eventArgs = e;

        TorrentStoreChangedEventArgs result = await store.ConnectAsync();

        Assert.Equal(1, rpc.GetSessionCallCount);
        Assert.Single(rpc.PollRequests);
        Assert.True(rpc.PollRequests[0].IsAll);
        Assert.True(store.HasCompletedInitialSync);
        Assert.Equal(1, store.Count);
        Assert.Equal("4.1.0", store.SessionInfo?.Version);
        Assert.Equal(1024, store.LatestStats?.DownloadSpeed);
        Assert.Equal(clock.GetUtcNow(), store.LastSyncUtc);
        Assert.Equal(clock.GetUtcNow(), store.LastFullSyncUtc);

        Assert.Same(result, eventArgs);
        Assert.Equal(TorrentSyncKind.Full, result.SyncKind);
        Assert.Equal(["hash01"], result.AddedHashes);
        Assert.Empty(result.UpdatedHashes);
        Assert.Empty(result.RemovedHashes);
        Assert.True(result.Snapshot.HasActiveTransfers);
    }

    [Fact]
    public async Task PollAsync_WithoutConnect_RunsFullFirst_ThenRecentlyActiveDelta()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Download)], CreateStats(activeCount: 1));
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed)], CreateStats(activeCount: 0));

        using TorrentStore store = new(rpc, timeProvider: clock);

        TorrentStoreChangedEventArgs first = await store.PollAsync();
        Assert.Equal(TorrentSyncKind.Full, first.SyncKind);
        Assert.True(rpc.PollRequests[0].IsAll);

        clock.Advance(TimeSpan.FromSeconds(2));
        TorrentStoreChangedEventArgs second = await store.PollAsync();
        Assert.Equal(TorrentSyncKind.Delta, second.SyncKind);
        Assert.True(rpc.PollRequests[1].IsRecentlyActive);
        Assert.Equal(["hash01"], second.UpdatedHashes);
        Assert.Equal(TorrentStatus.Seed, second.Snapshot.Torrents[0].Status);
    }

    [Fact]
    public async Task Store_KeysByHashStringCaseInsensitively()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll([CreateTorrent(1, "aabbcc", "debian.iso", TorrentStatus.Download)], CreateStats(activeCount: 1));
        rpc.EnqueuePoll([CreateTorrent(1, "AABBCC", "debian.iso", TorrentStatus.Seed)], CreateStats(activeCount: 0));

        using TorrentStore store = new(rpc, timeProvider: clock);
        await store.ConnectAsync();

        clock.Advance(TimeSpan.FromSeconds(5));
        TorrentStoreChangedEventArgs delta = await store.PollAsync();

        Assert.Equal(1, store.Count);
        Assert.Empty(delta.AddedHashes);
        Assert.Equal(["AABBCC"], delta.UpdatedHashes);
        Assert.True(store.TryGetByHash("aabbcc", out TorrentSummary? lower));
        Assert.True(store.TryGetByHash("AABBCC", out TorrentSummary? upper));
        Assert.Equal(TorrentStatus.Seed, lower.Status);
        Assert.Equal(TorrentStatus.Seed, upper.Status);
    }

    [Fact]
    public async Task DeltaRemovedIds_ResolvesViaSecondaryIdMap_AndIgnoresUnknownIds()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll(
            [
                CreateTorrent(42, "hash42", "fedora.iso", TorrentStatus.Seed),
                CreateTorrent(7, "hash07", "arch.iso", TorrentStatus.Seed),
            ],
            CreateStats());
        rpc.EnqueuePoll([], CreateStats(), removedIds: [42, 999]);

        using TorrentStore store = new(rpc, timeProvider: clock);
        await store.ConnectAsync();

        Assert.True(store.TryGetHashById(42, out string? mapped42));
        Assert.Equal("hash42", mapped42);

        clock.Advance(TimeSpan.FromSeconds(3));
        TorrentStoreChangedEventArgs delta = await store.PollAsync();

        Assert.Equal(TorrentSyncKind.Delta, delta.SyncKind);
        Assert.Equal(["hash42"], delta.RemovedHashes);
        Assert.Equal(1, store.Count);
        Assert.False(store.TryGetByHash("hash42", out _));
        Assert.False(store.TryGetHashById(42, out _));
        Assert.True(store.TryGetByHash("hash07", out _));
    }

    [Fact]
    public async Task TransientIdReassignment_And_DaemonRestartFullSync_KeepIdMapConsistent()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Download)], CreateStats());
        // Delta reassigns hash01 from id 1 -> id 10, and reports removed id 1 (stale)
        rpc.EnqueuePoll([CreateTorrent(10, "hash01", "ubuntu.iso", TorrentStatus.Download)], CreateStats(), removedIds: [1]);
        // Full sync after daemon restart shifts IDs (10 -> 100)
        rpc.EnqueuePoll([CreateTorrent(100, "hash01", "ubuntu.iso", TorrentStatus.Seed)], CreateStats());

        using TorrentStore store = new(rpc, timeProvider: clock);
        await store.ConnectAsync();

        clock.Advance(TimeSpan.FromSeconds(5));
        TorrentStoreChangedEventArgs delta = await store.PollAsync();
        Assert.Equal(1, store.Count);
        Assert.Empty(delta.RemovedHashes);
        Assert.False(store.TryGetHashById(1, out _));
        Assert.True(store.TryGetHashById(10, out string? mapped10));
        Assert.Equal("hash01", mapped10);

        clock.Advance(TimeSpan.FromSeconds(60));
        TorrentStoreChangedEventArgs full = await store.PollAsync();
        Assert.Equal(TorrentSyncKind.Full, full.SyncKind);
        Assert.False(store.TryGetHashById(10, out _));
        Assert.True(store.TryGetHashById(100, out string? mapped100));
        Assert.Equal("hash01", mapped100);
    }

    [Fact]
    public async Task PollAsync_TriggersFullRefreshSafeguardAfter60Seconds_AndReconcilesDrift()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll(
            [
                CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed),
                CreateTorrent(2, "hash02", "drifted.iso", TorrentStatus.Seed),
            ],
            CreateStats());
        rpc.EnqueuePoll([], CreateStats()); // At +59s -> Delta
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed)], CreateStats()); // At +60s -> Full
        rpc.EnqueuePoll([], CreateStats()); // At +70s -> Delta again

        using TorrentStore store = new(rpc, timeProvider: clock);
        await store.ConnectAsync();
        DateTimeOffset initialFull = store.LastFullSyncUtc!.Value;

        clock.Advance(TimeSpan.FromSeconds(59));
        TorrentStoreChangedEventArgs at59 = await store.PollAsync();
        Assert.Equal(TorrentSyncKind.Delta, at59.SyncKind);
        Assert.True(rpc.PollRequests[1].IsRecentlyActive);
        Assert.Equal(initialFull, store.LastFullSyncUtc);

        clock.Advance(TimeSpan.FromSeconds(1));
        TorrentStoreChangedEventArgs at60 = await store.PollAsync();
        Assert.Equal(TorrentSyncKind.Full, at60.SyncKind);
        Assert.True(rpc.PollRequests[2].IsAll);
        Assert.Equal(["hash02"], at60.RemovedHashes);
        Assert.Equal(1, store.Count);
        Assert.Equal(clock.GetUtcNow(), store.LastFullSyncUtc);

        clock.Advance(TimeSpan.FromSeconds(10));
        TorrentStoreChangedEventArgs at70 = await store.PollAsync();
        Assert.Equal(TorrentSyncKind.Delta, at70.SyncKind);
        Assert.True(rpc.PollRequests[3].IsRecentlyActive);
    }

    [Fact]
    public async Task FullRefreshWithUnchangedSummaries_ReportsNoTorrentChanges()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll(
            [CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed, labels: ["linux", "iso"])],
            CreateStats());
        rpc.EnqueuePoll(
            [CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed, labels: ["linux", "iso"])],
            CreateStats());

        using TorrentStore store = new(rpc, timeProvider: clock);
        await store.ConnectAsync();

        clock.Advance(TimeSpan.FromSeconds(60));
        TorrentStoreChangedEventArgs refresh = await store.PollAsync();

        Assert.Equal(TorrentSyncKind.Full, refresh.SyncKind);
        Assert.False(refresh.HasTorrentChanges);
        Assert.Empty(refresh.AddedHashes);
        Assert.Empty(refresh.UpdatedHashes);
        Assert.Empty(refresh.RemovedHashes);
    }

    [Fact]
    public async Task ForceFullRefreshAsync_And_Reset_WorkAsExpected()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new();
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed)], CreateStats());
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed)], CreateStats());
        rpc.EnqueuePoll([CreateTorrent(2, "hash02", "mint.iso", TorrentStatus.Download)], CreateStats());

        using TorrentStore store = new(rpc, timeProvider: clock);
        await store.ConnectAsync();

        clock.Advance(TimeSpan.FromSeconds(5));
        TorrentStoreChangedEventArgs forced = await store.ForceFullRefreshAsync();
        Assert.Equal(TorrentSyncKind.Full, forced.SyncKind);
        Assert.True(rpc.PollRequests[1].IsAll);

        TorrentStoreChangedEventArgs? resetEvent = null;
        store.Changed += (_, e) => resetEvent = e;
        store.Reset();

        Assert.NotNull(resetEvent);
        Assert.Equal(TorrentSyncKind.Reset, resetEvent.SyncKind);
        Assert.Equal(["hash01"], resetEvent.RemovedHashes);
        Assert.Equal(0, store.Count);
        Assert.False(store.HasCompletedInitialSync);
        Assert.Null(store.SessionInfo);
        Assert.Null(store.LatestStats);
        Assert.Null(store.LastSyncUtc);
        Assert.Null(store.LastFullSyncUtc);
        Assert.False(store.TryGetHashById(1, out _));

        TorrentStoreChangedEventArgs afterReset = await store.PollAsync();
        Assert.Equal(TorrentSyncKind.Full, afterReset.SyncKind);
        Assert.True(rpc.PollRequests[2].IsAll);
        Assert.Equal(["hash02"], afterReset.AddedHashes);
    }

    [Fact]
    public async Task ConcurrentPolls_AreSerializedWithoutOverlappingRpcCalls()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeRpcClient rpc = new() { PollDelay = TimeSpan.FromMilliseconds(35) };
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Download)], CreateStats(activeCount: 1));
        rpc.EnqueuePoll([CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Seed)], CreateStats(activeCount: 0));

        using TorrentStore store = new(rpc, timeProvider: clock);
        Task<TorrentStoreChangedEventArgs> first = store.PollAsync();
        Task<TorrentStoreChangedEventArgs> second = store.PollAsync();

        await Task.WhenAll(first, second);

        Assert.Equal(1, rpc.MaxConcurrentPolls);
        Assert.Equal(2, rpc.PollRequests.Count);
        Assert.True(rpc.PollRequests[0].IsAll);
        Assert.True(rpc.PollRequests[1].IsRecentlyActive);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void OptionsValidation_And_HasActiveTransfers_BehaveCorrectly()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new TorrentStore(new FakeRpcClient(), new TorrentStoreOptions { FullRefreshInterval = TimeSpan.Zero }));

        TorrentStoreSnapshot idleSnapshot = new(
            [CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Stopped)],
            CreateStats(activeCount: 0, downloadSpeed: 0, uploadSpeed: 0),
            null,
            null,
            null,
            true);
        Assert.False(idleSnapshot.HasActiveTransfers);

        TorrentStoreSnapshot checkingSnapshot = new(
            [CreateTorrent(1, "hash01", "ubuntu.iso", TorrentStatus.Check)],
            CreateStats(activeCount: 0, downloadSpeed: 0, uploadSpeed: 0),
            null,
            null,
            null,
            true);
        Assert.True(checkingSnapshot.HasActiveTransfers);
    }

    private static TorrentSummary CreateTorrent(
        int id,
        string hash,
        string name,
        TorrentStatus status,
        long rateDownload = 0,
        IReadOnlyList<string>? labels = null) =>
        new(
            Id: id,
            HashString: hash,
            Name: name,
            Status: status,
            PercentDone: status == TorrentStatus.Seed ? 1.0 : 0.5,
            MetadataPercentComplete: 1.0,
            RateDownload: rateDownload,
            RateUpload: 0,
            Eta: 0,
            Error: 0,
            ErrorString: string.Empty,
            Labels: labels ?? Array.Empty<string>(),
            TotalSize: 1024 * 1024,
            UploadRatio: 0.0,
            QueuePosition: 0,
            AddedDate: 1764000000,
            DownloadDir: "C:\\Downloads");

    private static SessionStats CreateStats(int activeCount = 0, long downloadSpeed = 0, long uploadSpeed = 0) =>
        new(
            ActiveTorrentCount: activeCount,
            PausedTorrentCount: 0,
            TorrentCount: activeCount,
            DownloadSpeed: downloadSpeed,
            UploadSpeed: uploadSpeed,
            CurrentStats: new SessionMetrics(0, 0, 0, 0, 1),
            CumulativeStats: new SessionMetrics(0, 0, 0, 0, 1));

    private sealed class ManualTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = startUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;
    }

    private sealed class FakeRpcClient : ITransmissionRpcClient
    {
        private readonly Queue<(TorrentGetResult Torrents, SessionStats Stats)> _polls = new();
        private int _inFlightPolls;

        public RpcDialect ActiveDialect => RpcDialect.JsonRpc2;
        public int GetSessionCallCount { get; private set; }
        public List<TorrentIds> PollRequests { get; } = [];
        public TimeSpan PollDelay { get; set; }
        public int MaxConcurrentPolls { get; private set; }

        public void EnqueuePoll(IReadOnlyList<TorrentSummary> torrents, SessionStats stats, IReadOnlyList<int>? removedIds = null) =>
            _polls.Enqueue((new TorrentGetResult(torrents, removedIds ?? Array.Empty<int>()), stats));

        public Task<SessionInfo> GetSessionAsync(CancellationToken cancellationToken = default)
        {
            GetSessionCallCount++;
            return Task.FromResult(new SessionInfo(
                Version: "4.1.0",
                RpcVersion: 18,
                RpcVersionMinimum: 14,
                RpcVersionSemver: "6.0.0",
                DownloadDir: "C:\\Downloads",
                AltSpeedEnabled: false,
                AltSpeedDown: 50,
                AltSpeedUp: 50,
                SpeedLimitDownEnabled: false,
                SpeedLimitDown: 0,
                SpeedLimitUpEnabled: false,
                SpeedLimitUp: 0,
                PeerPort: 51413));
        }

        public async Task<TorrentBatchPollResult> PollSummaryAndStatsAsync(
            TorrentIds? ids = null,
            CancellationToken cancellationToken = default)
        {
            int concurrent = Interlocked.Increment(ref _inFlightPolls);
            if (concurrent > MaxConcurrentPolls)
            {
                MaxConcurrentPolls = concurrent;
            }

            try
            {
                if (PollDelay > TimeSpan.Zero)
                {
                    await Task.Delay(PollDelay, cancellationToken).ConfigureAwait(false);
                }

                PollRequests.Add(ids ?? TorrentIds.All);
                (TorrentGetResult torrents, SessionStats stats) = _polls.Dequeue();
                return new TorrentBatchPollResult(torrents, stats);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlightPolls);
            }
        }

        public Task SetSessionAsync(IReadOnlyDictionary<string, JsonNode?> canonicalSettings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SessionStats> GetSessionStatsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CloseSessionAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TorrentGetResult> GetTorrentsAsync(TorrentIds? ids = null, IReadOnlyList<string>? canonicalFields = null, bool useTableFormat = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TorrentAddResult> AddTorrentAsync(TorrentAddRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetTorrentAsync(TorrentIds ids, IReadOnlyDictionary<string, JsonNode?> canonicalProperties, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task StartTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task StartTorrentsNowAsync(TorrentIds ids, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task StopTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task VerifyTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReannounceTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RemoveTorrentsAsync(TorrentIds ids, bool deleteLocalData = false, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SetTorrentLocationAsync(TorrentIds ids, string location, bool move = true, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TorrentRenameResult> RenameTorrentPathAsync(TorrentIds singleTorrent, string path, string newName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<FreeSpaceResult> GetFreeSpaceAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PortTestResult> TestPortAsync(string? ipProtocol = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
