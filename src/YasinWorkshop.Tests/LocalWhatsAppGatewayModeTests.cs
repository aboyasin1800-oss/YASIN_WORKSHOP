using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class LocalWhatsAppGatewayModeTests
{
    [Fact]
    public void EmbeddedMode_UsesLoopbackAndStartsEmbeddedProcess()
    {
        var options = new LocalWhatsAppGatewayOptions
        {
            Enabled = true,
            Mode = "Embedded",
            BaseUrl = "http://127.0.0.1:5201"
        };

        Assert.Equal(LocalWhatsAppGatewayMode.Embedded, options.ResolveMode());
        Assert.True(options.ShouldStartEmbeddedProcess);
        Assert.True(options.ShouldUseMessageTransport);
        Assert.Equal("127.0.0.1", options.ResolveBaseUri().Host);
    }

    [Fact]
    public void ExternalMode_UsesPrivateDockerNameWithoutStartingEmbeddedProcess()
    {
        var options = new LocalWhatsAppGatewayOptions
        {
            Enabled = true,
            Mode = "External",
            BaseUrl = "http://whatsapp-gateway:5201",
            PrivateHostNames = ["whatsapp-gateway"]
        };

        Assert.Equal(LocalWhatsAppGatewayMode.External, options.ResolveMode());
        Assert.False(options.ShouldStartEmbeddedProcess);
        Assert.True(options.ShouldUseMessageTransport);
        Assert.Equal("whatsapp-gateway", options.ResolveBaseUri().Host);
    }

    [Fact]
    public void ExternalMode_UsesPrivateIpv4WithoutStartingEmbeddedProcess()
    {
        var options = new LocalWhatsAppGatewayOptions
        {
            Enabled = true,
            Mode = "External",
            BaseUrl = "http://10.10.0.8:5201"
        };

        Assert.False(options.ShouldStartEmbeddedProcess);
        Assert.Equal("10.10.0.8", options.ResolveBaseUri().Host);
    }

    [Theory]
    [InlineData("https://gateway.example.com:5201")]
    [InlineData("http://8.8.8.8:5201")]
    public void ExternalMode_RejectsPublicBaseUrl(string baseUrl)
    {
        var options = new LocalWhatsAppGatewayOptions
        {
            Enabled = true,
            Mode = "External",
            BaseUrl = baseUrl,
            PrivateHostNames = ["whatsapp-gateway"]
        };

        Assert.Throws<InvalidOperationException>(() => options.ResolveBaseUri());
    }

    [Fact]
    public void DisabledMode_HasNoEmbeddedProcessOrMessageTransport()
    {
        var options = new LocalWhatsAppGatewayOptions
        {
            Enabled = true,
            Mode = "Disabled",
            BaseUrl = "http://127.0.0.1:5201"
        };

        Assert.Equal(LocalWhatsAppGatewayMode.Disabled, options.ResolveMode());
        Assert.False(options.ShouldStartEmbeddedProcess);
        Assert.False(options.ShouldUseMessageTransport);
    }

    [Fact]
    public void UnknownMode_IsRejected()
    {
        var options = new LocalWhatsAppGatewayOptions
        {
            Mode = "Unknown"
        };

        Assert.Throws<InvalidOperationException>(() => options.ResolveMode());
    }
}
