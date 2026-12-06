using System.Globalization;
using System.Text;

namespace WinRelay.Rpc.Protocol;

/// <summary>
/// Translates canonical Transmission 4.1+ <c>snake_case</c> RPC method names, parameter keys,
/// and torrent field names to the legacy Transmission 3.x / 4.0.x wire dialect (<c>kebab-case</c>
/// and <c>camelCase</c>), and normalizes response keys back to <c>snake_case</c>.
/// </summary>
public static class RpcNameMapper
{
    private static readonly Dictionary<string, string> LegacyKebabKeys = new(StringComparer.Ordinal)
    {
        // Request/response keys that used kebab-case in Transmission <= 4.0.x
        ["delete_local_data"] = "delete-local-data",
        ["download_dir"] = "download-dir",
        ["files_wanted"] = "files-wanted",
        ["files_unwanted"] = "files-unwanted",
        ["priority_high"] = "priority-high",
        ["priority_low"] = "priority-low",
        ["priority_normal"] = "priority-normal",
        ["peer_limit"] = "peer-limit",
        ["torrent_added"] = "torrent-added",
        ["torrent_duplicate"] = "torrent-duplicate",
        ["port_is_open"] = "port-is-open",
        ["size_bytes"] = "size-bytes",
        ["total_size"] = "total_size",
        ["recently_active"] = "recently-active",
        ["anti_brute_force_enabled"] = "anti-brute-force-enabled",
        ["alt_speed_down"] = "alt-speed-down",
        ["alt_speed_enabled"] = "alt-speed-enabled",
        ["alt_speed_time_begin"] = "alt-speed-time-begin",
        ["alt_speed_time_day"] = "alt-speed-time-day",
        ["alt_speed_time_enabled"] = "alt-speed-time-enabled",
        ["alt_speed_time_end"] = "alt-speed-time-end",
        ["alt_speed_up"] = "alt-speed-up",
        ["blocklist_enabled"] = "blocklist-enabled",
        ["blocklist_size"] = "blocklist-size",
        ["blocklist_url"] = "blocklist-url",
        ["cache_size_mib"] = "cache-size-mb",
        ["config_dir"] = "config-dir",
        ["default_trackers"] = "default-trackers",
        ["dht_enabled"] = "dht-enabled",
        ["download_dir_free_space"] = "download-dir-free-space",
        ["download_queue_enabled"] = "download-queue-enabled",
        ["download_queue_size"] = "download-queue-size",
        ["idle_seeding_limit"] = "idle-seeding-limit",
        ["idle_seeding_limit_enabled"] = "idle-seeding-limit-enabled",
        ["incomplete_dir"] = "incomplete-dir",
        ["incomplete_dir_enabled"] = "incomplete-dir-enabled",
        ["lpd_enabled"] = "lpd-enabled",
        ["peer_limit_global"] = "peer-limit-global",
        ["peer_limit_per_torrent"] = "peer-limit-per-torrent",
        ["peer_port"] = "peer-port",
        ["peer_port_random_on_start"] = "peer-port-random-on-start",
        ["pex_enabled"] = "pex-enabled",
        ["port_forwarding_enabled"] = "port-forwarding-enabled",
        ["queue_stalled_enabled"] = "queue-stalled-enabled",
        ["queue_stalled_minutes"] = "queue-stalled-minutes",
        ["rename_partial_files"] = "rename-partial-files",
        ["rpc_version"] = "rpc-version",
        ["rpc_version_minimum"] = "rpc-version-minimum",
        ["rpc_version_semver"] = "rpc-version-semver",
        ["script_torrent_added_enabled"] = "script-torrent-added-enabled",
        ["script_torrent_added_filename"] = "script-torrent-added-filename",
        ["script_torrent_done_enabled"] = "script-torrent-done-enabled",
        ["script_torrent_done_filename"] = "script-torrent-done-filename",
        ["script_torrent_done_seeding_enabled"] = "script-torrent-done-seeding-enabled",
        ["script_torrent_done_seeding_filename"] = "script-torrent-done-seeding-filename",
        ["seed_queue_enabled"] = "seed-queue-enabled",
        ["seed_queue_size"] = "seed-queue-size",
        ["session_id"] = "session-id",
        ["speed_limit_down"] = "speed-limit-down",
        ["speed_limit_down_enabled"] = "speed-limit-down-enabled",
        ["speed_limit_up"] = "speed-limit-up",
        ["speed_limit_up_enabled"] = "speed-limit-up-enabled",
        ["start_added_torrents"] = "start-added-torrents",
        ["tcp_enabled"] = "tcp-enabled",
        ["trash_original_torrent_files"] = "trash-original-torrent-files",
        ["utp_enabled"] = "utp-enabled",
        ["cumulative_stats"] = "cumulative-stats",
        ["current_stats"] = "current-stats",
    };

    private static readonly Dictionary<string, string> LegacyKebabTorrentFields = new(StringComparer.Ordinal)
    {
        ["file_count"] = "file-count",
        ["primary_mime_type"] = "primary-mime-type",
    };

