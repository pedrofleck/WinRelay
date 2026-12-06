namespace WinRelay.Core.Polling;

/// <summary>
/// Power-aware polling scheduler that drives <see cref="Store.ITorrentStore.PollAsync"/> at an
/// adaptive cadence: fast in the foreground when transfers are active, throttled when idle or
/// backgrounded, and paused with zero timer wakeups when minimized to the system tray.
/// </summary>
public interface IPollingScheduler : IAsyncDisposable, IDisposable
{
    /// <summary>Gets a value indicating whether the scheduler loop is started.</summary>
    bool IsRunning { get; }

    /// <summary>Gets a value indicating whether polling is explicitly paused.</summary>
    bool IsPaused { get; }

    /// <summary>Gets the current window/tray visibility state.</summary>
    PollingVisibility Visibility { get; }

    /// <summary>Gets the current effective polling mode.</summary>
    PollingMode CurrentMode { get; }

    /// <summary>Gets the current polling interval, or <see langword="null"/> when stopped or paused.</summary>
    TimeSpan? CurrentInterval { get; }

    /// <summary>Gets the count of consecutive failed poll attempts.</summary>
    int ConsecutiveFailures { get; }

    /// <summary>Raised when <see cref="CurrentMode"/> or <see cref="CurrentInterval"/> changes.</summary>
    event EventHandler<PollingModeChangedEventArgs>? ModeChanged;

    /// <summary>Raised when a poll attempt throws an exception.</summary>
    event EventHandler<PollingErrorEventArgs>? PollFailed;

    /// <summary>
    /// Starts the background polling loop.
    /// </summary>
    /// <param name="pollImmediately">If <see langword="true"/>, executes an immediate poll before waiting.</param>
    void Start(bool pollImmediately = true);

    /// <summary>
    /// Stops the polling loop and awaits clean shutdown.
    /// </summary>
    /// <returns>A task that completes when the polling loop has exited.</returns>
    Task StopAsync();

    /// <summary>
    /// Updates the window/tray visibility state, throttling or pausing polling accordingly.
    /// Restoring from <see cref="PollingVisibility.MinimizedToTray"/> triggers an immediate poll.
    /// </summary>
    /// <param name="visibility">The new visibility state.</param>
    void SetVisibility(PollingVisibility visibility);

    /// <summary>
    /// Explicitly pauses or resumes polling. Resuming triggers an immediate poll if visible.
    /// </summary>
    /// <param name="paused"><see langword="true"/> to pause polling; <see langword="false"/> to resume.</param>
    void SetPaused(bool paused);

    /// <summary>
    /// Requests an immediate poll cycle without waiting for the current interval to elapse.
    /// Ignored when stopped or paused.
    /// </summary>
    void RequestImmediatePoll();
}
