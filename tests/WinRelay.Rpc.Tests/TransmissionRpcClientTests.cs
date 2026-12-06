using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinRelay.Rpc;
using WinRelay.Rpc.Models;
using WinRelay.Rpc.Protocol;
using Xunit;

namespace WinRelay.Rpc.Tests;

public sealed class TransmissionRpcClientTests
{
    [Fact]
    public async Task Client_AutoNegotiatesJsonRpc2_AndExecutesBatchedPoll()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-41",
            rpcVersionHeader: "6.0.0",
            responder: (body, req) =>
            {
                Assert.Equal("Basic", req.Headers.Authorization?.Scheme);
                using JsonDocument doc = JsonDocument.Parse(body);
                Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
                Assert.Equal(2, doc.RootElement.GetArrayLength());

                long id0 = doc.RootElement[0].GetProperty("id").GetInt64();
                long id1 = doc.RootElement[1].GetProperty("id").GetInt64();
                Assert.Equal("torrent_get", doc.RootElement[0].GetProperty("method").GetString());
                Assert.Equal("recently_active", doc.RootElement[0].GetProperty("params").GetProperty("ids").GetString());
                Assert.Equal("table", doc.RootElement[0].GetProperty("params").GetProperty("format").GetString());

                string response = $$"""
                [
                  {
                    "jsonrpc": "2.0",
                    "id": {{id0}},
                    "result": {
                      "torrents": [
                        ["id", "hash_string", "name", "status", "percent_done"],
                        [1, "abc123", "archlinux.iso", 4, 0.5]
                      ],
                      "removed": [99]
                    }
                  },
                  {
                    "jsonrpc": "2.0",
                    "id": {{id1}},
                    "result": {
                      "active_torrent_count": 1,
                      "paused_torrent_count": 0,
                      "torrent_count": 1,
                      "download_speed": 1048576,
                      "upload_speed": 65536,
                      "current_stats": { "uploaded_bytes": 100, "downloaded_bytes": 200, "files_added": 1, "seconds_active": 10, "session_count": 1 },
                      "cumulative_stats": { "uploaded_bytes": 1000, "downloaded_bytes": 2000, "files_added": 5, "seconds_active": 100, "session_count": 3 }
                    }
                  }
                ]
                """;
                return MockTransmissionHandler.JsonOk(response);
            });

        TransmissionRpcOptions options = new()
        {
            Username = "winrelay",
            Password = "secret",
        };

        using TransmissionRpcClient client = new(options, handler);
        TorrentBatchPollResult batch = await client.PollSummaryAndStatsAsync(TorrentIds.RecentlyActive);

        Assert.Equal(RpcDialect.JsonRpc2, client.ActiveDialect);
        Assert.Equal(1, handler.ConflictCount);
        Assert.Single(batch.Torrents.Torrents);
        Assert.Equal("abc123", batch.Torrents.Torrents[0].HashString);
        Assert.Equal([99], batch.Torrents.RemovedIds);
        Assert.Equal(1048576, batch.Stats.DownloadSpeed);
    }

    [Fact]
    public async Task Client_FallsBackToLegacyDialect_When409OmitsRpcVersionHeader()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-40",
            rpcVersionHeader: null,
            responder: (body, _) =>
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                string method = doc.RootElement.GetProperty("method").GetString()!;
                if (method == "torrent-get")
                {
                    Assert.Equal("recently-active", doc.RootElement.GetProperty("arguments").GetProperty("ids").GetString());
                    return MockTransmissionHandler.JsonOk("""
                    {
                      "result": "success",
                      "arguments": {
                        "torrents": [
                          ["id", "hashString", "name", "status", "percentDone"],
                          [4, "legacyhash", "fedora.iso", 6, 1.0]
                        ],
                        "removed": []
                      }
                    }
                    """);
                }

                if (method == "session-get")
                {
                    return MockTransmissionHandler.JsonOk("""
                    {
                      "result": "success",
                      "arguments": {
                        "version": "4.0.6",
                        "rpc-version": 17,
                        "rpc-version-minimum": 14,
                        "rpc-version-semver": "5.4.0",
                        "download-dir": "/downloads",
                        "peer-port": 51413
                      }
                    }
                    """);
                }

                throw new InvalidOperationException($"Unexpected method {method}");
            });

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);
        SessionInfo session = await client.GetSessionAsync();
        TorrentGetResult torrents = await client.GetTorrentsAsync(TorrentIds.RecentlyActive);

        Assert.Equal(RpcDialect.Legacy, client.ActiveDialect);
        Assert.Equal("4.0.6", session.Version);
        Assert.Equal("/downloads", session.DownloadDir);
        Assert.Single(torrents.Torrents);
        Assert.Equal("legacyhash", torrents.Torrents[0].HashString);
    }

    [Fact]
    public async Task Client_ThrowsTransmissionRpcException_OnJsonRpc2Error()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-err",
            rpcVersionHeader: "6.0.0",
            responder: (_, _) => MockTransmissionHandler.JsonOk("""
            {
              "jsonrpc": "2.0",
              "id": 1,
              "error": {
                "code": 7,
                "message": "HTTP error from backend service",
                "data": { "error_string": "Couldn't test port: No Response (0)" }
              }
            }
            """));

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);
        TransmissionRpcException ex = await Assert.ThrowsAsync<TransmissionRpcException>(() => client.TestPortAsync("ipv4"));

        Assert.Equal(7, ex.ErrorCode);
        Assert.Equal("Couldn't test port: No Response (0)", ex.ErrorString);
        Assert.Equal(RpcDialect.JsonRpc2, ex.Dialect);
    }

    [Fact]
    public async Task Client_HandlesAddDuplicateAndCoreCommands()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-cmd",
            rpcVersionHeader: "6.0.0",
            responder: (body, _) =>
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                string method = doc.RootElement.GetProperty("method").GetString()!;
                long id = doc.RootElement.GetProperty("id").GetInt64();

                return method switch
                {
                    "torrent_add" => MockTransmissionHandler.JsonOk($$"""
                    {
                      "jsonrpc": "2.0",
                      "id": {{id}},
                      "result": {
                        "torrent_duplicate": { "id": 12, "name": "test.iso", "hash_string": "hash12" }
                      }
                    }
                    """),
                    "free_space" => MockTransmissionHandler.JsonOk($$"""
                    {
                      "jsonrpc": "2.0",
                      "id": {{id}},
                      "result": { "path": "C:\\Downloads", "size_bytes": 50000000000, "total_size": 100000000000 }
                    }
                    """),
                    "torrent_rename_path" => MockTransmissionHandler.JsonOk($$"""
                    {
                      "jsonrpc": "2.0",
                      "id": {{id}},
                      "result": { "id": 12, "path": "old.iso", "name": "new.iso" }
                    }
                    """),
                    _ => MockTransmissionHandler.JsonOk($$"""{ "jsonrpc": "2.0", "id": {{id}}, "result": {} }"""),
                };
            });

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);

        TorrentAddResult added = await client.AddTorrentAsync(new TorrentAddRequest
        {
            Filename = "magnet:?xt=urn:btih:hash12",
            Paused = true,
        });
        Assert.True(added.IsDuplicate);
        Assert.Equal("hash12", added.HashString);

        FreeSpaceResult space = await client.GetFreeSpaceAsync("C:\\Downloads");
        Assert.Equal(50_000_000_000L, space.SizeBytes);

        TorrentRenameResult renamed = await client.RenameTorrentPathAsync(TorrentIds.FromIds([12]), "old.iso", "new.iso");
        Assert.Equal("new.iso", renamed.Name);

        await client.RemoveTorrentsAsync(TorrentIds.FromHashes(["hash12"]), deleteLocalData: true);
        await client.CloseSessionAsync();
    }

    [Fact]
    public async Task Client_ThrowsUnauthorizedImmediately_OnHttp401()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "unused",
            rpcVersionHeader: "6.0.0",
            responder: (_, _) => MockTransmissionHandler.JsonOk("{}"),
            preAuthFilter: _ => new HttpResponseMessage(HttpStatusCode.Unauthorized));

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);
        TransmissionRpcException ex = await Assert.ThrowsAsync<TransmissionRpcException>(() => client.GetSessionAsync());

        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
        Assert.Single(handler.ReceivedRequests);
        Assert.Equal(0, handler.ConflictCount);
    }

    [Fact]
    public async Task Client_RefreshesSessionIdMidSession_WhenTokenExpires()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-1",
            rpcVersionHeader: "6.0.0",
            responder: (body, _) =>
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                long id = doc.RootElement.GetProperty("id").GetInt64();
                return MockTransmissionHandler.JsonOk($$"""
                {
                  "jsonrpc": "2.0",
                  "id": {{id}},
                  "result": { "version": "4.1.0", "download_dir": "/dl" }
                }
                """);
            });

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);
        SessionInfo first = await client.GetSessionAsync();
        Assert.Equal("4.1.0", first.Version);
        Assert.Equal(1, handler.ConflictCount);

        handler.ExpectedSessionId = "token-2";
        SessionInfo second = await client.GetSessionAsync();
        Assert.Equal("4.1.0", second.Version);
        Assert.Equal(2, handler.ConflictCount);

        string? lastSessionHeader = handler.ReceivedRequests[^1]
            .Headers.GetValues(SessionIdHandler.SessionIdHeaderName)
            .FirstOrDefault();
        Assert.Equal("token-2", lastSessionHeader);
    }

    [Fact]
    public async Task Client_PersistsDialectFromProbe_WhenCsrfDisabled()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "unused",
            rpcVersionHeader: null,
            responder: (_, _) => MockTransmissionHandler.JsonOk("{}"),
            preAuthFilter: req =>
            {
                string body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                HttpResponseMessage resp = body == "{}"
                    ? MockTransmissionHandler.JsonOk("{}")
                    : MockTransmissionHandler.JsonOk("""
                    {
                      "jsonrpc": "2.0",
                      "id": 1,
                      "result": { "version": "4.1.0" }
                    }
                    """);
                resp.Headers.Add(SessionIdHandler.RpcVersionHeaderName, "6.0.0");
                return resp;
            });

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);
        SessionInfo session = await client.GetSessionAsync();
        Assert.Equal(RpcDialect.JsonRpc2, client.ActiveDialect);
        Assert.Equal("4.1.0", session.Version);

        await client.GetSessionAsync();
        Assert.Equal(3, handler.ReceivedRequests.Count); // 1 probe + 2 session_get calls (no re-probe)
    }

    [Fact]
    public async Task Client_MatchesOutOfOrderBatchResponseById_AndPropagatesBatchErrors()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-batch",
            rpcVersionHeader: "6.0.0",
            responder: (body, _) =>
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                long id0 = doc.RootElement[0].GetProperty("id").GetInt64();
                long id1 = doc.RootElement[1].GetProperty("id").GetInt64();

                // Return stats (id1) BEFORE torrents (id0)
                return MockTransmissionHandler.JsonOk($$"""
                [
                  {
                    "jsonrpc": "2.0",
                    "id": {{id1}},
                    "result": { "active_torrent_count": 2, "torrent_count": 3, "download_speed": 500, "upload_speed": 100 }
                  },
                  {
                    "jsonrpc": "2.0",
                    "id": {{id0}},
                    "result": {
                      "torrents": [
                        ["id", "hash_string", "name", "status"],
                        [5, "batchhash", "arch.iso", 6]
                      ]
                    }
                  }
                ]
                """);
            });

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);
        TorrentBatchPollResult batch = await client.PollSummaryAndStatsAsync();
        Assert.Equal(2, batch.Stats.ActiveTorrentCount);
        Assert.Equal("batchhash", batch.Torrents.Torrents[0].HashString);

        MockTransmissionHandler errorHandler = new(
            expectedSessionId: "token-batch-err",
            rpcVersionHeader: "6.0.0",
            responder: (body, _) =>
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                long id0 = doc.RootElement[0].GetProperty("id").GetInt64();
                long id1 = doc.RootElement[1].GetProperty("id").GetInt64();
                return MockTransmissionHandler.JsonOk($$"""
                [
                  { "jsonrpc": "2.0", "id": {{id0}}, "result": { "torrents": [] } },
                  {
                    "jsonrpc": "2.0",
                    "id": {{id1}},
                    "error": { "code": -32603, "message": "Internal error", "data": { "error_string": "session_stats failed" } }
                  }
                ]
                """);
            });

        using TransmissionRpcClient errClient = new(new TransmissionRpcOptions(), errorHandler);
        TransmissionRpcException ex = await Assert.ThrowsAsync<TransmissionRpcException>(() => errClient.PollSummaryAndStatsAsync());
        Assert.Equal(-32603, ex.ErrorCode);
        Assert.Equal("session_stats failed", ex.ErrorString);
    }

    [Fact]
    public async Task Client_LegacyDialect_SupportsBatchFallback_Add_FreeSpace_PortTest_SetSession_AndErrors()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-leg",
            rpcVersionHeader: null,
            responder: (body, _) =>
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                string method = doc.RootElement.GetProperty("method").GetString()!;
                JsonElement args = doc.RootElement.TryGetProperty("arguments", out JsonElement a) ? a : default;

                return method switch
                {
                    "torrent-get" => MockTransmissionHandler.JsonOk("""
                    {
                      "result": "success",
                      "arguments": {
                        "torrents": [
                          ["id", "hashString", "name", "status"],
                          [3, "leghash", "debian.iso", 4]
                        ],
                        "removed": [1]
                      }
                    }
                    """),
                    "session-stats" => MockTransmissionHandler.JsonOk("""
                    {
                      "result": "success",
                      "arguments": {
                        "activeTorrentCount": 1,
                        "pausedTorrentCount": 0,
                        "torrentCount": 1,
                        "downloadSpeed": 2048,
                        "uploadSpeed": 512,
                        "current-stats": { "uploadedBytes": 10, "downloadedBytes": 20, "filesAdded": 1, "secondsActive": 5, "sessionCount": 1 },
                        "cumulative-stats": { "uploadedBytes": 100, "downloadedBytes": 200, "filesAdded": 2, "secondsActive": 50, "sessionCount": 2 }
                      }
                    }
                    """),
                    "torrent-add" => AssertLegacyAddAndRespond(args),
                    "free-space" => MockTransmissionHandler.JsonOk("""
                    {
                      "result": "success",
                      "arguments": { "path": "/downloads", "size-bytes": 9999, "total_size": 20000 }
                    }
                    """),
                    "port-test" => AssertLegacyPortTestAndRespond(args),
                    "session-set" => AssertLegacySessionSetAndRespond(args),
                    "torrent-remove" => AssertLegacyRemoveAndRespond(args),
                    "session-close" => MockTransmissionHandler.JsonOk("""{ "result": "invalid argument" }"""),
                    _ => throw new InvalidOperationException($"Unexpected legacy method: {method}"),
                };
            });

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);

        TorrentBatchPollResult poll = await client.PollSummaryAndStatsAsync(TorrentIds.RecentlyActive);
        Assert.Equal(RpcDialect.Legacy, client.ActiveDialect);
        Assert.Equal("leghash", poll.Torrents.Torrents[0].HashString);
        Assert.Equal([1], poll.Torrents.RemovedIds);
        Assert.Equal(2048, poll.Stats.DownloadSpeed);
        Assert.Equal(200, poll.Stats.CumulativeStats.DownloadedBytes);

        TorrentAddResult added = await client.AddTorrentAsync(new TorrentAddRequest
        {
            Filename = "magnet:?xt=urn:btih:leghash",
            DownloadDir = "/downloads",
            FilesWanted = [0],
            FilesUnwanted = [1],
            PriorityHigh = [0],
        });
        Assert.False(added.IsDuplicate);
        Assert.Equal("leghash", added.HashString);

        FreeSpaceResult space = await client.GetFreeSpaceAsync("/downloads");
        Assert.Equal(9999, space.SizeBytes);
        Assert.Equal(20000, space.TotalSize);

        PortTestResult port = await client.TestPortAsync("ipv4");
        Assert.True(port.PortIsOpen);
        Assert.Null(port.IpProtocol);

        await client.SetSessionAsync(new Dictionary<string, JsonNode?>
        {
            ["idle_seeding_limit"] = JsonValue.Create(30),
        });

        await client.RemoveTorrentsAsync(TorrentIds.FromIds([3]), deleteLocalData: true);

        TransmissionRpcException legacyErr = await Assert.ThrowsAsync<TransmissionRpcException>(() => client.CloseSessionAsync());
        Assert.Equal(RpcDialect.Legacy, legacyErr.Dialect);
        Assert.Equal("invalid argument", legacyErr.Message);

        static HttpResponseMessage AssertLegacyAddAndRespond(JsonElement args)
        {
            Assert.Equal("/downloads", args.GetProperty("download-dir").GetString());
            Assert.Equal(0, args.GetProperty("files-wanted")[0].GetInt32());
            Assert.Equal(1, args.GetProperty("files-unwanted")[0].GetInt32());
            Assert.Equal(0, args.GetProperty("priority-high")[0].GetInt32());
            return MockTransmissionHandler.JsonOk("""
            {
              "result": "success",
              "arguments": {
                "torrent-added": { "id": 3, "name": "debian.iso", "hashString": "leghash" }
              }
            }
            """);
        }

        static HttpResponseMessage AssertLegacyPortTestAndRespond(JsonElement args)
        {
            Assert.Equal(JsonValueKind.Undefined, args.ValueKind);
            return MockTransmissionHandler.JsonOk("""
            {
              "result": "success",
              "arguments": { "port-is-open": true }
            }
            """);
        }

        static HttpResponseMessage AssertLegacySessionSetAndRespond(JsonElement args)
        {
            Assert.Equal(30, args.GetProperty("idle-seeding-limit").GetInt32());
            return MockTransmissionHandler.JsonOk("""{ "result": "success" }""");
        }

        static HttpResponseMessage AssertLegacyRemoveAndRespond(JsonElement args)
        {
            Assert.True(args.GetProperty("delete-local-data").GetBoolean());
            return MockTransmissionHandler.JsonOk("""{ "result": "success" }""");
        }
    }

    [Fact]
    public async Task Client_GetTorrentsObjectsFormat_And_RenameValidation()
    {
        MockTransmissionHandler handler = new(
            expectedSessionId: "token-obj",
            rpcVersionHeader: "6.0.0",
            responder: (body, _) =>
            {
                using JsonDocument doc = JsonDocument.Parse(body);
                JsonElement p = doc.RootElement.GetProperty("params");
                Assert.False(p.TryGetProperty("format", out JsonElement _));

                long id = doc.RootElement.GetProperty("id").GetInt64();
                return MockTransmissionHandler.JsonOk($$"""
                {
                  "jsonrpc": "2.0",
                  "id": {{id}},
                  "result": {
                    "torrents": [
                      { "id": 1, "hash_string": "objhash", "name": "ubuntu.iso", "status": 6 }
                    ]
                  }
                }
                """);
            });

        using TransmissionRpcClient client = new(new TransmissionRpcOptions(), handler);
        TorrentGetResult result = await client.GetTorrentsAsync(useTableFormat: false);
        Assert.Single(result.Torrents);
        Assert.Equal("objhash", result.Torrents[0].HashString);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.RenameTorrentPathAsync(TorrentIds.All, "a", "b"));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            client.RenameTorrentPathAsync(TorrentIds.FromIds([1, 2]), "a", "b"));
    }
}