    /// <summary>
    /// Converts a canonical <c>snake_case</c> RPC method name (e.g. <c>torrent_get</c>)
    /// to the wire method name for the target dialect (<c>torrent-get</c> for Legacy).
    /// </summary>
    /// <param name="canonicalMethod">Canonical Transmission 4.1+ method name.</param>
    /// <param name="dialect">Target RPC dialect.</param>
    /// <returns>The wire method name.</returns>
    public static string MapMethodName(string canonicalMethod, RpcDialect dialect) =>
        dialect == RpcDialect.Legacy ? canonicalMethod.Replace('_', '-') : canonicalMethod;

    /// <summary>
    /// Converts a canonical <c>snake_case</c> torrent field name (used in <c>torrent_get</c>
    /// <c>fields</c>) to the wire field name for the target dialect (<c>camelCase</c> for Legacy).
    /// </summary>
    /// <param name="canonicalField">Canonical Transmission 4.1+ field name.</param>
    /// <param name="dialect">Target RPC dialect.</param>
    /// <returns>The wire field name.</returns>
    public static string MapTorrentField(string canonicalField, RpcDialect dialect)
    {
        if (dialect != RpcDialect.Legacy)
        {
            return canonicalField;
        }

        if (LegacyKebabTorrentFields.TryGetValue(canonicalField, out string? mapped))
        {
            return mapped;
        }

        return SnakeToCamel(canonicalField);
    }

    /// <summary>
    /// Converts a canonical <c>snake_case</c> request parameter key to the legacy wire key.
    /// Uses Transmission's historical <c>kebab-case</c> table where applicable and falls back
    /// to <c>camelCase</c> for torrent mutator keys.
    /// </summary>
    /// <param name="canonicalKey">Canonical Transmission 4.1+ parameter key.</param>
    /// <param name="dialect">Target RPC dialect.</param>
    /// <returns>The wire parameter key.</returns>
    public static string MapParameterKey(string canonicalKey, RpcDialect dialect)
    {
        if (dialect != RpcDialect.Legacy)
        {
            return canonicalKey;
        }

        if (LegacyKebabKeys.TryGetValue(canonicalKey, out string? mapped))
        {
            return mapped;
        }

        return SnakeToCamel(canonicalKey);
    }

    /// <summary>
    /// Normalizes any Transmission response key (<c>snake_case</c>, <c>kebab-case</c>, or
    /// <c>camelCase</c>) into canonical <c>snake_case</c>.
    /// </summary>
    /// <param name="wireKey">Key name returned by the Transmission server.</param>
    /// <returns>Canonical <c>snake_case</c> key.</returns>
    public static string NormalizeToSnakeCase(string wireKey)
    {
        if (string.IsNullOrEmpty(wireKey))
        {
            return wireKey;
        }

        StringBuilder sb = new(wireKey.Length + 4);
        for (int i = 0; i < wireKey.Length; i++)
        {
            char c = wireKey[i];
            if (c == '-')
            {
                sb.Append('_');
            }
            else if (char.IsUpper(c))
            {
                if (i > 0 &&
                    wireKey[i - 1] != '_' &&
                    wireKey[i - 1] != '-' &&
                    (!char.IsUpper(wireKey[i - 1]) || (i + 1 < wireKey.Length && char.IsLower(wireKey[i + 1]))))
                {
                    sb.Append('_');
                }

                sb.Append(char.ToLowerInvariant(c));
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Parses the <c>X-Transmission-Rpc-Version</c> semver header returned on HTTP 409.
    /// Major version 6 or greater indicates Transmission 4.1.0+ JSON-RPC 2.0 support.
    /// </summary>
    /// <param name="headerValue">Raw header value (e.g. <c>6.0.0</c>), or <see langword="null"/>.</param>
    /// <returns><see cref="RpcDialect.JsonRpc2"/> when major &gt;= 6; otherwise <see cref="RpcDialect.Legacy"/>.</returns>
    public static RpcDialect DetectDialectFromHeader(string? headerValue)
    {
        if (string.IsNullOrWhiteSpace(headerValue))
        {
            return RpcDialect.Legacy;
        }

        string trimmed = headerValue.Trim();
        int dotIndex = trimmed.IndexOf('.');
        string majorPart = dotIndex > 0 ? trimmed[..dotIndex] : trimmed;

        return int.TryParse(majorPart, NumberStyles.None, CultureInfo.InvariantCulture, out int major) && major >= 6
            ? RpcDialect.JsonRpc2
            : RpcDialect.Legacy;
    }

    private static string SnakeToCamel(string snake)
    {
        if (!snake.Contains('_'))
        {
            return snake;
        }

        StringBuilder sb = new(snake.Length);
        bool upperNext = false;
        for (int i = 0; i < snake.Length; i++)
        {
            char c = snake[i];
            if (c == '_')
            {
                upperNext = true;
            }
            else if (upperNext)
            {
                sb.Append(char.ToUpperInvariant(c));
                upperNext = false;
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
