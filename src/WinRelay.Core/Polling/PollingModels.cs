namespace WinRelay.Core.Polling;

/// <summary>
/// Represents the current window/tray visibility state used to scale polling frequency.
/// </summary>
public enum PollingVisibility
{
    /// <summary>Main window is visible and focused.</summary>
    Foreground = 0,

    /// <summary>Main window is unfocused or minimized to the taskbar (throttled).</summary>
    Background = 1,

    /// <summary>Application is hidden in the system tray (polling paused).</summary>
    MinimizedToTray = 2,
}

/// <summary>
/// Represents the active operating mode of <see cref="IPollingScheduler"/>.
/// </summary>
public enum PollingMode
{
    /// <summary>Scheduler is stopped and not polling.</summary>
    Stopped = 0,

    /// <summary>Scheduler is running but paused (explicitly or minimized to tray).</summary>
    Paused = 1,

    /// <summary>Foreground polling with active transfers at <see cref="PollingOptions.ActiveInterval"/>.</summary>
    Active = 2,

    /// <summary>Background polling with active transfers at <see cref="PollingOptions.BackgroundInterval"/>.</summary>
    Throttled = 3,

    /// <summary>Idle polling when no transfers are active at <see cref="PollingOptions.IdleInterval"/>.</summary>
    Idle = 4,
}

/// <summary>
/// Configuration intervals for <see cref="PollingScheduler"/>.
/// </summary>
public sealed class PollingOptions
{
    /// <summary>Default foreground active-transfer polling interval (2 seconds).</summary>
    public static readonly TimeSpan DefaultActiveInterval = TimeSpan.FromSeconds(2);

    /// <summary>Default background/unfocused active-transfer polling interval (5 seconds).</summary>
    public static readonly TimeSpan DefaultBackgroundInterval = TimeSpan.FromSeconds(5);

    /// <summary>Default idle polling interval when no transfers are active (10 seconds).</summary>
    public static readonly TimeSpan DefaultIdleInterval = TimeSpan.FromSeconds(10);

    /// <summary>Default maximum exponential backoff delay on consecutive poll failures (30 seconds).</summary>
    public static readonly TimeSpan DefaultMaxErrorBackoff = TimeSpan.FromSeconds(30);

    /// <summary>Gets or sets the polling interval when foregrounded with active transfers.</summary>
    public TimeSpan ActiveInterval { get; set; } = DefaultActiveInterval;

    /// <summary>Gets or sets the polling interval when backgrounded with active transfers.</summary>
    public TimeSpan BackgroundInterval { get; set; } = DefaultBackgroundInterval;

    /// <summary>Gets or sets the polling interval when no transfers are active.</summary>
    public TimeSpan IdleInterval { get; set; } = DefaultIdleInterval;

    /// <summary>Gets or sets the maximum retry delay after consecutive poll errors.</summary>
    public TimeSpan MaxErrorBackoff { get; set; } = DefaultMaxErrorBackoff;
}

/// <summary>
/// Event arguments raised when <see cref="IPollingScheduler.CurrentMode"/> or
/// <see cref="IPollingScheduler.CurrentInterval"/> changes.
/// </summary>
public sealed class PollingModeChangedEventArgs : EventArgs
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PollingModeChangedEventArgs"/> class.
    /// </summary>
    /// <param name="previousMode">The previous polling mode.</param>
    /// <param name="currentMode">The new polling mode.</param>
    /// <param name="currentInterval">The new polling interval, or <see langword="null"/> when stopped or paused.</param>
    public PollingModeChangedEventArgs(
        PollingMode previousMode,
        PollingMode currentMode,
        TimeSpan? currentInterval)
    {
        PreviousMode = previousMode;
        CurrentMode = currentMode;
        CurrentInterval = currentInterval;
    }

    /// <summary>Gets the previous polling mode.</summary>
    public PollingMode PreviousMode { get; }

    /// <summary>Gets the current polling mode.</summary>
    public PollingMode CurrentMode { get; }

    /// <summary>Gets the current polling interval, or <see langword="null"/> when stopped or paused.</summary>
    public TimeSpan? CurrentInterval { get; }
}

/// <summary>
/// Event arguments raised when a scheduled poll fails.
/// </summary>
public sealed class PollingErrorEventArgs : EventArgs
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PollingErrorEventArgs"/> class.
    /// </summary>
    /// <param name="exception">The exception thrown by <c>PollAsync</c>.</param>
    /// <param name="consecutiveFailures">The number of consecutive failed polls.</param>
    /// <param name="nextRetryDelay">The computed delay before the next retry.</param>
    public PollingErrorEventArgs(
        Exception exception,
        int consecutiveFailures,
        TimeSpan nextRetryDelay)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Exception = exception;
        ConsecutiveFailures = consecutiveFailures;
        NextRetryDelay = nextRetryDelay;
    }

    /// <summary>Gets the exception that caused the poll failure.</summary>
    public Exception Exception { get; }

    /// <summary>Gets the consecutive failure count.</summary>
    public int ConsecutiveFailures { get; }

    /// <summary>Gets the scheduled delay before the next poll attempt.</summary>
    public TimeSpan NextRetryDelay { get; }
}
