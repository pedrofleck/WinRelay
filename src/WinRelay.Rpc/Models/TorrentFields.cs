namespace WinRelay.Rpc.Models;

/// <summary>
/// Transmission torrent activity status values as defined in <c>libtransmission/transmission.h</c>.
/// </summary>
public enum TorrentStatus
{
    /// <summary>Torrent is paused / stopped.</summary>
    Stopped = 0,

    /// <summary>Queued to verify local data.</summary>
    CheckWait = 1,

    /// <summary>Verifying local data.</summary>
    Check = 2,

    /// <summary>Queued to download.</summary>
    DownloadWait = 3,

    /// <summary>Actively downloading.</summary>
    Download = 4,

    /// <summary>Queued to seed.</summary>
    SeedWait = 5,

    /// <summary>Actively seeding.</summary>
    Seed = 6,
}

/// <summary>
/// Canonical Transmission 4.1+ (<c>snake_case</c>) field sets for <c>torrent_get</c>.
/// </summary>
public static class TorrentFieldSets
{
    /// <summary>
    /// Lightweight fields fetched during routine list polling (<c>recently_active</c> + <c>format: "table"</c>).
    /// Heavy fields (<c>files</c>, <c>peers</c>, <c>tracker_stats</c>, <c>pieces</c>) are intentionally excluded.
    /// </summary>
    public static readonly IReadOnlyList<string> Summary =
    [
        "id",
        "hash_string",
        "name",
        "status",
        "percent_done",
        "metadata_percent_complete",
        "rate_download",
        "rate_upload",
        "eta",
        "error",
        "error_string",
        "labels",
        "total_size",
        "upload_ratio",
        "queue_position",
        "added_date",
        "download_dir",
    ];
}
