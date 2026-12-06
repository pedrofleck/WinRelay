namespace WinRelay.Rpc.Models;

/// <summary>
/// Specifies which torrents a Transmission RPC request targets.
/// </summary>
public sealed class TorrentIds
{
    /// <summary>Targets all torrents in the session (omits <c>ids</c> parameter).</summary>
    public static TorrentIds All { get; } = new(isAll: true, isRecentlyActive: false, ids: null, hashes: null);

    /// <summary>Targets only torrents changed since the previous poll (<c>recently_active</c> / <c>recently-active</c>).</summary>
    public static TorrentIds RecentlyActive { get; } = new(isAll: false, isRecentlyActive: true, ids: null, hashes: null);

    /// <summary>Gets a value indicating whether all torrents are targeted.</summary>
    public bool IsAll { get; }

    /// <summary>Gets a value indicating whether <c>recently_active</c> delta mode is requested.</summary>
    public bool IsRecentlyActive { get; }

    /// <summary>Gets optional numeric torrent IDs.</summary>
    public IReadOnlyList<int>? NumericIds { get; }

    /// <summary>Gets optional stable SHA-1 torrent hash strings.</summary>
    public IReadOnlyList<string>? HashStrings { get; }

    private TorrentIds(bool isAll, bool isRecentlyActive, IReadOnlyList<int>? ids, IReadOnlyList<string>? hashes)
    {
        IsAll = isAll;
        IsRecentlyActive = isRecentlyActive;
        NumericIds = ids;
        HashStrings = hashes;
    }

    /// <summary>Creates a target set from one or more numeric torrent IDs.</summary>
    /// <param name="ids">Transient integer torrent IDs from the current daemon session.</param>
    /// <returns>A <see cref="TorrentIds"/> targeting the specified IDs.</returns>
    public static TorrentIds FromIds(IEnumerable<int> ids)
    {
        int[] list = ids.ToArray();
        if (list.Length == 0)
        {
            throw new ArgumentException("At least one torrent ID must be provided.", nameof(ids));
        }

        return new TorrentIds(false, false, list, null);
    }

    /// <summary>Creates a target set from one or more stable SHA-1 <c>hash_string</c> values.</summary>
    /// <param name="hashes">Stable torrent hash strings.</param>
    /// <returns>A <see cref="TorrentIds"/> targeting the specified hashes.</returns>
    public static TorrentIds FromHashes(IEnumerable<string> hashes)
    {
        string[] list = hashes.Where(h => !string.IsNullOrWhiteSpace(h)).ToArray();
        if (list.Length == 0)
        {
            throw new ArgumentException("At least one torrent hash must be provided.", nameof(hashes));
        }

        return new TorrentIds(false, false, null, list);
    }
}

/// <summary>
/// Lightweight summary of a torrent returned by <c>torrent_get</c>.
/// Use <see cref="HashString"/> (never <see cref="Id"/>) as the stable key across daemon restarts.
/// </summary>
public sealed record TorrentSummary(
    int Id,
    string HashString,
    string Name,
    TorrentStatus Status,
    double PercentDone,
    double MetadataPercentComplete,
    long RateDownload,
    long RateUpload,
    long Eta,
    int Error,
    string ErrorString,
    IReadOnlyList<string> Labels,
    long TotalSize,
    double UploadRatio,
    int QueuePosition,
    long AddedDate,
    string DownloadDir);

/// <summary>
/// Result of a <c>torrent_get</c> call, including optional <see cref="RemovedIds"/> when
/// <see cref="TorrentIds.RecentlyActive"/> was requested.
/// </summary>
public sealed record TorrentGetResult(
    IReadOnlyList<TorrentSummary> Torrents,
    IReadOnlyList<int> RemovedIds);

