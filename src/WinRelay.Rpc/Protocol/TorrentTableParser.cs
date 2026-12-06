using System.Text.Json;
using WinRelay.Rpc.Models;

namespace WinRelay.Rpc.Protocol;

/// <summary>
/// Parses Transmission <c>torrent_get</c> payloads in both <c>format: "table"</c> (columnar
/// arrays) and <c>format: "objects"</c> formats, seamlessly normalizing Transmission 4.1+
/// <c>snake_case</c> and legacy <c>camelCase</c> field names.
/// </summary>
public static class TorrentTableParser
{
    /// <summary>
    /// Parses the <c>result</c> / <c>arguments</c> JSON object of a <c>torrent_get</c> response.
    /// </summary>
    /// <param name="payload">JSON object containing <c>torrents</c> and optional <c>removed</c>.</param>
    /// <returns>The parsed <see cref="TorrentGetResult"/>.</returns>
    public static TorrentGetResult ParseTorrentGetResult(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return new TorrentGetResult(Array.Empty<TorrentSummary>(), Array.Empty<int>());
        }

        List<TorrentSummary> torrents = [];
        if (payload.TryGetProperty("torrents", out JsonElement torrentsElem) &&
            torrentsElem.ValueKind == JsonValueKind.Array &&
            torrentsElem.GetArrayLength() > 0)
        {
            JsonElement first = torrentsElem[0];
            if (first.ValueKind == JsonValueKind.Array)
            {
                ParseTableFormat(torrentsElem, torrents);
            }
            else if (first.ValueKind == JsonValueKind.Object)
            {
                ParseObjectFormat(torrentsElem, torrents);
            }
        }

        List<int> removed = [];
        if (payload.TryGetProperty("removed", out JsonElement removedElem) &&
            removedElem.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in removedElem.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int id))
                {
                    removed.Add(id);
                }
            }
        }

        return new TorrentGetResult(torrents, removed);
    }

    private static void ParseTableFormat(JsonElement tableArray, List<TorrentSummary> output)
    {
        JsonElement headerRow = tableArray[0];
        Dictionary<string, int> columnIndex = new(StringComparer.Ordinal);
        int col = 0;
        foreach (JsonElement headerCell in headerRow.EnumerateArray())
        {
            if (headerCell.ValueKind == JsonValueKind.String)
            {
                string? rawName = headerCell.GetString();
                if (!string.IsNullOrEmpty(rawName))
                {
                    columnIndex[RpcNameMapper.NormalizeToSnakeCase(rawName)] = col;
                }
            }

            col++;
        }

        int rowCount = tableArray.GetArrayLength();
        for (int r = 1; r < rowCount; r++)
        {
            JsonElement row = tableArray[r];
            if (row.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            int rowLen = row.GetArrayLength();

            JsonElement? GetCell(string canonicalKey) =>
                columnIndex.TryGetValue(canonicalKey, out int idx) && idx < rowLen
                    ? row[idx]
                    : null;

            output.Add(BuildSummary(GetCell));
        }
    }

    private static void ParseObjectFormat(JsonElement objectsArray, List<TorrentSummary> output)
    {
        foreach (JsonElement obj in objectsArray.EnumerateArray())
        {
            if (obj.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            Dictionary<string, JsonElement> props = new(StringComparer.Ordinal);
            foreach (JsonProperty prop in obj.EnumerateObject())
            {
                props[RpcNameMapper.NormalizeToSnakeCase(prop.Name)] = prop.Value;
            }

            JsonElement? GetProp(string canonicalKey) =>
                props.TryGetValue(canonicalKey, out JsonElement val) ? val : null;

            output.Add(BuildSummary(GetProp));
        }
    }

    private static TorrentSummary BuildSummary(Func<string, JsonElement?> getValue)
    {
        return new TorrentSummary(
            Id: ReadInt32(getValue("id")),
            HashString: ReadString(getValue("hash_string")),
            Name: ReadString(getValue("name")),
            Status: (TorrentStatus)ReadInt32(getValue("status")),
            PercentDone: ReadDouble(getValue("percent_done")),
            MetadataPercentComplete: ReadDouble(getValue("metadata_percent_complete")),
            RateDownload: ReadInt64(getValue("rate_download")),
            RateUpload: ReadInt64(getValue("rate_upload")),
            Eta: ReadInt64(getValue("eta")),
            Error: ReadInt32(getValue("error")),
            ErrorString: ReadString(getValue("error_string")),
            Labels: ReadStringList(getValue("labels")),
            TotalSize: ReadInt64(getValue("total_size")),
            UploadRatio: ReadDouble(getValue("upload_ratio")),
            QueuePosition: ReadInt32(getValue("queue_position")),
            AddedDate: ReadInt64(getValue("added_date")),
            DownloadDir: ReadString(getValue("download_dir")));
    }

    private static int ReadInt32(JsonElement? elem) =>
        elem is { ValueKind: JsonValueKind.Number } e && e.TryGetInt32(out int v) ? v : 0;

    private static long ReadInt64(JsonElement? elem) =>
        elem is { ValueKind: JsonValueKind.Number } e && e.TryGetInt64(out long v) ? v : 0L;

    private static double ReadDouble(JsonElement? elem) =>
        elem is { ValueKind: JsonValueKind.Number } e && e.TryGetDouble(out double v) ? v : 0.0;

    private static string ReadString(JsonElement? elem) =>
        elem is { ValueKind: JsonValueKind.String } e ? (e.GetString() ?? string.Empty) : string.Empty;

    private static IReadOnlyList<string> ReadStringList(JsonElement? elem)
    {
        if (elem is not { ValueKind: JsonValueKind.Array } arr || arr.GetArrayLength() == 0)
        {
            return Array.Empty<string>();
        }

        List<string> list = new(arr.GetArrayLength());
        foreach (JsonElement item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                string? s = item.GetString();
                if (!string.IsNullOrEmpty(s))
                {
                    list.Add(s);
                }
            }
        }

        return list;
    }
}
