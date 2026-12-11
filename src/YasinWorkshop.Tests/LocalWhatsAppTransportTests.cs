using System.Net;
using System.Net.Http;
using System.Text;
using Microsoft.Extensions.Configuration;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

[CollectionDefinition("Local WhatsApp", DisableParallelization = true)]
public sealed class LocalWhatsAppCollection
{
}

[Collection("Local WhatsApp")]
public sealed class LocalWhatsAppTransportTests
{
    [Theory]
    [InlineData(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.test\"}", true, false, false, "wamid.test")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "{\"code\":\"NOT_CONNECTED\",\"outcome\":\"Failed\",\"retryable\":true}", false, true, false, null)]
    [InlineData(HttpStatusCode.Conflict, "{\"code\":\"BUSY\",\"outcome\":\"Failed\",\"retryable\":true}", false, true, false, null)]
    [InlineData(HttpStatusCode.BadGateway, "{\"code\":\"SEND_UNCONFIRMED\",\"outcome\":\"Failed\",\"retryable\":false}", false, false, true, null)]
    [InlineData(HttpStatusCode.OK, "{\"outcome\":\"Sent\"}", false, false, true, null)]
    [InlineData(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"\"}", false, false, true, null)]
    public async Task MapsGatewayOutcomesSafely(
        HttpStatusCode statusCode,
        string json,
        bool isSuccess,
        bool isRetryable,
        bool isUnconfirmed,
        string? providerReference)
    {
        using var fixture = new GatewayFixture(statusCode, json);
        var transport = new LocalWhatsAppTransport(fixture.Client);
        var result = await transport.SendAsync(new MessageTransportRequest
        {
            TemplateCode = "customer_daily_summary",
            RecipientType = "Customer",
            RecipientReference = Guid.Parse("11111111-1111-1111-1111-111111111111").ToString("D"),
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "customer-daily-fixture"
        });

        Assert.Equal(1, fixture.StatusCallCount);
        Assert.Equal(1, fixture.StatusCallCount);
        Assert.Equal(1, fixture.SendCallCount);
        Assert.Equal(isSuccess, result.IsSuccess);
        Assert.Equal(isRetryable, result.IsRetryable);
        Assert.Equal(isUnconfirmed, result.IsUnconfirmed);
        Assert.Equal(providerReference, result.ProviderReference);
        if (statusCode == HttpStatusCode.BadGateway)
        {
            Assert.Equal("SEND_UNCONFIRMED", result.ErrorMessage);
        }
    }

    [Fact]
    public async Task SentResultPreservesProviderReferenceExactly()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.official.serialized\"}");
        var transport = new LocalWhatsAppTransport(fixture.Client);

        var result = await transport.SendAsync(new MessageTransportRequest
        {
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "correlation-must-not-be-provider-id"
        });

        Assert.True(result.IsSuccess);
        Assert.Equal("wamid.official.serialized", result.ProviderReference);
        Assert.NotEqual("correlation-must-not-be-provider-id", result.ProviderReference);
    }

    [Fact]
    public async Task TransportPostsCustomerMessageIdToGateway()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.customer-id\"}");
        var transport = new LocalWhatsAppTransport(fixture.Client);

        var result = await transport.SendAsync(new MessageTransportRequest
        {
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "customer-correlation-fixture",
            CustomerMessageId = "customer-piece-batch-11111111-1111-1111-1111-111111111111-customer_piece_batch_recorded"
        });

        Assert.True(result.IsSuccess);
        Assert.Contains("\"customerMessageId\":", fixture.LastSendJson);
        using var body = System.Text.Json.JsonDocument.Parse(fixture.LastSendJson!);
        Assert.Equal(System.Text.Json.JsonValueKind.Number, body.RootElement.GetProperty("customerMessageId").ValueKind);
        Assert.DoesNotContain("customer-piece-batch-11111111-1111-1111-1111-111111111111-customer_piece_batch_recorded", fixture.LastSendJson);
    }

    [Fact]
    public async Task SendUnconfirmedDoesNotBlockConnectedReadiness()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.ready\"}");
        fixture.SetStatusPayload("{\"state\":\"Connected\",\"linked\":true,\"readyToSend\":true,\"gatewayAvailable\":true,\"ownerActionRequired\":false,\"currentNumber\":\"967777123456\",\"lastError\":\"SEND_UNCONFIRMED\"}");

        var status = await fixture.Client.StatusAsync(CancellationToken.None);

        Assert.True(status.ReadyToSend);
        Assert.True(status.Linked);
        Assert.Equal("Connected", status.State);
        Assert.Equal("SEND_UNCONFIRMED", status.LastError);
    }

    [Fact]
    public async Task RealConnectionFailureBlocksReadiness()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.ready\"}");
        fixture.SetStatusPayload("{\"state\":\"Connected\",\"linked\":true,\"readyToSend\":true,\"gatewayAvailable\":true,\"ownerActionRequired\":false,\"currentNumber\":\"967777123456\",\"lastError\":\"CONNECTION_LOST\"}");

        var status = await fixture.Client.StatusAsync(CancellationToken.None);

        Assert.False(status.ReadyToSend);
    }

    [Fact]
    public async Task StatusSnapshotAvoidsRepeatedGatewayStatusCalls()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.snapshot\"}");

        var first = await fixture.Client.StatusAsync(CancellationToken.None);
        var second = await fixture.Client.StatusAsync(CancellationToken.None);

        Assert.True(first.ReadyToSend);
        Assert.True(second.ReadyToSend);
        Assert.Equal(1, fixture.StatusCallCount);
    }

    [Fact]
    public async Task ReadyFixtureStatusIsParsedWithoutSend()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.test\"}");
        var status = await fixture.Client.StatusAsync(CancellationToken.None);

        Assert.True(status.ReadyToSend);
        Assert.True(status.Linked);
        Assert.Equal("Connected", status.State);
        Assert.Equal(1, fixture.StatusCallCount);
        Assert.Equal(0, fixture.SendCallCount);
    }

    [Theory]
    [InlineData("Disconnected")]
    [InlineData("Reconnecting")]
    public async Task DisconnectedOrReconnectingSessionPreflightWaitsBeforePost(string state)
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.test\"}", readyToSend: false);
        fixture.SetStatusPayload($"{{\"state\":\"{state}\",\"linked\":true,\"readyToSend\":false,\"gatewayAvailable\":true,\"ownerActionRequired\":false}}");
        var transport = new LocalWhatsAppTransport(fixture.Client);

        var result = await transport.PreflightAsync(new MessageTransportRequest
        {
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "session-offline-fixture"
        });

        Assert.Equal(MessageTransportPreflightOutcome.Waiting, result.Outcome);
        Assert.False(result.IsReady);
        Assert.Equal("LOCAL_GATEWAY_NOT_READY", result.ErrorMessage);
        Assert.Equal(0, fixture.SendCallCount);
    }

    [Fact]
    public async Task NotReadySessionBlocksPostBeforeGatewaySend()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.test\"}", readyToSend: false);
        var transport = new LocalWhatsAppTransport(fixture.Client);

        var preflight = await transport.PreflightAsync(new MessageTransportRequest
        {
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "not-ready-fixture"
        });

        var result = await transport.SendAsync(new MessageTransportRequest
        {
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "not-ready-fixture"
        });

        Assert.Equal(MessageTransportPreflightOutcome.Waiting, preflight.Outcome);
        Assert.True(result.IsWaitingForConnectivity);
        Assert.False(result.IsSuccess);
        Assert.False(result.IsRetryable);
        Assert.Equal("LOCAL_GATEWAY_NOT_READY", result.ErrorMessage);
        Assert.Equal(0, fixture.SendCallCount);
    }

    [Fact]
    public async Task InactiveLocalProviderBlocksPostBeforeSessionCheck()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.OK, "{\"outcome\":\"Sent\",\"providerMessageId\":\"wamid.test\"}", activeProvider: "None");
        var transport = new LocalWhatsAppTransport(fixture.Client);

        var result = await transport.SendAsync(new MessageTransportRequest
        {
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "inactive-provider-fixture"
        });

        Assert.False(result.IsSuccess);
        Assert.False(result.IsRetryable);
        Assert.Equal("LOCAL_WHATSAPP_NOT_ACTIVE", result.ErrorMessage);
        Assert.Equal(0, fixture.SendCallCount);
    }

    [Fact]
    public async Task TransportExceptionIsUnconfirmedRatherThanRetryable()
    {
        using var fixture = new GatewayFixture(HttpStatusCode.InternalServerError, "", throwRequestException: true);
        var transport = new LocalWhatsAppTransport(fixture.Client);

        var result = await transport.SendAsync(new MessageTransportRequest
        {
            Destination = "967777123456",
            RenderedContent = "fixture only",
            CorrelationId = "transport-exception-fixture"
        });

        Assert.False(result.IsSuccess);
        Assert.True(result.IsUnconfirmed);
        Assert.False(result.IsRetryable);
    }

    private sealed class GatewayFixture : IDisposable
    {
        private readonly string _previousLocalAppData;
        private readonly string _previousLinuxToken;
        private readonly string _directory;

        public LocalWhatsAppGatewayClient Client { get; }
        public int SendCallCount => _handler.SendCallCount;
        public string? LastSendJson => _handler.LastSendJson;
        public int StatusCallCount => _handler.StatusCallCount;
        private readonly StubHandler _handler;

        public GatewayFixture(HttpStatusCode statusCode, string json, bool throwRequestException = false, bool readyToSend = true, string activeProvider = "Local")
        {
            _previousLocalAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA") ?? string.Empty;
            _previousLinuxToken = Environment.GetEnvironmentVariable("YASIN_WORKSHOP_LOCAL_WHATSAPP_GATEWAY_TOKEN") ?? string.Empty;
            _directory = Path.Combine(Path.GetTempPath(), "yasin-workshop-gateway-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(_directory, "YASIN_WORKSHOP", "LocalWhatsAppGateway"));
            File.WriteAllText(
                Path.Combine(_directory, "YASIN_WORKSHOP", "LocalWhatsAppGateway", "gateway-token"),
                new string('a', 64));
            Environment.SetEnvironmentVariable("LOCALAPPDATA", _directory);

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Messaging:LocalWhatsApp:BaseUrl"] = "http://127.0.0.1:5201",
                    ["Messaging:LocalWhatsApp:TimeoutSeconds"] = "30",
                    ["Messaging:LocalWhatsApp:Enabled"] = "true",
                    ["Messaging:ActiveWhatsAppProvider"] = activeProvider
                })
                .Build();

            var handler = new StubHandler(statusCode, json, throwRequestException, readyToSend);
            _handler = handler;
            var httpClient = new HttpClient(handler);
            var factory = new StubHttpClientFactory(httpClient);
            Client = new LocalWhatsAppGatewayClient(factory, configuration);
        }

        public void SetStatusPayload(string statusPayload)
        {
            _handler.StatusPayload = statusPayload;
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", string.IsNullOrEmpty(_previousLocalAppData) ? null : _previousLocalAppData);
            Environment.SetEnvironmentVariable("YASIN_WORKSHOP_LOCAL_WHATSAPP_GATEWAY_TOKEN", string.IsNullOrEmpty(_previousLinuxToken) ? null : _previousLinuxToken);
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, true);
            }
        }

        private sealed class StubHandler : HttpMessageHandler
        {
            private readonly HttpStatusCode _statusCode;
            private readonly string _json;
            private readonly bool _throwRequestException;
            private readonly bool _readyToSend;

            public string? StatusPayload { get; set; }
            public string? LastSendJson { get; private set; }
            public int SendCallCount { get; private set; }
            public int StatusCallCount { get; private set; }

            public StubHandler(HttpStatusCode statusCode, string json, bool throwRequestException, bool readyToSend)
            {
                _statusCode = statusCode;
                _json = json;
                _throwRequestException = throwRequestException;
                _readyToSend = readyToSend;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (request.RequestUri?.AbsolutePath == "/session/status")
                {
                    StatusCallCount += 1;
                    var statusJson = StatusPayload
                        ?? $"{{\"state\":\"Connected\",\"linked\":true,\"readyToSend\":{(_readyToSend ? "true" : "false")},\"gatewayAvailable\":true,\"ownerActionRequired\":false}}";
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(statusJson, Encoding.UTF8, "application/json")
                    };
                }

                if (request.RequestUri?.AbsolutePath == "/messages/send")
                {
                    SendCallCount += 1;
                    if (request.Content is not null)
                    {
                        LastSendJson = await request.Content.ReadAsStringAsync(cancellationToken);
                    }
                }

                if (_throwRequestException)
                {
                    throw new HttpRequestException("fixture transport exception");
                }

                return new HttpResponseMessage(_statusCode)
                {
                    Content = new StringContent(_json, Encoding.UTF8, "application/json")
                };
            }
        }

        private sealed class StubHttpClientFactory : IHttpClientFactory
        {
            private readonly HttpClient _client;

            public StubHttpClientFactory(HttpClient client)
            {
                _client = client;
            }

            public HttpClient CreateClient(string name)
            {
                return _client;
            }
        }
    }
}
