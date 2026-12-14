using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class GeminiOwnerSettingsEndpoints
{
    public static WebApplication MapGeminiOwnerSettingsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/settings/gemini/status", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            IGeminiApiKeyStore keyStore,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeOwnerAsync(
                httpContext,
                dbContext,
                userSecurityService,
                cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var status = await keyStore.GetStatusAsync(cancellationToken);
            return Results.Ok(status);
        });

        app.MapPost("/api/settings/gemini/key", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            IGeminiApiKeyStore keyStore,
            GeminiApiKeyRequest request,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeOwnerAsync(
                httpContext,
                dbContext,
                userSecurityService,
                cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var apiKey = request.ApiKey?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                return Results.BadRequest(new
                {
                    Code = "gemini-key-required",
                    Message = "مفتاح Gemini API مطلوب."
                });
            }

            try
            {
                await keyStore.SaveAsync(apiKey, cancellationToken);
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "gemini_api_key",
                    EntityId = "gemini-owner-secret",
                    Action = "update",
                    ActorUserName = auth.UserName,
                    CorrelationId = Guid.NewGuid().ToString("N"),
                    Reason = "Gemini API key configuration updated.",
                    BeforeJson = null,
                    AfterJson = "{\"configured\":true}"
                });

                return Results.Ok(new GeminiApiKeyStatus(true));
            }
            catch (ArgumentException)
            {
                return Results.BadRequest(new
                {
                    Code = "invalid-gemini-key",
                    Message = "مفتاح Gemini API غير صالح."
                });
            }
        });

        app.MapDelete("/api/settings/gemini/key", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            IGeminiApiKeyStore keyStore,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeOwnerAsync(
                httpContext,
                dbContext,
                userSecurityService,
                cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            await keyStore.DeleteAsync(cancellationToken);
            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "gemini_api_key",
                EntityId = "gemini-owner-secret",
                Action = "delete",
                ActorUserName = auth.UserName,
                CorrelationId = Guid.NewGuid().ToString("N"),
                Reason = "Gemini API key configuration deleted.",
                BeforeJson = null,
                AfterJson = "{\"configured\":false}"
            });

            return Results.Ok(new GeminiApiKeyStatus(false));
        });

        app.MapPost("/api/settings/gemini/test", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            IGeminiApiKeyStore keyStore,
            CustomerPiecePageAnalysisService analysisService,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeOwnerAsync(
                httpContext,
                dbContext,
                userSecurityService,
                cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            if (!(await keyStore.GetStatusAsync(cancellationToken)).IsConfigured)
            {
                return Results.Json(
                    new
                    {
                        Code = "GEMINI_API_KEY_REQUIRED",
                        Message = "GEMINI_API_KEY_REQUIRED"
                    },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            try
            {
                await analysisService.TestConnectionAsync(cancellationToken);
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "gemini_api_key",
                    EntityId = "gemini-owner-secret",
                    Action = "test",
                    ActorUserName = auth.UserName,
                    CorrelationId = Guid.NewGuid().ToString("N"),
                    Reason = "Gemini API connection test completed.",
                    BeforeJson = null,
                    AfterJson = "{\"configured\":true,\"testSucceeded\":true}"
                });

                return Results.Ok(new
                {
                    Code = "gemini-test-success",
                    Message = "تم اختبار الاتصال بنجاح.",
                    Configured = true
                });
            }
            catch (PiecePageAnalysisProviderException error)
            {
                var statusCode = error.Code switch
                {
                    "provider-quota" => StatusCodes.Status429TooManyRequests,
                    "provider-model-unavailable" => StatusCodes.Status404NotFound,
                    "provider-payload-invalid" or
                    "provider-schema-unsupported" => StatusCodes.Status400BadRequest,
                    "provider-timeout" => StatusCodes.Status504GatewayTimeout,
                    _ => StatusCodes.Status502BadGateway
                };

                return Results.Json(
                    new
                    {
                        Code = error.Code,
                        Message = error.Message,
                        ProviderStatusCode = error.ProviderStatusCode
                    },
                    statusCode: statusCode);
            }
        });

        return app;
    }

    private static async Task<(bool IsAuthorized, string UserName)> AuthorizeOwnerAsync(
        HttpContext httpContext,
        YasinWorkshopDbContext dbContext,
        UserSecurityService userSecurityService,
        CancellationToken cancellationToken)
    {
        _ = dbContext;
        return await userSecurityService.AuthorizeAsync(
            httpContext,
            "settings",
            true,
            cancellationToken);
    }

    public sealed record GeminiApiKeyRequest
    {
        public string? ApiKey { get; init; }
    }
}
