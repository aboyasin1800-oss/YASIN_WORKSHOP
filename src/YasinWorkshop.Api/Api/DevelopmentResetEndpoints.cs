using Microsoft.AspNetCore.Mvc;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class DevelopmentResetEndpoints
{
    public static WebApplication MapDevelopmentResetEndpoints(this WebApplication app)
    {
        app.MapGet("/api/development/reset-operational-data/preview", async (
            HttpContext httpContext,
            [FromServices] YasinWorkshopDbContext dbContext,
            [FromServices] UserSecurityService userSecurityService,
            [FromServices] DevelopmentOperationalDataResetEngine resetEngine,
            CancellationToken cancellationToken) =>
        {
            var auth = await OperationalFoundationEndpoints.AuthorizeAsync(
                httpContext,
                dbContext,
                userSecurityService,
                "development.operational_reset",
                cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var preview = await resetEngine.PreviewAsync(cancellationToken: cancellationToken);
            if (!preview.IsAllowed)
            {
                return Results.BadRequest(new
                {
                    preview.Message,
                    preview.DatabaseName,
                    preview.ServerName,
                    preview.IsAllowed
                });
            }

            return Results.Ok(preview);
        });

        app.MapPost("/api/development/reset-operational-data", async (
            HttpContext httpContext,
            [FromServices] YasinWorkshopDbContext dbContext,
            [FromServices] UserSecurityService userSecurityService,
            [FromServices] DevelopmentOperationalDataResetEngine resetEngine,
            DevelopmentOperationalResetRequest request,
            CancellationToken cancellationToken) =>
        {
            var auth = await OperationalFoundationEndpoints.AuthorizeAsync(
                httpContext,
                dbContext,
                userSecurityService,
                "development.operational_reset",
                cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await resetEngine.ExecuteAsync(request, cancellationToken: cancellationToken);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new
                {
                    result.Message,
                    result.DatabaseName,
                    result.DeletedRows,
                    result.WasDryRun,
                    result.ConfirmationToken,
                    result.IsSuccess
                });
            }

            return Results.Ok(result);
        });

        return app;
    }
}
