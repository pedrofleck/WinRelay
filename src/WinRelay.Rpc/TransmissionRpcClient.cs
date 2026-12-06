using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using WinRelay.Rpc.Models;
using WinRelay.Rpc.Protocol;

namespace WinRelay.Rpc;

/// <summary>
/// Default HTTP implementation of <see cref="ITransmissionRpcClient"/>.
/// Automatically negotiates Transmission 4.1+ JSON-RPC 2.0 vs. legacy 3.x / 4.0.x dialects
/// using the <c>X-Transmission-Rpc-Version</c> header returned on the initial HTTP 409 handshake.
/// </summary>
public sealed class TransmissionRpcClient : ITransmissionRpcClient
{
    private readonly TransmissionRpcOptions _options;
    private readonly SessionIdHandler _sessionHandler;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _negotiateLock = new(1, 1);
    private long _nextRequestId;
    private bool _disposed;

    /// <inheritdoc />
    public RpcDialect ActiveDialect => _sessionHandler.DetectedDialect;

    /// <summary>
    /// Initializes a new instance of the <see cref="TransmissionRpcClient"/> class.
    /// </summary>
    /// <param name="options">Connection and protocol options.</param>
    /// <param name="innerHandler">Optional inner HTTP handler (primarily for unit tests).</param>
    public TransmissionRpcClient(TransmissionRpcOptions options, HttpMessageHandler? innerHandler = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _sessionHandler = new SessionIdHandler(options, innerHandler);
        _httpClient = new HttpClient(_sessionHandler, disposeHandler: true)
        {
            Timeout = options.Timeout,
        };
    }

    /// <inheritdoc />
    public async Task<SessionInfo> GetSessionAsync(CancellationToken cancellationToken = default)
    {
        using JsonDocument doc = await CallAsync("session_get", null, cancellationToken).ConfigureAwait(false);
        return ParseSessionInfo(doc.RootElement);
    }

