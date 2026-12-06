using WinRelay.Rpc;
using WinRelay.Rpc.Protocol;
using Xunit;

namespace WinRelay.Rpc.Tests;

public sealed class RpcNameMapperAndDialectTests
{
    [Theory]
    [InlineData("6.0.0", RpcDialect.JsonRpc2)]
    [InlineData("6.0.0-alpha.1", RpcDialect.JsonRpc2)]
    [InlineData("6.1.2", RpcDialect.JsonRpc2)]
    [InlineData("7.0.0", RpcDialect.JsonRpc2)]
    [InlineData("10.0.0", RpcDialect.JsonRpc2)]
    [InlineData("5.4.0", RpcDialect.Legacy)]
    [InlineData("5.9.9", RpcDialect.Legacy)]
    [InlineData("+6.0.0", RpcDialect.Legacy)]
    [InlineData("invalid", RpcDialect.Legacy)]
    [InlineData(null, RpcDialect.Legacy)]
    [InlineData("", RpcDialect.Legacy)]
    public void DetectDialectFromHeader_ClassifiesSemverCorrectly(string? header, RpcDialect expected)
    {
        Assert.Equal(expected, RpcNameMapper.DetectDialectFromHeader(header));
    }

    [Fact]
    public void MapMethodAndKeys_TranslatesLegacyProperly()
    {
        Assert.Equal("torrent_get", RpcNameMapper.MapMethodName("torrent_get", RpcDialect.JsonRpc2));
        Assert.Equal("torrent-get", RpcNameMapper.MapMethodName("torrent_get", RpcDialect.Legacy));
        Assert.Equal("delete-local-data", RpcNameMapper.MapParameterKey("delete_local_data", RpcDialect.Legacy));
        Assert.Equal("hashString", RpcNameMapper.MapTorrentField("hash_string", RpcDialect.Legacy));
        Assert.Equal("percentDone", RpcNameMapper.MapTorrentField("percent_done", RpcDialect.Legacy));
        Assert.Equal("file-count", RpcNameMapper.MapTorrentField("file_count", RpcDialect.Legacy));
        Assert.Equal("primary-mime-type", RpcNameMapper.MapTorrentField("primary_mime_type", RpcDialect.Legacy));
    }

    [Theory]
    [InlineData("idle_seeding_limit", "idle-seeding-limit")]
    [InlineData("idle_seeding_limit_enabled", "idle-seeding-limit-enabled")]
    [InlineData("anti_brute_force_enabled", "anti-brute-force-enabled")]
    [InlineData("default_trackers", "default-trackers")]
    [InlineData("script_torrent_done_enabled", "script-torrent-done-enabled")]
    [InlineData("cache_size_mib", "cache-size-mb")]
    [InlineData("seed_ratio_limit", "seedRatioLimit")]
    public void MapParameterKey_TranslatesLegacySessionAndTorrentKeys(string canonical, string expectedLegacy)
    {
        Assert.Equal(expectedLegacy, RpcNameMapper.MapParameterKey(canonical, RpcDialect.Legacy));
        Assert.Equal(canonical, RpcNameMapper.MapParameterKey(canonical, RpcDialect.JsonRpc2));
    }

    [Theory]
    [InlineData("hashString", "hash_string")]
    [InlineData("percentDone", "percent_done")]
    [InlineData("delete-local-data", "delete_local_data")]
    [InlineData("rpc-version-semver", "rpc_version_semver")]
    [InlineData("already_snake", "already_snake")]
    [InlineData("isUTP", "is_utp")]
    [InlineData("fromLpd", "from_lpd")]
    [InlineData("XMLHttp", "xml_http")]
    public void NormalizeToSnakeCase_HandlesAllWireConventions(string input, string expected)
    {
        Assert.Equal(expected, RpcNameMapper.NormalizeToSnakeCase(input));
    }
}
