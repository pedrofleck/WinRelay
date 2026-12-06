using System.Diagnostics.CodeAnalysis;
using WinRelay.Core.Polling;
using WinRelay.Core.Store;
using WinRelay.Rpc.Models;
using Xunit;

namespace WinRelay.Rpc.Tests;

public sealed class PollingSchedulerTests
{
    [Fact]
    public async Task Start_ForegroundActive_PollsImmediatelyAndAtActiveInterval()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeTorrentStore store = new(hasActiveTransfers: true);

        await using PollingScheduler scheduler = new(store, timeProvider: clock);
        scheduler.Start(pollImmediately: true);

        Assert.True(scheduler.IsRunning);
        Assert.Equal(PollingMode.Active, scheduler.CurrentMode);
        Assert.Equal(PollingOptions.DefaultActiveInterval, scheduler.CurrentInterval);

        await store.WaitForPollCountAsync(1);
        await clock.WaitForTimerAsync();

        // 1.9 s -> no second poll yet
        clock.Advance(TimeSpan.FromMilliseconds(1900));
        await Task.Yield();
        Assert.Equal(1, store.PollCount);

        // +100 ms (total 2.0 s) -> second poll fires
        clock.Advance(TimeSpan.FromMilliseconds(100));
        await store.WaitForPollCountAsync(2);
    }

    [Fact]
    public async Task IdleTransfers_TransitionsToIdleMode_AndResumesActiveWhenTransfersResume()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeTorrentStore store = new(hasActiveTransfers: true);

        await using PollingScheduler scheduler = new(store, timeProvider: clock);
        List<PollingMode> modes = [];
        scheduler.ModeChanged += (_, e) => modes.Add(e.CurrentMode);

        scheduler.Start(pollImmediately: true);
        await store.WaitForPollCountAsync(1);

        // Next poll returns idle
        store.HasActiveTransfers = false;
        await clock.WaitForTimerAsync();
        clock.Advance(PollingOptions.DefaultActiveInterval);
        await store.WaitForPollCountAsync(2);

        Assert.Equal(PollingMode.Idle, scheduler.CurrentMode);
        Assert.Equal(PollingOptions.DefaultIdleInterval, scheduler.CurrentInterval);

        // 9 s is not enough in Idle mode (10 s)
        await clock.WaitForTimerAsync();
        clock.Advance(TimeSpan.FromSeconds(9));
        await Task.Yield();
        Assert.Equal(2, store.PollCount);

        // +1 s -> third poll fires; transfers resume
        store.HasActiveTransfers = true;
        clock.Advance(TimeSpan.FromSeconds(1));
        await store.WaitForPollCountAsync(3);

        Assert.Equal(PollingMode.Active, scheduler.CurrentMode);
        Assert.Contains(PollingMode.Idle, modes);
        Assert.Equal(PollingMode.Active, modes[^1]);
    }

    [Fact]
    public async Task BackgroundVisibility_ThrottlesToBackgroundInterval()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeTorrentStore store = new(hasActiveTransfers: true);

        await using PollingScheduler scheduler = new(store, timeProvider: clock);
        scheduler.Start(pollImmediately: false);
        await clock.WaitForTimerAsync();

        scheduler.SetVisibility(PollingVisibility.Background);

        Assert.Equal(PollingMode.Throttled, scheduler.CurrentMode);
        Assert.Equal(PollingOptions.DefaultBackgroundInterval, scheduler.CurrentInterval);

        await clock.WaitForTimerAsync();
        clock.Advance(TimeSpan.FromSeconds(2));
        await Task.Yield();
        Assert.Equal(0, store.PollCount);

        clock.Advance(TimeSpan.FromSeconds(3));
        await store.WaitForPollCountAsync(1);
    }

    [Fact]
    public async Task MinimizedToTray_PausesPolling_AndRestoreTriggersImmediatePoll()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeTorrentStore store = new(hasActiveTransfers: true);

        await using PollingScheduler scheduler = new(store, timeProvider: clock);
        scheduler.Start(pollImmediately: true);
        await store.WaitForPollCountAsync(1);
        await clock.WaitForTimerAsync();

        scheduler.SetVisibility(PollingVisibility.MinimizedToTray);
        Assert.Equal(PollingMode.Paused, scheduler.CurrentMode);
        Assert.Null(scheduler.CurrentInterval);

        // Advancing 5 minutes while minimized to tray produces zero polls
        clock.Advance(TimeSpan.FromMinutes(5));
        await Task.Yield();
        Assert.Equal(1, store.PollCount);

        // Restoring to foreground triggers an immediate poll
        scheduler.SetVisibility(PollingVisibility.Foreground);
        await store.WaitForPollCountAsync(2);
        Assert.Equal(PollingMode.Active, scheduler.CurrentMode);
    }

    [Fact]
    public async Task ExplicitPause_And_RequestImmediatePoll_BehaveCorrectly()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeTorrentStore store = new(hasActiveTransfers: false);

        await using PollingScheduler scheduler = new(store, timeProvider: clock);
        scheduler.Start(pollImmediately: true);
        await store.WaitForPollCountAsync(1);
        await clock.WaitForTimerAsync();

        scheduler.SetPaused(true);
        Assert.True(scheduler.IsPaused);
        Assert.Equal(PollingMode.Paused, scheduler.CurrentMode);

        // Ignored while paused
        scheduler.RequestImmediatePoll();
        clock.Advance(TimeSpan.FromMinutes(1));
        await Task.Yield();
        Assert.Equal(1, store.PollCount);

        // Unpause triggers immediate poll
        scheduler.SetPaused(false);
        await store.WaitForPollCountAsync(2);
        Assert.Equal(PollingMode.Idle, scheduler.CurrentMode);

        // RequestImmediatePoll wakes idle wait immediately
        await clock.WaitForTimerAsync();
        scheduler.RequestImmediatePoll();
        await store.WaitForPollCountAsync(3);
    }

    [Fact]
    public async Task PollErrors_ApplyExponentialBackoff_AndResetOnRecovery()
    {
        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        FakeTorrentStore store = new(hasActiveTransfers: true)
        {
            ExceptionToThrow = new InvalidOperationException("RPC timeout"),
        };

        PollingOptions options = new()
        {
            ActiveInterval = TimeSpan.FromSeconds(2),
            MaxErrorBackoff = TimeSpan.FromSeconds(10),
        };

        await using PollingScheduler scheduler = new(store, options, clock);
        List<PollingErrorEventArgs> errors = [];
        SemaphoreSlim errorSignal = new(0);
        scheduler.PollFailed += (_, e) =>
        {
            errors.Add(e);
            errorSignal.Release();
        };

        scheduler.Start(pollImmediately: true);
        Assert.True(await errorSignal.WaitAsync(TimeSpan.FromSeconds(5)));

        Assert.Equal(1, scheduler.ConsecutiveFailures);
        Assert.Single(errors);
        Assert.Equal(TimeSpan.FromSeconds(4), errors[0].NextRetryDelay);
        Assert.Equal(TimeSpan.FromSeconds(4), scheduler.CurrentInterval);

        // Second failure -> 8 s backoff
        await clock.WaitForTimerAsync();
        clock.Advance(TimeSpan.FromSeconds(4));
        Assert.True(await errorSignal.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(2, scheduler.ConsecutiveFailures);
        Assert.Equal(TimeSpan.FromSeconds(8), errors[1].NextRetryDelay);

        // Third failure -> capped at MaxErrorBackoff (10 s)
        await clock.WaitForTimerAsync();
        clock.Advance(TimeSpan.FromSeconds(8));
        Assert.True(await errorSignal.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(3, scheduler.ConsecutiveFailures);
        Assert.Equal(TimeSpan.FromSeconds(10), errors[2].NextRetryDelay);

        // Recovery resets ConsecutiveFailures and restores ActiveInterval (2 s)
        store.ExceptionToThrow = null;
        await clock.WaitForTimerAsync();
        clock.Advance(TimeSpan.FromSeconds(10));
        await store.WaitForPollCountAsync(1);
        await clock.WaitForTimerAsync();
        Assert.Equal(0, scheduler.ConsecutiveFailures);
        Assert.Equal(TimeSpan.FromSeconds(2), scheduler.CurrentInterval);
    }

    [Fact]
    public async Task OptionsValidation_And_StopAsync_AreClean()
    {
        FakeTorrentStore store = new(hasActiveTransfers: false);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PollingScheduler(store, new PollingOptions { ActiveInterval = TimeSpan.Zero }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PollingScheduler(store, new PollingOptions { BackgroundInterval = TimeSpan.FromSeconds(-1) }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PollingScheduler(store, new PollingOptions { IdleInterval = TimeSpan.Zero }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new PollingScheduler(store, new PollingOptions { MaxErrorBackoff = TimeSpan.Zero }));

        ManualTimeProvider clock = new(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        await using PollingScheduler scheduler = new(store, timeProvider: clock);
        scheduler.Start(pollImmediately: true);
        await store.WaitForPollCountAsync(1);

        await scheduler.StopAsync();
        Assert.False(scheduler.IsRunning);
        Assert.Equal(PollingMode.Stopped, scheduler.CurrentMode);
        Assert.Null(scheduler.CurrentInterval);

        clock.Advance(TimeSpan.FromMinutes(1));
        await Task.Yield();
        Assert.Equal(1, store.PollCount);
    }

    private sealed class FakeTorrentStore : ITorrentStore
    {
        private readonly object _lock = new();
        private readonly List<(int Target, TaskCompletionSource Tcs)> _pollWaiters = [];
        private readonly List<(int Target, TaskCompletionSource Tcs)> _attemptWaiters = [];
        private int _pollCount;
        private int _attemptCount;

        public FakeTorrentStore(bool hasActiveTransfers)
        {
            HasActiveTransfers = hasActiveTransfers;
        }

        public bool HasActiveTransfers { get; set; }
        public Exception? ExceptionToThrow { get; set; }
        public int PollCount
        {
            get
            {
                lock (_lock)
                {
                    return _pollCount;
                }
            }
        }

        public bool HasCompletedInitialSync => true;
        public int Count => HasActiveTransfers ? 1 : 0;
        public TimeSpan FullRefreshInterval => TorrentStoreOptions.DefaultFullRefreshInterval;
        public DateTimeOffset? LastSyncUtc => null;
        public DateTimeOffset? LastFullSyncUtc => null;
        public SessionInfo? SessionInfo => null;
        public SessionStats? LatestStats => null;

        public event EventHandler<TorrentStoreChangedEventArgs>? Changed
        {
            add { }
            remove { }
        }

        public TorrentStoreSnapshot GetSnapshot() => CreateSnapshot();

        public Task<TorrentStoreChangedEventArgs> PollAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            int attempts;
            lock (_lock)
            {
                attempts = ++_attemptCount;
                ReleaseWaiters(_attemptWaiters, attempts);
            }

            if (ExceptionToThrow is not null)
            {
                return Task.FromException<TorrentStoreChangedEventArgs>(ExceptionToThrow);
            }

            TorrentStoreSnapshot snapshot = CreateSnapshot();
            int polls;
            lock (_lock)
            {
                polls = ++_pollCount;
                ReleaseWaiters(_pollWaiters, polls);
            }

            return Task.FromResult(new TorrentStoreChangedEventArgs(
                TorrentSyncKind.Delta,
                snapshot,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>()));
        }

        public Task WaitForPollCountAsync(int target) => WaitInternalAsync(_pollWaiters, () => _pollCount, target);

        public Task WaitForPollAttemptCountAsync(int target) => WaitInternalAsync(_attemptWaiters, () => _attemptCount, target);

        private Task WaitInternalAsync(List<(int Target, TaskCompletionSource Tcs)> waiters, Func<int> readCount, int target)
        {
            TaskCompletionSource tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_lock)
            {
                if (readCount() >= target)
                {
                    return Task.CompletedTask;
                }

                waiters.Add((target, tcs));
            }

            return tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        private static void ReleaseWaiters(List<(int Target, TaskCompletionSource Tcs)> waiters, int current)
        {
            for (int i = waiters.Count - 1; i >= 0; i--)
            {
                if (current >= waiters[i].Target)
                {
                    waiters[i].Tcs.TrySetResult();
                    waiters.RemoveAt(i);
                }
            }
        }

        private TorrentStoreSnapshot CreateSnapshot()
        {
            SessionStats stats = new(
                ActiveTorrentCount: HasActiveTransfers ? 1 : 0,
                PausedTorrentCount: 0,
                TorrentCount: HasActiveTransfers ? 1 : 0,
                DownloadSpeed: HasActiveTransfers ? 1024 : 0,
                UploadSpeed: 0,
                CurrentStats: new SessionMetrics(0, 0, 0, 0, 1),
                CumulativeStats: new SessionMetrics(0, 0, 0, 0, 1));

            return new TorrentStoreSnapshot(
                Array.Empty<TorrentSummary>(),
                stats,
                null,
                null,
                null,
                true);
        }

        public bool TryGetByHash(string hashString, [NotNullWhen(true)] out TorrentSummary? torrent)
        {
            torrent = null;
            return false;
        }

        public bool TryGetHashById(int torrentId, [NotNullWhen(true)] out string? hashString)
        {
            hashString = null;
            return false;
        }

        public Task<TorrentStoreChangedEventArgs> ConnectAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<TorrentStoreChangedEventArgs> ForceFullRefreshAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public void Reset() { }
        public void Dispose() { }
    }

    private sealed class ManualTimeProvider(DateTimeOffset startUtc) : TimeProvider
    {
        private readonly object _lock = new();
        private readonly List<ManualTimer> _timers = [];
        private TaskCompletionSource _timerCreated = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private DateTimeOffset _utcNow = startUtc;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_lock)
            {
                return _utcNow;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ManualTimer timer = new(this, callback, state, dueTime, period);
            lock (_lock)
            {
                _timers.Add(timer);
                _timerCreated.TrySetResult();
            }

            return timer;
        }

        public async Task WaitForTimerAsync()
        {
            TaskCompletionSource tcs;
            lock (_lock)
            {
                if (_timers.Exists(t => t.IsActive))
                {
                    return;
                }

                tcs = _timerCreated;
            }

            await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        public void Advance(TimeSpan delta)
        {
            List<ManualTimer> due = [];
            lock (_lock)
            {
                _utcNow += delta;
                foreach (ManualTimer timer in _timers)
                {
                    if (timer.IsActive && timer.DueUtc <= _utcNow)
                    {
                        due.Add(timer);
                    }
                }
            }

            foreach (ManualTimer timer in due)
            {
                timer.Fire();
            }
        }

        internal void RemoveTimer(ManualTimer timer)
        {
            lock (_lock)
            {
                _timers.Remove(timer);
                if (!_timers.Exists(t => t.IsActive))
                {
                    _timerCreated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
            }
        }

        internal sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _provider;
            private readonly TimerCallback _callback;
            private readonly object? _state;
            private bool _disposed;

            public ManualTimer(
                ManualTimeProvider provider,
                TimerCallback callback,
                object? state,
                TimeSpan dueTime,
                TimeSpan period)
            {
                _provider = provider;
                _callback = callback;
                _state = state;
                Change(dueTime, period);
            }

            public DateTimeOffset DueUtc { get; private set; }
            public bool IsActive { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                if (_disposed)
                {
                    return false;
                }

                if (dueTime == Timeout.InfiniteTimeSpan)
                {
                    IsActive = false;
                    return true;
                }

                DueUtc = _provider.GetUtcNow() + dueTime;
                IsActive = true;
                return true;
            }

            public void Fire()
            {
                if (_disposed || !IsActive)
                {
                    return;
                }

                IsActive = false;
                _callback(_state);
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                IsActive = false;
                _provider.RemoveTimer(this);
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