    /// <inheritdoc />
    public async Task SetSessionAsync(
        IReadOnlyDictionary<string, JsonNode?> canonicalSettings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(canonicalSettings);
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new();
        foreach (KeyValuePair<string, JsonNode?> kv in canonicalSettings)
        {
            args[RpcNameMapper.MapParameterKey(kv.Key, dialect)] = kv.Value?.DeepClone();
        }

        using JsonDocument _ = await CallWithDialectAsync("session_set", args, dialect, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<SessionStats> GetSessionStatsAsync(CancellationToken cancellationToken = default)
    {
        using JsonDocument doc = await CallAsync("session_stats", null, cancellationToken).ConfigureAwait(false);
        return ParseSessionStats(doc.RootElement);
    }

    /// <inheritdoc />
    public async Task CloseSessionAsync(CancellationToken cancellationToken = default)
    {
        using JsonDocument _ = await CallAsync("session_close", null, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TorrentGetResult> GetTorrentsAsync(
        TorrentIds? ids = null,
        IReadOnlyList<string>? canonicalFields = null,
        bool useTableFormat = true,
        CancellationToken cancellationToken = default)
    {
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = BuildTorrentGetArgs(ids ?? TorrentIds.All, canonicalFields ?? TorrentFieldSets.Summary, useTableFormat, dialect);
        using JsonDocument doc = await CallWithDialectAsync("torrent_get", args, dialect, cancellationToken).ConfigureAwait(false);
        return TorrentTableParser.ParseTorrentGetResult(doc.RootElement);
    }

    /// <inheritdoc />
    public async Task<TorrentBatchPollResult> PollSummaryAndStatsAsync(
        TorrentIds? ids = null,
        CancellationToken cancellationToken = default)
    {
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        TorrentIds targetIds = ids ?? TorrentIds.All;

        if (dialect != RpcDialect.JsonRpc2)
        {
            TorrentGetResult legacyTorrents = await GetTorrentsAsync(targetIds, TorrentFieldSets.Summary, useTableFormat: true, cancellationToken).ConfigureAwait(false);
            SessionStats legacyStats = await GetSessionStatsAsync(cancellationToken).ConfigureAwait(false);
            return new TorrentBatchPollResult(legacyTorrents, legacyStats);
        }

        long idTorrents = Interlocked.Increment(ref _nextRequestId);
        long idStats = Interlocked.Increment(ref _nextRequestId);

        JsonObject reqTorrents = BuildJsonRpc2Envelope(
            "torrent_get",
            BuildTorrentGetArgs(targetIds, TorrentFieldSets.Summary, useTableFormat: true, RpcDialect.JsonRpc2),
            idTorrents);
        JsonObject reqStats = BuildJsonRpc2Envelope("session_stats", null, idStats);

        JsonArray batchPayload = [reqTorrents, reqStats];
        using HttpResponseMessage response = await PostJsonAsync(batchPayload.ToJsonString(), cancellationToken).ConfigureAwait(false);
        string body = await ReadBodyOrThrowAsync(response, RpcDialect.JsonRpc2, cancellationToken).ConfigureAwait(false);

        using JsonDocument doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new TransmissionRpcException("Expected JSON-RPC 2.0 batch array response.", RpcDialect.JsonRpc2);
        }

        TorrentGetResult? torrentsResult = null;
        SessionStats? statsResult = null;

        foreach (JsonElement item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                throw new TransmissionRpcException("Expected JSON object item in JSON-RPC 2.0 batch response.", RpcDialect.JsonRpc2);
            }

            long respId = item.TryGetProperty("id", out JsonElement idElem) && idElem.TryGetInt64(out long parsed)
                ? parsed
                : -1;

            JsonElement resultElem = UnwrapJsonRpc2Response(item);
            if (respId == idTorrents)
            {
                torrentsResult = TorrentTableParser.ParseTorrentGetResult(resultElem);
            }
            else if (respId == idStats)
            {
                statsResult = ParseSessionStats(resultElem);
            }
        }

        if (torrentsResult is null || statsResult is null)
        {
            throw new TransmissionRpcException("Incomplete JSON-RPC 2.0 batch response.", RpcDialect.JsonRpc2);
        }

        return new TorrentBatchPollResult(torrentsResult, statsResult);
    }

    /// <inheritdoc />
    public async Task<TorrentAddResult> AddTorrentAsync(
        TorrentAddRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Filename) && string.IsNullOrWhiteSpace(request.MetainfoBase64))
        {
            throw new ArgumentException("Either Filename or MetainfoBase64 must be specified.", nameof(request));
        }

        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new();

        void AddIfNotNull(string canonicalKey, JsonNode? value)
        {
            if (value is not null)
            {
                args[RpcNameMapper.MapParameterKey(canonicalKey, dialect)] = value;
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Filename))
        {
            AddIfNotNull("filename", JsonValue.Create(request.Filename));
        }

        if (!string.IsNullOrWhiteSpace(request.MetainfoBase64))
        {
            AddIfNotNull("metainfo", JsonValue.Create(request.MetainfoBase64));
        }

        if (!string.IsNullOrWhiteSpace(request.DownloadDir))
        {
            AddIfNotNull("download_dir", JsonValue.Create(request.DownloadDir));
        }

        if (request.Paused.HasValue)
        {
            AddIfNotNull("paused", JsonValue.Create(request.Paused.Value));
        }

        if (!string.IsNullOrWhiteSpace(request.Cookies))
        {
            AddIfNotNull("cookies", JsonValue.Create(request.Cookies));
        }

        if (request.Labels is { Count: > 0 })
        {
            JsonArray arr = new();
            foreach (string label in request.Labels)
            {
                arr.Add(label);
            }

            AddIfNotNull("labels", arr);
        }

        AddIntArrayIfPresent(args, "files_wanted", request.FilesWanted, dialect);
        AddIntArrayIfPresent(args, "files_unwanted", request.FilesUnwanted, dialect);
        AddIntArrayIfPresent(args, "priority_high", request.PriorityHigh, dialect);
        AddIntArrayIfPresent(args, "priority_normal", request.PriorityNormal, dialect);
        AddIntArrayIfPresent(args, "priority_low", request.PriorityLow, dialect);

        using JsonDocument doc = await CallWithDialectAsync("torrent_add", args, dialect, cancellationToken).ConfigureAwait(false);
        JsonElement root = doc.RootElement;

        bool isDuplicate = false;
        if (!TryGetNormalizedProperty(root, "torrent_added", out JsonElement infoElem))
        {
            if (TryGetNormalizedProperty(root, "torrent_duplicate", out infoElem))
            {
                isDuplicate = true;
            }
            else
            {
                throw new TransmissionRpcException("torrent_add response did not contain torrent_added or torrent_duplicate.", dialect);
            }
        }

        return new TorrentAddResult(
            Id: ReadInt32Normalized(infoElem, "id"),
            Name: ReadStringNormalized(infoElem, "name"),
            HashString: ReadStringNormalized(infoElem, "hash_string"),
            IsDuplicate: isDuplicate);
    }

