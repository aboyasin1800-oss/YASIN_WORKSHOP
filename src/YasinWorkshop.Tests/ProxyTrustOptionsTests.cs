using YasinWorkshop.Api.Database;

namespace YasinWorkshop.Tests;

public sealed class ProxyTrustOptionsTests
{
    [Fact]
    public void PrivateProxyAndNetwork_AreAccepted()
    {
        var options = new ProxyTrustOptions
        {
            KnownProxies = ["127.0.0.1", "172.18.0.4"],
            KnownNetworks = ["127.0.0.0/8", "172.18.0.0/16", "192.168.50.0/24"]
        };

        Assert.Equal(2, options.ResolveKnownProxies().Count);
        Assert.Equal(3, options.ResolveKnownNetworks().Count);
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("0.0.0.0")]
    public void PublicProxy_IsRejected(string proxy)
    {
        var options = new ProxyTrustOptions { KnownProxies = [proxy] };

        Assert.Throws<InvalidOperationException>(() => options.ResolveKnownProxies());
    }

    [Theory]
    [InlineData("0.0.0.0/0")]
    [InlineData("8.8.8.0/24")]
    public void PublicOrWildcardNetwork_IsRejected(string network)
    {
        var options = new ProxyTrustOptions { KnownNetworks = [network] };

        Assert.Throws<InvalidOperationException>(() => options.ResolveKnownNetworks());
    }
}
