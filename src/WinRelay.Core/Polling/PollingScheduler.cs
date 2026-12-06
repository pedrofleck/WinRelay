using WinRelay.Core.Store;

namespace WinRelay.Core.Polling;

/// <summary>
/// Power-aware polling scheduler that adapts <see cref="ITorrentStore.PollAsync"/> frequency
/// based on transfer activity, window visibility, explicit pause state, and error backoff.
/// </summary>
public sealed class PollingScheduler : IPollingScheduler
{
    private readonly ITorrentStore _store;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _activeInterval;
    private readonly TimeSpan _backgroundInterval;
    private readonly TimeSpan _idleInterval;
    private readonly TimeSpan _maxErrorBackoff;
    private readonly object _stateLock = new();

    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _wakeCts;
    private Task? _loopTask;

    private bool _isRunning;
    private bool _isPaused;
    private PollingVisibility _visibility = PollingVisibility.Foreground;
    private bool _hasActiveTransfers;
    private int _consecutiveFailures;
    private PollingMode _currentMode = PollingMode.Stopped;
    private TimeSpan? _currentInterval;
    private bool _immediatePollRequested;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="PollingScheduler"/> class.
    /// </summary>
    /// <param name="store">The torrent store to poll.</param>
    /// <param name="options">Optional polling intervals and backoff limits.</param>
    /// <param name="timeProvider">Optional time provider for deterministic testing.</param>
    public PollingScheduler(
        ITorrentStore store,
        PollingOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(store);

        PollingOptions resolved = options ?? new PollingOptions();
        ValidatePositive(resolved.ActiveInterval, nameof(options), "ActiveInterval must be greater than zero.");
        ValidatePositive(resolved.BackgroundInterval, nameof(options), "BackgroundInterval must be greater than zero.");
        ValidatePositive(resolved.IdleInterval, nameof(options), "IdleInterval must be greater than zero.");
        ValidatePositive(resolved.MaxErrorBackoff, nameof(options), "MaxErrorBackoff must be greater than zero.");

        _store = store;
        _activeInterval = resolved.ActiveInterval;
        _backgroundInterval = resolved.BackgroundInterval;
        _idleInterval = resolved.IdleInterval;
        _maxErrorBackoff = resolved.MaxErrorBackoff;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _hasActiveTransfers = _store.GetSnapshot().HasActiveTransfers;
    }

    /// <inheritdoc />
    public bool IsRunning
    {
        get
        {
            lock (_stateLock)
            {
                return _isRunning;
            }
        }
    }

    /// <inheritdoc />
    public bool IsPaused
    {
        get
        {
            lock (_stateLock)
            {
                return _isPaused;
            }
        }
    }

    /// <inheritdoc />
    public PollingVisibility Visibility
    {
        get
        {
            lock (_stateLock)
            {
                return _visibility;
            }
        }
    }

    /// <inheritdoc />
    public PollingMode CurrentMode
    {
        get
        {
            lock (_stateLock)
            {
                return _currentMode;
            }
        }
    }

    /// <inheritdoc />
    public TimeSpan? CurrentInterval
    {
        get
        {
            lock (_stateLock)
            {
                return _currentInterval;
            }
        }
    }

    /// <inheritdoc />
    public int ConsecutiveFailures
    {
        get
        {
            lock (_stateLock)
            {
                return _consecutiveFailures;
            }
        }
    }

    /// <inheritdoc />
    public event EventHandler<PollingModeChangedEventArgs>? ModeChanged;

    /// <inheritdoc />
    public event EventHandler<PollingErrorEventArgs>? PollFailed;

