using System.Net;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class GeminiOwnerSettingsTests
{
    [Fact]
    public async Task ApiKeyStore_SaveReplaceDeleteAndStatusKeepKeyProtected()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            $"yasin-workshop-gemini-{Guid.NewGuid():N}");
        var keysDirectory = Path.Combine(root, "keys");
        var secretDirectory = Path.Combine(root, "secrets");
        Directory.CreateDirectory(root);

        try
        {
            var dataProtectionProvider = DataProtectionProvider.Create(
                new DirectoryInfo(keysDirectory));
            var store = new GeminiApiKeyStore(
                dataProtectionProvider,
                secretDirectory);

            Assert.False((await store.GetStatusAsync()).IsConfigured);
            Assert.Null(await store.GetAsync());

            await store.SaveAsync("AIza-original-owner-key");
            Assert.True((await store.GetStatusAsync()).IsConfigured);
            Assert.Equal("AIza-original-owner-key", await store.GetAsync());

            var secretFile = Directory
                .GetFiles(secretDirectory, "gemini-api-key.protected")
                .Single();
            var storedBytes = await File.ReadAllTextAsync(secretFile);
            Assert.DoesNotContain("AIza-original-owner-key", storedBytes);

            await store.SaveAsync("AIza-replaced-owner-key");
            Assert.Equal("AIza-replaced-owner-key", await store.GetAsync());

            await store.DeleteAsync();
            Assert.False((await store.GetStatusAsync()).IsConfigured);
            Assert.Null(await store.GetAsync());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public async Task OwnerAuthorization_AllowsYasinAndRejectsNormalUser()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var security = new UserSecurityService(dbContext);

        var owner = await security.CreateUserAsync(new CreateUserRequest
        {
            UserName = "yasin",
            DisplayName = "Yasin",
            Password = "StrongPass!123",
            IsActive = true
        });
        var normal = await security.CreateUserAsync(new CreateUserRequest
        {
            UserName = "employee",
            DisplayName = "Employee",
            Password = "StrongPass!123",
            IsActive = true
        });

        var ownerContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "yasin"),
                new Claim(ClaimTypes.NameIdentifier, owner.User!.Id.ToString())
            }, "Test"))
        };
        var normalContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[]
            {
                new Claim(ClaimTypes.Name, "employee"),
                new Claim(ClaimTypes.NameIdentifier, normal.User!.Id.ToString())
            }, "Test"))
        };

        var ownerResult = await security.AuthorizeAsync(
            ownerContext,
            "settings",
            ownerOnly: true);
        var normalResult = await security.AuthorizeAsync(
            normalContext,
            "settings",
            ownerOnly: true);

        Assert.True(ownerResult.IsAuthorized);
        Assert.False(normalResult.IsAuthorized);
    }

    [Fact]
    public async Task GeminiProvider_UsesStoredKeyInsteadOfEnvironmentFallback()
    {
        var keyStore = new MemoryGeminiApiKeyStore("AIza-stored-owner-key");
        var handler = new GeminiTestHttpMessageHandler();
        var httpClientFactory = new GeminiTestHttpClientFactory(handler);
        var options = Options.Create(new GeminiPieceAnalysisOptions
        {
            Model = "gemini-test-model",
            BaseUrl = "https://api.test"
        });
        var provider = new GeminiPiecePageImageProvider(
            httpClientFactory,
            options,
            keyStore);

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("fake-image"));
        var result = await provider.AnalyzeAsync(
            stream,
            "image/jpeg",
            CancellationToken.None);

        Assert.Single(result.Rows);
        Assert.Equal("stored-name", result.Rows[0].Name);
        Assert.Equal("21", result.Rows[0].PageNumber);
        Assert.Equal("AIza-stored-owner-key", handler.LastApiKeyHeader);
        Assert.DoesNotContain("GEMINI_API_KEY", handler.LastApiKeyHeader ?? string.Empty);
    }

    [Fact]
    public async Task GeminiProvider_InvalidKeyResponseIsClassifiedExplicitly()
    {
        var keyStore = new MemoryGeminiApiKeyStore("AIza-invalid-owner-key");
        var handler = new GeminiTestHttpMessageHandler(
            HttpStatusCode.Unauthorized,
            "{\"error\":{\"message\":\"API key not valid. Please pass a valid API key.\",\"status\":\"UNAUTHENTICATED\"}}");
        var httpClientFactory = new GeminiTestHttpClientFactory(handler);
        var options = Options.Create(new GeminiPieceAnalysisOptions
        {
            Model = "gemini-test-model",
            BaseUrl = "https://api.test"
        });
        var provider = new GeminiPiecePageImageProvider(
            httpClientFactory,
            options,
            keyStore);

        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes("fake-image"));
        var exception = await Assert.ThrowsAsync<PiecePageAnalysisProviderException>(
            () => provider.AnalyzeAsync(
                stream,
                "image/jpeg",
                CancellationToken.None));

        Assert.Equal("provider-invalid-key", exception.Code);
        Assert.Equal("مفتاح Gemini غير صالح أو غير مخول.", exception.Message);
        Assert.DoesNotContain("AIza-invalid-owner-key", exception.Message);
    }

    [Fact]
    public async Task GeminiProvider_TestConnectionAndAnalyzeUseSameModelAndKey()
    {
        var keyStore = new MemoryGeminiApiKeyStore("AIza-stored-owner-key");
        var handler = new GeminiTestHttpMessageHandler();
        var httpClientFactory = new GeminiTestHttpClientFactory(handler);
        var options = Options.Create(new GeminiPieceAnalysisOptions
        {
            Model = "gemini-test-model",
            BaseUrl = "https://api.test"
        });
        var provider = new GeminiPiecePageImageProvider(
            httpClientFactory,
            options,
            keyStore);

        await provider.TestConnectionAsync(CancellationToken.None);
        Assert.Equal("AIza-stored-owner-key", handler.LastApiKeyHeader);
        Assert.Contains("/gemini-test-model:generateContent", handler.LastRequestUri?.AbsoluteUri ?? string.Empty);

        await using var stream = new MemoryStream(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 });
        var result = await provider.AnalyzeAsync(
            stream,
            "image/jpeg",
            CancellationToken.None);

        Assert.Single(result.Rows);
        Assert.Equal("AIza-stored-owner-key", handler.LastApiKeyHeader);
        Assert.Contains("/gemini-test-model:generateContent", handler.LastRequestUri?.AbsoluteUri ?? string.Empty);
        Assert.Contains("inline_data", handler.LastRequestBody ?? string.Empty);
        Assert.Contains("mime_type", handler.LastRequestBody ?? string.Empty);
        Assert.Contains("image/jpeg", handler.LastRequestBody ?? string.Empty);
        Assert.DoesNotContain("inlineData", handler.LastRequestBody ?? string.Empty);
        Assert.DoesNotContain("AIza-stored-owner-key", handler.LastRequestBody ?? string.Empty);
    }

    [Fact]
    public async Task GeminiProvider_TestConnectionWithoutStoredKeyReturnsClearState()
    {
        var keyStore = new MemoryGeminiApiKeyStore(null);
        var handler = new GeminiTestHttpMessageHandler();
        var httpClientFactory = new GeminiTestHttpClientFactory(handler);
        var options = Options.Create(new GeminiPieceAnalysisOptions
        {
            Model = "gemini-test-model",
            BaseUrl = "https://api.test"
        });
        var provider = new GeminiPiecePageImageProvider(
            httpClientFactory,
            options,
            keyStore);

        var exception = await Assert.ThrowsAsync<PiecePageAnalysisProviderException>(
            () => provider.TestConnectionAsync(CancellationToken.None));

        Assert.Equal("GEMINI_API_KEY_REQUIRED", exception.Code);
        Assert.Equal("GEMINI_API_KEY_REQUIRED", exception.Message);
    }

    private sealed class MemoryGeminiApiKeyStore : IGeminiApiKeyStore
    {
        private string? _apiKey;

        public MemoryGeminiApiKeyStore(string? apiKey)
        {
            _apiKey = apiKey;
        }

        public Task<GeminiApiKeyStatus> GetStatusAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new GeminiApiKeyStatus(
                !string.IsNullOrWhiteSpace(_apiKey)));
        }

        public Task<string?> GetAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_apiKey);
        }

        public Task SaveAsync(string apiKey, CancellationToken cancellationToken = default)
        {
            _apiKey = apiKey;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(CancellationToken cancellationToken = default)
        {
            _apiKey = null;
            return Task.CompletedTask;
        }
    }

    private sealed class GeminiTestHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public GeminiTestHttpClientFactory(HttpMessageHandler handler)
        {
            _handler = handler;
        }

        public HttpClient CreateClient(string name)
        {
            return new HttpClient(_handler, disposeHandler: false);
        }
    }

    private sealed class GeminiTestHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly string? _body;

        public GeminiTestHttpMessageHandler(
            HttpStatusCode statusCode = HttpStatusCode.OK,
            string? body = null)
        {
            _statusCode = statusCode;
            _body = body;
        }

        public string? LastApiKeyHeader { get; private set; }
        public Uri? LastRequestUri { get; private set; }
        public string? LastRequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastApiKeyHeader = request.Headers.TryGetValues("x-goog-api-key", out var values)
                ? values.FirstOrDefault()
                : null;
            LastRequestUri = request.RequestUri;
            if (request.Content is not null)
            {
                LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            var body = _body;
            if (string.IsNullOrWhiteSpace(body) &&
                request.Method == HttpMethod.Get &&
                (request.RequestUri?.AbsolutePath.EndsWith("/v1beta/models", StringComparison.OrdinalIgnoreCase) == true))
            {
                body = """
                {
                  "models": [
                    {
                      "name": "models/gemini-test-model",
                      "supportedGenerationMethods": ["generateContent"]
                    }
                  ]
                }
                """;
            }

            body ??= """
            {
              "candidates": [
                {
                  "content": {
                    "parts": [
                      {
                        "text": "{\"rows\":[{\"rowOrder\":1,\"name\":\"stored-name\",\"pageNumber\":\"21\",\"status\":\"clear\"}]}"
                      }
                    ]
                  }
                }
              ]
            }
            """;

            return new HttpResponseMessage(_statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            };
        }
    }
}
