using System.Text.Json;
using WinRelay.Rpc.Models;
using WinRelay.Rpc.Protocol;
using Xunit;

namespace WinRelay.Rpc.Tests;

public sealed class TorrentTableParserTests
{
    [Fact]
    public void ParseTorrentGetResult_DecodesJsonRpc2TableFormatAndRemovedIds()
    {
        const string json = """
        {
          "torrents": [
            ["id", "hash_string", "name", "status", "percent_done", "metadata_percent_complete", "rate_download", "rate_upload", "eta", "error", "error_string", "labels", "total_size", "upload_ratio", "queue_position", "added_date", "download_dir"],
            [7, "aabbcc112233", "ubuntu-26.04.iso", 4, 0.75, 1.0, 5242880, 131072, 42, 0, "", ["linux", "iso"], 4294967296, 0.5, 1, 1764000000, "C:\\Downloads"]
          ],
          "removed": [3, 9]
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        TorrentGetResult result = TorrentTableParser.ParseTorrentGetResult(doc.RootElement);

        Assert.Single(result.Torrents);
        TorrentSummary t = result.Torrents[0];
        Assert.Equal(7, t.Id);
        Assert.Equal("aabbcc112233", t.HashString);
        Assert.Equal("ubuntu-26.04.iso", t.Name);
        Assert.Equal(TorrentStatus.Download, t.Status);
        Assert.Equal(0.75, t.PercentDone);
        Assert.Equal(5242880, t.RateDownload);
        Assert.Equal(["linux", "iso"], t.Labels);
        Assert.Equal([3, 9], result.RemovedIds);
    }

    [Fact]
    public void ParseTorrentGetResult_DecodesLegacyCamelCaseObjects()
    {
        const string json = """
        {
          "torrents": [
            {
              "id": 2,
              "hashString": "deadbeef",
              "name": "debian.iso",
              "status": 6,
              "percentDone": 1.0,
              "metadataPercentComplete": 1.0,
              "rateDownload": 0,
              "rateUpload": 250000,
              "eta": -1,
              "error": 0,
              "errorString": "",
              "labels": [],
              "totalSize": 700000000,
              "uploadRatio": 2.1,
              "queuePosition": 0,
              "addedDate": 1700000000,
              "downloadDir": "/downloads"
            }
          ]
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        TorrentGetResult result = TorrentTableParser.ParseTorrentGetResult(doc.RootElement);

        Assert.Single(result.Torrents);
        Assert.Equal("deadbeef", result.Torrents[0].HashString);
        Assert.Equal(TorrentStatus.Seed, result.Torrents[0].Status);
        Assert.Equal(2.1, result.Torrents[0].UploadRatio);
    }

    [Theory]
    [InlineData("""{ "torrents": [] }""")]
    [InlineData("""{ "torrents": null }""")]
    [InlineData("""{}""")]
    [InlineData("null")]
    public void ParseTorrentGetResult_HandlesEmptyMissingAndNullPayloads(string json)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        TorrentGetResult result = TorrentTableParser.ParseTorrentGetResult(doc.RootElement);

        Assert.Empty(result.Torrents);
        Assert.Empty(result.RemovedIds);
    }

    [Fact]
    public void ParseTorrentGetResult_HeaderOnlyTable_ReturnsEmptyTorrentsAndPreservesRemovedIds()
    {
        const string json = """
        {
          "torrents": [
            ["id", "hash_string", "name"]
          ],
          "removed": [5]
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        TorrentGetResult result = TorrentTableParser.ParseTorrentGetResult(doc.RootElement);

        Assert.Empty(result.Torrents);
        Assert.Equal([5], result.RemovedIds);
    }

    [Fact]
    public void ParseTorrentGetResult_HandlesNullAndMissingFieldsInTableAndObjectFormats()
    {
        const string tableJson = """
        {
          "torrents": [
            ["id", null, "hash_string", "name", "labels", "eta"],
            [11, "ignored", "hash11", null, null]
          ]
        }
        """;

        using (JsonDocument doc = JsonDocument.Parse(tableJson))
        {
            TorrentGetResult result = TorrentTableParser.ParseTorrentGetResult(doc.RootElement);
            Assert.Single(result.Torrents);
            TorrentSummary t = result.Torrents[0];
            Assert.Equal(11, t.Id);
            Assert.Equal("hash11", t.HashString);
            Assert.Equal(string.Empty, t.Name);
            Assert.Empty(t.Labels);
            Assert.Equal(0, t.Eta);
        }

        const string objJson = """
        {
          "torrents": [
            {
              "id": 12,
              "hashString": "hash12",
              "name": null,
              "labels": ["ok", null, ""],
              "eta": null
            }
          ]
        }
        """;

        using (JsonDocument doc = JsonDocument.Parse(objJson))
        {
            TorrentGetResult result = TorrentTableParser.ParseTorrentGetResult(doc.RootElement);
            Assert.Single(result.Torrents);
            TorrentSummary t = result.Torrents[0];
            Assert.Equal(12, t.Id);
            Assert.Equal("hash12", t.HashString);
            Assert.Equal(string.Empty, t.Name);
            Assert.Equal(["ok"], t.Labels);
            Assert.Equal(0, t.Eta);
        }
    }

    [Fact]
    public void ParseTorrentGetResult_DecodesLegacyCamelCaseTableFormatAndRemovedIds()
    {
        const string json = """
        {
          "torrents": [
            ["id", "hashString", "name", "status", "percentDone", "rateDownload", "downloadDir"],
            [8, "legacytable", "mint.iso", 4, 0.25, 102400, "/mnt/torrents"]
          ],
          "removed": [1, 2]
        }
        """;

        using JsonDocument doc = JsonDocument.Parse(json);
        TorrentGetResult result = TorrentTableParser.ParseTorrentGetResult(doc.RootElement);

        Assert.Single(result.Torrents);
        Assert.Equal("legacytable", result.Torrents[0].HashString);
        Assert.Equal(TorrentStatus.Download, result.Torrents[0].Status);
        Assert.Equal(0.25, result.Torrents[0].PercentDone);
        Assert.Equal("/mnt/torrents", result.Torrents[0].DownloadDir);
        Assert.Equal([1, 2], result.RemovedIds);
    }
}
