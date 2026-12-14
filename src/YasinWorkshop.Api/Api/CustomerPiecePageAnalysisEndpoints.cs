using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class CustomerPiecePageAnalysisEndpoints
{
    public static WebApplication MapCustomerPiecePageAnalysisEndpoints(this WebApplication app)
    {
        app.MapPost("/api/customers/{customerId:guid}/piece-batches/analyze-page", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            CustomerPiecePageAnalysisService analysisService,
            Guid customerId,
            IFormFile file,
            CancellationToken cancellationToken) =>
        {
            var auth = await userSecurityService.AuthorizeAsync(
                httpContext,
                "customers",
                false,
                cancellationToken);

            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var customerExists = await dbContext.Customers.AnyAsync(
                customer => customer.Id == customerId && !customer.IsArchived,
                cancellationToken);

            if (!customerExists)
            {
                return Results.NotFound(new
                {
                    Code = "customer-not-found",
                    Message = "العميل غير موجود."
                });
            }

            if (file.Length == 0)
            {
                return Results.BadRequest(new
                {
                    Code = "invalid-image",
                    Message = "الصورة غير صحيحة أو فارغة."
                });
            }

            if (file.Length > 10 * 1024 * 1024)
            {
                return Results.BadRequest(new
                {
                    Code = "image-too-large",
                    Message = "حجم الصورة يتجاوز الحد المسموح للتحليل."
                });
            }

            await using var imageStream = new MemoryStream();
            await file.CopyToAsync(imageStream, cancellationToken);
            imageStream.Position = 0;

            var imageBytes = imageStream.ToArray();
            var mimeType = CustomerPiecePageAnalysisService.DetectSupportedMimeType(imageBytes);
            if (mimeType is null)
            {
                return Results.BadRequest(new
                {
                    Code = "unsupported-image",
                    Message = "يدعم التحليل صور JPEG أو PNG أو WebP فقط."
                });
            }

            try
            {
                var result = await analysisService.AnalyzeAsync(
                    imageStream,
                    mimeType,
                    cancellationToken);

                return Results.Ok(new
                {
                    rows = result.Rows.Select(row => new
                    {
                        rowOrder = row.RowOrder,
                        name = row.Name,
                        pageNumber = row.PageNumber,
                        status = row.Status
                    })
                });
            }
            catch (PiecePageAnalysisValidationException error)
            {
                return Results.BadRequest(new
                {
                    Code = error.Code,
                    Message = error.Message
                });
            }
            catch (PiecePageAnalysisProviderException error) when (
                error.Code == "GEMINI_API_KEY_REQUIRED")
            {
                return Results.Json(
                    new
                    {
                        Code = "GEMINI_API_KEY_REQUIRED",
                        Message = "GEMINI_API_KEY_REQUIRED"
                    },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Results.StatusCode(StatusCodes.Status499ClientClosedRequest);
            }
            catch (PiecePageAnalysisProviderException error) when (
                error.Code == "provider-invalid-key")
            {
                return Results.Json(
                    new
                    {
                        Code = error.Code,
                        Message = error.Message,
                        ProviderStatusCode = error.ProviderStatusCode
                    },
                    statusCode: StatusCodes.Status502BadGateway);
            }
            catch (PiecePageAnalysisProviderException error) when (
                error.Code == "provider-timeout")
            {
                return Results.Json(
                    new
                    {
                        Code = error.Code,
                        Message = error.Message,
                        ProviderStatusCode = error.ProviderStatusCode
                    },
                    statusCode: StatusCodes.Status504GatewayTimeout);
            }
            catch (PiecePageAnalysisProviderException error)
            {
                var statusCode = error.Code switch
                {
                    "provider-quota" => StatusCodes.Status429TooManyRequests,
                    "provider-model-unavailable" => StatusCodes.Status404NotFound,
                    "provider-payload-invalid" or
                    "provider-schema-unsupported" => StatusCodes.Status400BadRequest,
                    "provider-network" => StatusCodes.Status502BadGateway,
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
        }).DisableAntiforgery();

        return app;
    }
}
