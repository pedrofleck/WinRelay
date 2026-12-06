using WinRelay.Core;
using WinRelay.Rpc;
using Xunit;

namespace WinRelay.Rpc.Tests;

public sealed class SmokeTests
{
    [Fact]
    public void StarterSolution_ReferencesAreWired()
    {
        Assert.Equal("6.0.0", RpcLibraryInfo.JsonRpc2MinSemver);
        Assert.Equal("127.0.0.1", CoreLibraryInfo.DefaultLoopbackHost);
    }
}