    /// <inheritdoc />
    public async Task SetTorrentAsync(
        TorrentIds ids,
        IReadOnlyDictionary<string, JsonNode?> canonicalProperties,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentNullException.ThrowIfNull(canonicalProperties);
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new();
        ApplyTorrentIds(args, ids, dialect);

        foreach (KeyValuePair<string, JsonNode?> kv in canonicalProperties)
        {
            args[RpcNameMapper.MapParameterKey(kv.Key, dialect)] = kv.Value?.DeepClone();
        }

        using JsonDocument _ = await CallWithDialectAsync("torrent_set", args, dialect, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task StartTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) =>
        SendTorrentActionAsync("torrent_start", ids, cancellationToken);

    /// <inheritdoc />
    public Task StartTorrentsNowAsync(TorrentIds ids, CancellationToken cancellationToken = default) =>
        SendTorrentActionAsync("torrent_start_now", ids, cancellationToken);

    /// <inheritdoc />
    public Task StopTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) =>
        SendTorrentActionAsync("torrent_stop", ids, cancellationToken);

    /// <inheritdoc />
    public Task VerifyTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) =>
        SendTorrentActionAsync("torrent_verify", ids, cancellationToken);

    /// <inheritdoc />
    public Task ReannounceTorrentsAsync(TorrentIds ids, CancellationToken cancellationToken = default) =>
        SendTorrentActionAsync("torrent_reannounce", ids, cancellationToken);

    /// <inheritdoc />
    public async Task RemoveTorrentsAsync(
        TorrentIds ids,
        bool deleteLocalData = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new();
        ApplyTorrentIds(args, ids, dialect);
        args[RpcNameMapper.MapParameterKey("delete_local_data", dialect)] = deleteLocalData;

        using JsonDocument _ = await CallWithDialectAsync("torrent_remove", args, dialect, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task SetTorrentLocationAsync(
        TorrentIds ids,
        string location,
        bool move = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        ArgumentException.ThrowIfNullOrWhiteSpace(location);

        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new();
        ApplyTorrentIds(args, ids, dialect);
        args["location"] = location;
        args["move"] = move;

        using JsonDocument _ = await CallWithDialectAsync("torrent_set_location", args, dialect, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<TorrentRenameResult> RenameTorrentPathAsync(
        TorrentIds singleTorrent,
        string path,
        string newName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(singleTorrent);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(newName);

        bool isSingleTarget = !singleTorrent.IsAll &&
            !singleTorrent.IsRecentlyActive &&
            ((singleTorrent.NumericIds?.Count == 1 && singleTorrent.HashStrings is null) ||
             (singleTorrent.HashStrings?.Count == 1 && singleTorrent.NumericIds is null));
        if (!isSingleTarget)
        {
            throw new ArgumentException("torrent_rename_path requires exactly one torrent ID or hash.", nameof(singleTorrent));
        }

        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new();
        ApplyTorrentIds(args, singleTorrent, dialect);
        args["path"] = path;
        args["name"] = newName;

        using JsonDocument doc = await CallWithDialectAsync("torrent_rename_path", args, dialect, cancellationToken).ConfigureAwait(false);
        return new TorrentRenameResult(
            Id: ReadInt32Normalized(doc.RootElement, "id"),
            Path: ReadStringNormalized(doc.RootElement, "path"),
            Name: ReadStringNormalized(doc.RootElement, "name"));
    }

    /// <inheritdoc />
    public async Task<FreeSpaceResult> GetFreeSpaceAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new()
        {
            ["path"] = path,
        };

        using JsonDocument doc = await CallWithDialectAsync("free_space", args, dialect, cancellationToken).ConfigureAwait(false);
        return new FreeSpaceResult(
            Path: ReadStringNormalized(doc.RootElement, "path"),
            SizeBytes: ReadInt64Normalized(doc.RootElement, "size_bytes"),
            TotalSize: ReadInt64Normalized(doc.RootElement, "total_size"));
    }

    /// <inheritdoc />
    public async Task<PortTestResult> TestPortAsync(string? ipProtocol = null, CancellationToken cancellationToken = default)
    {
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject? args = null;
        if (!string.IsNullOrWhiteSpace(ipProtocol) && dialect == RpcDialect.JsonRpc2)
        {
            args = new JsonObject
            {
                ["ip_protocol"] = ipProtocol,
            };
        }

        using JsonDocument doc = await CallWithDialectAsync("port_test", args, dialect, cancellationToken).ConfigureAwait(false);
        string? returnedProtocol = TryGetNormalizedProperty(doc.RootElement, "ip_protocol", out JsonElement protoElem) &&
            protoElem.ValueKind == JsonValueKind.String
            ? protoElem.GetString()
            : null;

        return new PortTestResult(
            PortIsOpen: ReadBoolNormalized(doc.RootElement, "port_is_open"),
            IpProtocol: returnedProtocol);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _httpClient.Dispose();
        _negotiateLock.Dispose();
    }

    private async Task SendTorrentActionAsync(string canonicalMethod, TorrentIds ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(ids);
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        JsonObject args = new();
        ApplyTorrentIds(args, ids, dialect);

        using JsonDocument _ = await CallWithDialectAsync(canonicalMethod, args, dialect, cancellationToken).ConfigureAwait(false);
    }

    private async Task<JsonDocument> CallAsync(
        string canonicalMethod,
        JsonObject? wireArgs,
        CancellationToken cancellationToken)
    {
        RpcDialect dialect = await EnsureDialectNegotiatedAsync(cancellationToken).ConfigureAwait(false);
        return await CallWithDialectAsync(canonicalMethod, wireArgs, dialect, cancellationToken).ConfigureAwait(false);
    }

    private async Task<RpcDialect> EnsureDialectNegotiatedAsync(CancellationToken cancellationToken)
    {
        if (_sessionHandler.DetectedDialect != RpcDialect.Auto)
        {
            return _sessionHandler.DetectedDialect;
        }

        await _negotiateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sessionHandler.DetectedDialect != RpcDialect.Auto)
            {
                return _sessionHandler.DetectedDialect;
            }

            // Issue a lightweight probe without a session token to trigger Transmission's HTTP 409
            // CSRF response, which carries both X-Transmission-Session-Id and (on 4.1+)
            // X-Transmission-Rpc-Version: 6.0.0.
            using HttpRequestMessage probe = new(HttpMethod.Post, _options.Endpoint)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
            probe.Options.Set(SessionIdHandler.ProbeOnlyOptionKey, true);

            using HttpResponseMessage response = await _httpClient.SendAsync(probe, cancellationToken).ConfigureAwait(false);
            if (_sessionHandler.DetectedDialect != RpcDialect.Auto)
            {
                return _sessionHandler.DetectedDialect;
            }

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                throw new TransmissionRpcException(
                    "Transmission RPC HTTP 409 response did not include X-Transmission-Session-Id.",
                    _options.PreferredDialect,
                    statusCode: HttpStatusCode.Conflict);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new TransmissionRpcException(
                    $"Transmission RPC HTTP {(int)response.StatusCode} ({response.StatusCode}).",
                    _options.PreferredDialect,
                    statusCode: response.StatusCode);
            }

            // If a reverse proxy or daemon did not require CSRF (2xx instead of 409),
            // inspect X-Transmission-Rpc-Version (falling back to Legacy when absent) and persist it.
            string? ver = response.Headers.TryGetValues(SessionIdHandler.RpcVersionHeaderName, out IEnumerable<string>? vals)
                ? vals.FirstOrDefault()
                : null;
            RpcDialect detected = RpcNameMapper.DetectDialectFromHeader(ver);
            _sessionHandler.SetDetectedDialect(detected, ver);
            return detected;
        }
        finally
        {
            _negotiateLock.Release();
        }
    }

    private async Task<JsonDocument> CallWithDialectAsync(
        string canonicalMethod,
        JsonObject? wireArgs,
        RpcDialect dialect,
        CancellationToken cancellationToken)
    {
        long reqId = Interlocked.Increment(ref _nextRequestId);
        JsonObject envelope = dialect == RpcDialect.JsonRpc2
            ? BuildJsonRpc2Envelope(canonicalMethod, wireArgs, reqId)
            : BuildLegacyEnvelope(canonicalMethod, wireArgs, reqId);

        using HttpResponseMessage response = await PostJsonAsync(envelope.ToJsonString(), cancellationToken).ConfigureAwait(false);
        string body = await ReadBodyOrThrowAsync(response, dialect, cancellationToken).ConfigureAwait(false);

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement payload = dialect == RpcDialect.JsonRpc2
            ? UnwrapJsonRpc2Response(doc.RootElement)
            : UnwrapLegacyResponse(doc.RootElement);

        return JsonDocument.Parse(payload.GetRawText());
    }

    private async Task<HttpResponseMessage> PostJsonAsync(string jsonBody, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Post, _options.Endpoint)
        {
            Content = new StringContent(jsonBody, Encoding.UTF8, "application/json"),
        };

        return await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadBodyOrThrowAsync(
        HttpResponseMessage response,
        RpcDialect dialect,
        CancellationToken cancellationToken)
    {
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new TransmissionRpcException(
                $"Transmission RPC HTTP {(int)response.StatusCode} ({response.StatusCode}).",
                dialect,
                statusCode: response.StatusCode);
        }

        return string.IsNullOrWhiteSpace(body) ? "{}" : body;
    }

    private static JsonObject BuildJsonRpc2Envelope(string canonicalMethod, JsonObject? paramsObj, long id)
    {
        JsonObject obj = new()
        {
            ["jsonrpc"] = "2.0",
            ["method"] = canonicalMethod,
            ["id"] = id,
        };

        if (paramsObj is not null && paramsObj.Count > 0)
        {
            obj["params"] = paramsObj;
        }

        return obj;
    }

    private static JsonObject BuildLegacyEnvelope(string canonicalMethod, JsonObject? argumentsObj, long id)
    {
        JsonObject obj = new()
        {
            ["method"] = RpcNameMapper.MapMethodName(canonicalMethod, RpcDialect.Legacy),
            ["tag"] = id,
        };

        if (argumentsObj is not null && argumentsObj.Count > 0)
        {
            obj["arguments"] = argumentsObj;
        }

        return obj;
    }

    private static JsonElement UnwrapJsonRpc2Response(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new TransmissionRpcException("Expected JSON object response from Transmission RPC.", RpcDialect.JsonRpc2);
        }

        if (root.TryGetProperty("error", out JsonElement errorElem) && errorElem.ValueKind == JsonValueKind.Object)
        {
            int? code = errorElem.TryGetProperty("code", out JsonElement c) && c.TryGetInt32(out int parsedCode)
                ? parsedCode
                : null;
            string message = errorElem.TryGetProperty("message", out JsonElement m) && m.ValueKind == JsonValueKind.String
                ? (m.GetString() ?? "Transmission JSON-RPC 2.0 error")
                : "Transmission JSON-RPC 2.0 error";
            string? errorString = errorElem.TryGetProperty("data", out JsonElement d) &&
                d.ValueKind == JsonValueKind.Object &&
                d.TryGetProperty("error_string", out JsonElement es) &&
                es.ValueKind == JsonValueKind.String
                ? es.GetString()
                : null;

            throw new TransmissionRpcException(message, RpcDialect.JsonRpc2, code, errorString);
        }

        if (root.TryGetProperty("result", out JsonElement resultElem) && resultElem.ValueKind == JsonValueKind.Object)
        {
            return resultElem;
        }

        using JsonDocument empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    private static JsonElement UnwrapLegacyResponse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new TransmissionRpcException("Expected JSON object response from Transmission RPC.", RpcDialect.Legacy);
        }

        string status = root.TryGetProperty("result", out JsonElement resultElem) && resultElem.ValueKind == JsonValueKind.String
            ? (resultElem.GetString() ?? string.Empty)
            : string.Empty;

        if (!string.Equals(status, "success", StringComparison.OrdinalIgnoreCase))
        {
            throw new TransmissionRpcException(
                string.IsNullOrEmpty(status) ? "Transmission legacy RPC error." : status,
                RpcDialect.Legacy);
        }

        if (root.TryGetProperty("arguments", out JsonElement argsElem) && argsElem.ValueKind == JsonValueKind.Object)
        {
            return argsElem;
        }

        using JsonDocument empty = JsonDocument.Parse("{}");
        return empty.RootElement.Clone();
    }

    private static JsonObject BuildTorrentGetArgs(
        TorrentIds ids,
        IReadOnlyList<string> canonicalFields,
        bool useTableFormat,
        RpcDialect dialect)
    {
        JsonObject args = new();
        ApplyTorrentIds(args, ids, dialect);

        JsonArray fieldsArr = new();
        foreach (string field in canonicalFields)
        {
            fieldsArr.Add(RpcNameMapper.MapTorrentField(field, dialect));
        }

        args["fields"] = fieldsArr;
        if (useTableFormat)
        {
            args["format"] = "table";
        }

        return args;
    }

    private static void ApplyTorrentIds(JsonObject args, TorrentIds ids, RpcDialect dialect)
    {
        if (ids.IsAll)
        {
            return;
        }

        if (ids.IsRecentlyActive)
        {
            args["ids"] = dialect == RpcDialect.Legacy ? "recently-active" : "recently_active";
            return;
        }

        JsonArray arr = new();
        if (ids.NumericIds is not null)
        {
            foreach (int id in ids.NumericIds)
            {
                arr.Add(id);
            }
        }
        else if (ids.HashStrings is not null)
        {
            foreach (string hash in ids.HashStrings)
            {
                arr.Add(hash);
            }
        }

        args["ids"] = arr;
    }

    private static void AddIntArrayIfPresent(
        JsonObject args,
        string canonicalKey,
        IReadOnlyList<int>? values,
        RpcDialect dialect)
    {
        if (values is not { Count: > 0 })
        {
            return;
        }

        JsonArray arr = new();
        foreach (int v in values)
        {
            arr.Add(v);
        }

        args[RpcNameMapper.MapParameterKey(canonicalKey, dialect)] = arr;
    }

    private static SessionInfo ParseSessionInfo(JsonElement root) =>
        new(
            Version: ReadStringNormalized(root, "version"),
            RpcVersion: ReadInt32Normalized(root, "rpc_version"),
            RpcVersionMinimum: ReadInt32Normalized(root, "rpc_version_minimum"),
            RpcVersionSemver: ReadStringNormalized(root, "rpc_version_semver"),
            DownloadDir: ReadStringNormalized(root, "download_dir"),
            AltSpeedEnabled: ReadBoolNormalized(root, "alt_speed_enabled"),
            AltSpeedDown: ReadInt64Normalized(root, "alt_speed_down"),
            AltSpeedUp: ReadInt64Normalized(root, "alt_speed_up"),
            SpeedLimitDownEnabled: ReadBoolNormalized(root, "speed_limit_down_enabled"),
            SpeedLimitDown: ReadInt64Normalized(root, "speed_limit_down"),
            SpeedLimitUpEnabled: ReadBoolNormalized(root, "speed_limit_up_enabled"),
            SpeedLimitUp: ReadInt64Normalized(root, "speed_limit_up"),
            PeerPort: ReadInt32Normalized(root, "peer_port"));

    private static SessionStats ParseSessionStats(JsonElement root)
    {
        SessionMetrics current = TryGetNormalizedProperty(root, "current_stats", out JsonElement curElem)
            ? ParseSessionMetrics(curElem)
            : new SessionMetrics(0, 0, 0, 0, 0);

        SessionMetrics cumulative = TryGetNormalizedProperty(root, "cumulative_stats", out JsonElement cumElem)
            ? ParseSessionMetrics(cumElem)
            : new SessionMetrics(0, 0, 0, 0, 0);

        return new SessionStats(
            ActiveTorrentCount: ReadInt32Normalized(root, "active_torrent_count"),
            PausedTorrentCount: ReadInt32Normalized(root, "paused_torrent_count"),
            TorrentCount: ReadInt32Normalized(root, "torrent_count"),
            DownloadSpeed: ReadInt64Normalized(root, "download_speed"),
            UploadSpeed: ReadInt64Normalized(root, "upload_speed"),
            CurrentStats: current,
            CumulativeStats: cumulative);
    }

    private static SessionMetrics ParseSessionMetrics(JsonElement root) =>
        new(
            UploadedBytes: ReadInt64Normalized(root, "uploaded_bytes"),
            DownloadedBytes: ReadInt64Normalized(root, "downloaded_bytes"),
            FilesAdded: ReadInt64Normalized(root, "files_added"),
            SecondsActive: ReadInt64Normalized(root, "seconds_active"),
            SessionCount: ReadInt64Normalized(root, "session_count"));

    private static bool TryGetNormalizedProperty(JsonElement obj, string canonicalKey, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(canonicalKey, out value))
            {
                return true;
            }

            foreach (JsonProperty prop in obj.EnumerateObject())
            {
                if (string.Equals(RpcNameMapper.NormalizeToSnakeCase(prop.Name), canonicalKey, StringComparison.Ordinal))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static int ReadInt32Normalized(JsonElement obj, string key) =>
        TryGetNormalizedProperty(obj, key, out JsonElement e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out int v)
            ? v
            : 0;

    private static long ReadInt64Normalized(JsonElement obj, string key) =>
        TryGetNormalizedProperty(obj, key, out JsonElement e) && e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out long v)
            ? v
            : 0L;

    private static bool ReadBoolNormalized(JsonElement obj, string key) =>
        TryGetNormalizedProperty(obj, key, out JsonElement e) && e.ValueKind == JsonValueKind.True;

    private static string ReadStringNormalized(JsonElement obj, string key) =>
        TryGetNormalizedProperty(obj, key, out JsonElement e) && e.ValueKind == JsonValueKind.String
            ? (e.GetString() ?? string.Empty)
            : string.Empty;
}