    /// <inheritdoc />
    public void Start(bool pollImmediately = true)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        PollingModeChangedEventArgs? modeChanged = null;
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isRunning)
            {
                return;
            }

            _runCts = new CancellationTokenSource();
            _wakeCts = new CancellationTokenSource();
            _isRunning = true;
            _consecutiveFailures = 0;
            _hasActiveTransfers = _store.GetSnapshot().HasActiveTransfers;
            _immediatePollRequested = pollImmediately;

            modeChanged = RecomputeModeAndIntervalLocked();
            CancellationToken runToken = _runCts.Token;
            _loopTask = Task.Run(() => RunLoopAsync(runToken), CancellationToken.None);
        }

        if (modeChanged is not null)
        {
            ModeChanged?.Invoke(this, modeChanged);
        }
    }

    /// <inheritdoc />
    public async Task StopAsync()
    {
        Task? loopToAwait;
        CancellationTokenSource? runCts;
        CancellationTokenSource? wakeCts;
        PollingModeChangedEventArgs? modeChanged;

        lock (_stateLock)
        {
            if (!_isRunning)
            {
                return;
            }

            loopToAwait = _loopTask;
            runCts = _runCts;
            wakeCts = _wakeCts;

            _loopTask = null;
            _runCts = null;
            _wakeCts = null;
            _isRunning = false;
            _immediatePollRequested = false;
            _consecutiveFailures = 0;

            modeChanged = RecomputeModeAndIntervalLocked();
        }

        if (runCts is not null)
        {
            await runCts.CancelAsync().ConfigureAwait(false);
        }

        if (wakeCts is not null)
        {
            await wakeCts.CancelAsync().ConfigureAwait(false);
        }

        if (loopToAwait is not null)
        {
            try
            {
                await loopToAwait.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        runCts?.Dispose();
        wakeCts?.Dispose();

        if (modeChanged is not null)
        {
            ModeChanged?.Invoke(this, modeChanged);
        }
    }

    /// <inheritdoc />
    public void SetVisibility(PollingVisibility visibility)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        PollingModeChangedEventArgs? modeChanged = null;
        CancellationTokenSource? oldWake = null;

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_visibility == visibility)
            {
                return;
            }

            bool wasTray = _visibility == PollingVisibility.MinimizedToTray;
            _visibility = visibility;

            if (_isRunning && wasTray && visibility != PollingVisibility.MinimizedToTray && !_isPaused)
            {
                _immediatePollRequested = true;
            }

            modeChanged = RecomputeModeAndIntervalLocked();
            if (_isRunning)
            {
                oldWake = SwapWakeCtsLocked();
            }
        }

        CancelAndDisposeWake(oldWake);

        if (modeChanged is not null)
        {
            ModeChanged?.Invoke(this, modeChanged);
        }
    }

    /// <inheritdoc />
    public void SetPaused(bool paused)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        PollingModeChangedEventArgs? modeChanged = null;
        CancellationTokenSource? oldWake = null;

        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_isPaused == paused)
            {
                return;
            }

            _isPaused = paused;

            if (_isRunning && !paused && _visibility != PollingVisibility.MinimizedToTray)
            {
                _immediatePollRequested = true;
            }

            modeChanged = RecomputeModeAndIntervalLocked();
            if (_isRunning)
            {
                oldWake = SwapWakeCtsLocked();
            }
        }

        CancelAndDisposeWake(oldWake);

        if (modeChanged is not null)
        {
            ModeChanged?.Invoke(this, modeChanged);
        }
    }

    /// <inheritdoc />
    public void RequestImmediatePoll()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        CancellationTokenSource? oldWake;
        lock (_stateLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_isRunning || _isPaused || _visibility == PollingVisibility.MinimizedToTray)
            {
                return;
            }

            _immediatePollRequested = true;
            oldWake = SwapWakeCtsLocked();
        }

        CancelAndDisposeWake(oldWake);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        await StopAsync().ConfigureAwait(false);
        _disposed = true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        StopAsync().GetAwaiter().GetResult();
        _disposed = true;
    }

    private async Task RunLoopAsync(CancellationToken runToken)
    {
        while (!runToken.IsCancellationRequested)
        {
            bool isPaused;
            bool pollNow;
            CancellationToken wakeToken;
            TimeSpan delay;

            lock (_stateLock)
            {
                if (!_isRunning)
                {
                    break;
                }

                isPaused = _isPaused || _visibility == PollingVisibility.MinimizedToTray;
                pollNow = !isPaused && _immediatePollRequested;
                if (pollNow)
                {
                    _immediatePollRequested = false;
                }

                wakeToken = _wakeCts?.Token ?? CancellationToken.None;
                delay = _currentInterval ?? _idleInterval;
            }

            if (isPaused)
            {
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(runToken, wakeToken);
                try
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }

                continue;
            }

            if (!pollNow)
            {
                using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(runToken, wakeToken);
                try
                {
                    await Task.Delay(delay, _timeProvider, linked.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    if (runToken.IsCancellationRequested)
                    {
                        break;
                    }

                    continue;
                }
            }

            try
            {
                TorrentStoreChangedEventArgs result = await _store.PollAsync(runToken).ConfigureAwait(false);

                PollingModeChangedEventArgs? modeChanged;
                lock (_stateLock)
                {
                    _consecutiveFailures = 0;
                    _hasActiveTransfers = result.Snapshot.HasActiveTransfers;
                    modeChanged = RecomputeModeAndIntervalLocked();
                }

                if (modeChanged is not null)
                {
                    ModeChanged?.Invoke(this, modeChanged);
                }
            }
            catch (OperationCanceledException) when (runToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                PollingModeChangedEventArgs? modeChanged;
                PollingErrorEventArgs errorArgs;

                lock (_stateLock)
                {
                    _consecutiveFailures++;
                    modeChanged = RecomputeModeAndIntervalLocked();
                    TimeSpan nextDelay = _currentInterval ?? _idleInterval;
                    errorArgs = new PollingErrorEventArgs(ex, _consecutiveFailures, nextDelay);
                }

                if (modeChanged is not null)
                {
                    ModeChanged?.Invoke(this, modeChanged);
                }

                PollFailed?.Invoke(this, errorArgs);
            }
        }
    }

    private PollingModeChangedEventArgs? RecomputeModeAndIntervalLocked()
    {
        PollingMode previousMode = _currentMode;
        TimeSpan? previousInterval = _currentInterval;

        PollingMode nextMode;
        TimeSpan? nextInterval;

        if (!_isRunning)
        {
            nextMode = PollingMode.Stopped;
            nextInterval = null;
        }
        else if (_isPaused || _visibility == PollingVisibility.MinimizedToTray)
        {
            nextMode = PollingMode.Paused;
            nextInterval = null;
        }
        else
        {
            TimeSpan baseInterval;
            if (_hasActiveTransfers && _visibility == PollingVisibility.Foreground)
            {
                nextMode = PollingMode.Active;
                baseInterval = _activeInterval;
            }
            else if (_hasActiveTransfers && _visibility == PollingVisibility.Background)
            {
                nextMode = PollingMode.Throttled;
                baseInterval = _backgroundInterval;
            }
            else
            {
                nextMode = PollingMode.Idle;
                baseInterval = _idleInterval;
            }

            if (_consecutiveFailures > 0)
            {
                int shift = Math.Min(_consecutiveFailures, 5);
                long multiplier = 1L << shift;
                long backedOffTicks = baseInterval.Ticks <= _maxErrorBackoff.Ticks / multiplier
                    ? baseInterval.Ticks * multiplier
                    : _maxErrorBackoff.Ticks;
                nextInterval = TimeSpan.FromTicks(Math.Min(_maxErrorBackoff.Ticks, backedOffTicks));
            }
            else
            {
                nextInterval = baseInterval;
            }
        }

        _currentMode = nextMode;
        _currentInterval = nextInterval;

        if (previousMode == nextMode && previousInterval == nextInterval)
        {
            return null;
        }

        return new PollingModeChangedEventArgs(previousMode, nextMode, nextInterval);
    }

    private CancellationTokenSource? SwapWakeCtsLocked()
    {
        CancellationTokenSource? previous = _wakeCts;
        _wakeCts = new CancellationTokenSource();
        return previous;
    }

    private static void CancelAndDisposeWake(CancellationTokenSource? wakeCts)
    {
        if (wakeCts is null)
        {
            return;
        }

        try
        {
            wakeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            wakeCts.Dispose();
        }
    }

    private static void ValidatePositive(TimeSpan value, string paramName, string message)
    {
        if (value <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(paramName, message);
        }
    }
}