/// <summary>
/// Parameters for <c>torrent_add</c>. Either <see cref="Filename"/> (magnet URI or URL/path)
/// or <see cref="MetainfoBase64"/> (Base64-encoded <c>.torrent</c> bytes) must be supplied.
/// </summary>
public sealed class TorrentAddRequest
{
    /// <summary>Gets or sets a magnet URI, HTTP URL, or daemon-side file path.</summary>
    public string? Filename { get; set; }

    /// <summary>Gets or sets Base64-encoded raw <c>.torrent</c> file bytes.</summary>
    public string? MetainfoBase64 { get; set; }

    /// <summary>Gets or sets the target download directory.</summary>
    public string? DownloadDir { get; set; }

    /// <summary>Gets or sets whether to add the torrent paused (required for magnet pre-selection).</summary>
    public bool? Paused { get; set; }

    /// <summary>Gets or sets optional string labels to assign to the torrent.</summary>
    public IReadOnlyList<string>? Labels { get; set; }

    /// <summary>Gets or sets optional file indices to mark as wanted.</summary>
    public IReadOnlyList<int>? FilesWanted { get; set; }

    /// <summary>Gets or sets optional file indices to mark as unwanted.</summary>
    public IReadOnlyList<int>? FilesUnwanted { get; set; }

    /// <summary>Gets or sets optional file indices with high download priority.</summary>
    public IReadOnlyList<int>? PriorityHigh { get; set; }

    /// <summary>Gets or sets optional file indices with normal download priority.</summary>
    public IReadOnlyList<int>? PriorityNormal { get; set; }

    /// <summary>Gets or sets optional file indices with low download priority.</summary>
    public IReadOnlyList<int>? PriorityLow { get; set; }

    /// <summary>Gets or sets optional cookies string (<c>NAME=VALUE; ...</c>).</summary>
    public string? Cookies { get; set; }
}

/// <summary>
/// Result of a <c>torrent_add</c> call.
/// </summary>
public sealed record TorrentAddResult(
    int Id,
    string Name,
    string HashString,
    bool IsDuplicate);

/// <summary>
/// Result of a <c>torrent_rename_path</c> call.
/// </summary>
public sealed record TorrentRenameResult(
    int Id,
    string Path,
    string Name);

/// <summary>
/// Core session metadata and configuration returned by <c>session_get</c>.
/// </summary>
public sealed record SessionInfo(
    string Version,
    int RpcVersion,
    int RpcVersionMinimum,
    string RpcVersionSemver,
    string DownloadDir,
    bool AltSpeedEnabled,
    long AltSpeedDown,
    long AltSpeedUp,
    bool SpeedLimitDownEnabled,
    long SpeedLimitDown,
    bool SpeedLimitUpEnabled,
    long SpeedLimitUp,
    int PeerPort);

/// <summary>
/// Cumulative or current-session transfer counters from <c>session_stats</c>.
/// </summary>
public sealed record SessionMetrics(
    long UploadedBytes,
    long DownloadedBytes,
    long FilesAdded,
    long SecondsActive,
    long SessionCount);

/// <summary>
/// Global transfer speeds and torrent counts returned by <c>session_stats</c>.
/// </summary>
public sealed record SessionStats(
    int ActiveTorrentCount,
    int PausedTorrentCount,
    int TorrentCount,
    long DownloadSpeed,
    long UploadSpeed,
    SessionMetrics CurrentStats,
    SessionMetrics CumulativeStats);

/// <summary>
/// Disk free-space report returned by <c>free_space</c>.
/// </summary>
public sealed record FreeSpaceResult(
    string Path,
    long SizeBytes,
    long TotalSize);

/// <summary>
/// Incoming peer port reachability test result returned by <c>port_test</c>.
/// </summary>
public sealed record PortTestResult(
    bool PortIsOpen,
    string? IpProtocol);

/// <summary>
/// Combined result of a batched <c>torrent_get</c> + <c>session_stats</c> poll cycle.
/// </summary>
public sealed record TorrentBatchPollResult(
    TorrentGetResult Torrents,
    SessionStats Stats);
