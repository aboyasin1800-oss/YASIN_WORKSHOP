using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class MessagingOperationalEndpoints
{
    public static WebApplication MapMessagingOperationalEndpoints(this WebApplication app)
    {
        app.MapPost("/api/messages/outbox/queue", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            EnqueueMessageRequest request,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.queue", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var headerKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
            var queueRequest = request with
            {
                IdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                    ? headerKey?.Trim() ?? string.Empty
                    : request.IdempotencyKey.Trim()
            };

            var result = await service.QueueMessageAsync(queueRequest, cancellationToken);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (!result.IsReplay)
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "MessageOutbox",
                    EntityId = result.OutboxEntry!.Id.ToString("D"),
                    Action = "Queued",
                    ActorUserName = auth.UserName,
                    CorrelationId = request.CorrelationId,
                    AfterJson = $"{{\"templateCode\":\"{result.OutboxEntry.TemplateCode}\",\"recipientType\":\"{result.OutboxEntry.RecipientType}\",\"recipientReference\":\"{result.OutboxEntry.RecipientReference}\",\"status\":\"Queued\"}}"
                });
            }

            return Results.Ok(new
            {
                result.OutboxEntry!.Id,
                result.OutboxEntry.MessageKey,
                result.OutboxEntry.IdempotencyKey,
                result.OutboxEntry.TemplateCode,
                result.OutboxEntry.Provider,
                result.OutboxEntry.Channel,
                result.OutboxEntry.RecipientType,
                result.OutboxEntry.RecipientReference,
                result.OutboxEntry.MessageType,
                result.OutboxEntry.Status,
                result.IsReplay,
                result.Message,
                result.OutboxEntry.CreatedAt
            });
        });

        app.MapGet("/api/messages/outbox/pending", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var entries = await service.GetPendingMessagesAsync(cancellationToken);
            return Results.Ok(entries.Select(x => new
            {
                x.Id,
                x.MessageKey,
                x.TemplateCode,
                x.Provider,
                x.Channel,
                x.RecipientType,
                x.RecipientReference,
                x.MessageType,
                x.Status,
                x.AttemptCount,
                x.MaxAttempts,
                x.AvailableAt,
                x.NextAttemptAt,
                x.LastAttemptAt,
                x.CreatedAt
            }));
        });

        app.MapGet("/api/messages/history", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            return Results.Ok(await service.GetMessageHistoryAsync(cancellationToken));
        });

        app.MapGet("/api/messages/history/summary", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            return Results.Ok(await service.GetMessageHistorySummaryAsync(cancellationToken));
        });

        app.MapPost("/api/messages/outbox/process", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.retry", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var processed = await service.ProcessPendingMessagesAsync(cancellationToken);
            return Results.Ok(processed.Select(x => new
            {
                x.Id,
                x.MessageKey,
                x.TemplateCode,
                x.Provider,
                x.Status,
                x.AttemptCount,
                x.MaxAttempts,
                x.AvailableAt,
                x.LastAttemptAt,
                x.FailureMessage,
                x.SentAt
            }));
        });

        app.MapPost("/api/messages/outbox/{messageId:guid}/retry", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            Guid messageId,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.retry", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await service.RetryMessageAsync(messageId, cancellationToken);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "MessageOutbox",
                EntityId = messageId.ToString("D"),
                Action = "ManualRetry",
                ActorUserName = auth.UserName,
                Reason = "Operator requested manual retry"
            });

            return Results.Ok(new
            {
                result.OutboxEntry!.Id,
                result.OutboxEntry.Status,
                result.OutboxEntry.AttemptCount,
                result.OutboxEntry.MaxAttempts,
                result.OutboxEntry.AvailableAt,
                result.Message
            });
        });

        app.MapGet("/api/messages/templates", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "templates.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            return Results.Ok(await service.GetTemplatesAsync(cancellationToken));
        });

        app.MapGet("/api/messages/templates/{templateId:guid}", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            Guid templateId,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "templates.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var template = await service.GetTemplateAsync(templateId, cancellationToken);
            return template is null ? Results.NotFound() : Results.Ok(template);
        });

        app.MapPost("/api/messages/templates", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            CreateMessageTemplateRequest request,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "templates.update", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await service.CreateTemplateAsync(request, cancellationToken);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "MessageTemplate",
                EntityId = result.Template!.Id.ToString("D"),
                Action = "Created",
                ActorUserName = auth.UserName,
                AfterJson = $"{{\"templateCode\":\"{result.Template.TemplateCode}\",\"isActive\":{result.Template.IsActive.ToString().ToLowerInvariant()},\"channel\":\"{result.Template.Channel}\"}}"
            });

            return Results.Ok(result.Template);
        });

        app.MapPatch("/api/messages/templates/{templateId:guid}", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService service,
            Guid templateId,
            UpdateMessageTemplateRequest request,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "templates.update", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var existing = await service.GetTemplateAsync(templateId, cancellationToken);
            if (existing is null)
            {
                return Results.NotFound();
            }

            var result = await service.UpdateTemplateAsync(templateId, request, cancellationToken);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "MessageTemplate",
                EntityId = templateId.ToString("D"),
                Action = "Updated",
                ActorUserName = auth.UserName,
                BeforeJson = $"{{\"isActive\":{existing.IsActive.ToString().ToLowerInvariant()},\"channel\":\"{existing.Channel}\"}}",
                AfterJson = $"{{\"isActive\":{result.Template!.IsActive.ToString().ToLowerInvariant()},\"channel\":\"{result.Template.Channel}\"}}"
            });

            return Results.Ok(result.Template);
        });

        app.MapGet("/api/messages/whatsapp/gateway/status", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            LocalWhatsAppGatewayClient gatewayClient,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.retry", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            httpContext.Response.Headers.CacheControl = "no-store";
            httpContext.Response.Headers.Pragma = "no-cache";
            var health = await gatewayClient.HealthAsync(cancellationToken);
            var status = await gatewayClient.StatusAsync(cancellationToken);

            return Results.Ok(new
            {
                gatewayHealthy = health,
                status.State,
                status.Linked,
                status.LastError,
                status.ReadyToSend,
                status.GatewayAvailable,
                status.OwnerActionRequired,
                currentNumberMasked = MaskWhatsAppNumber(status.CurrentNumber),
                status.Warning
            });
        });

        app.MapGet("/api/messages/whatsapp/session/link-material", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            LocalWhatsAppGatewayClient gatewayClient,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.retry", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            httpContext.Response.Headers.CacheControl = "no-store";
            httpContext.Response.Headers.Pragma = "no-cache";
            try
            {
                var material = await gatewayClient.LinkMaterialAsync(cancellationToken);
                return Results.Ok(new
                {
                    material.Kind,
                    qr = material.Kind == "qr" ? material.Value : null,
                    expiresAt = material.ExpiresAt
                });
            }
            catch
            {
                return Results.BadRequest(new { Message = "لا تتوفر مادة ربط واتساب حاليًا." });
            }
        });

        app.MapPost("/api/messages/whatsapp/session/{action}", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            LocalWhatsAppGatewayClient gatewayClient,
            string action,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.retry", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            httpContext.Response.Headers.CacheControl = "no-store";
            httpContext.Response.Headers.Pragma = "no-cache";
            if (action is not ("link" or "disconnect" or "reconnect" or "logout" or "replace"))
            {
                return Results.NotFound();
            }

            try
            {
                var status = await gatewayClient.SessionActionAsync(action, cancellationToken);
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "LocalWhatsAppGateway",
                    EntityId = "YASIN_WORKSHOP",
                    Action = "Session" + char.ToUpperInvariant(action[0]) + action[1..],
                    ActorUserName = auth.UserName,
                    Reason = "Owner or administrator requested local WhatsApp session action.",
                    AfterJson = $"{{\"state\":\"{status.State}\",\"linked\":{status.Linked.ToString().ToLowerInvariant()}}}"
                });

                return Results.Ok(new
                {
                    status.State,
                    status.Linked,
                    status.LastError,
                    status.ReadyToSend,
                    status.GatewayAvailable,
                    status.OwnerActionRequired,
                    currentNumberMasked = MaskWhatsAppNumber(status.CurrentNumber),
                    status.Warning
                });
            }
            catch
            {
                return Results.BadRequest(new { Message = "تعذر تنفيذ إجراء قناة واتساب المحلية حاليًا." });
            }
        });

        app.MapPost("/api/messages/suppliers/{supplierId:guid}/statement/queue", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessagingAutomationService automation,
            Guid supplierId,
            StatementMessageQueueRequest request,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.queue", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await automation.QueueManualSupplierStatementAsync(supplierId, request.From, request.To, cancellationToken);
            if (result is null)
            {
                return Results.BadRequest(new { Message = "تعذر إنشاء كشف المورد؛ القالب معطل، رقم واتساب غير موجود، أو المصدر غير متاح رسميًا." });
            }

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "SupplierStatementMessage",
                EntityId = result.OutboxEntry!.Id.ToString("D"),
                Action = "ManualStatementQueued",
                ActorUserName = auth.UserName,
                CorrelationId = request.CorrelationId,
                AfterJson = $"{{\"supplierId\":\"{supplierId:D}\",\"templateCode\":\"supplier_monthly_statement\",\"status\":\"Queued\"}}"
            });

            return Results.Ok(new
            {
                result.OutboxEntry!.Id,
                result.OutboxEntry.MessageKey,
                result.OutboxEntry.TemplateCode,
                result.OutboxEntry.Status,
                result.IsReplay,
                result.Message
            });
        });

        app.MapPost("/api/messages/statements/{sourceType}/{sourceReference}/queue", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            MessageOperationalService messageService,
            StatementPdfService pdfService,
            string sourceType,
            string sourceReference,
            StatementMessageQueueRequest request,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "messages.queue", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var normalizedType = sourceType?.Trim().ToLowerInvariant();
            if (normalizedType is not ("customer" or "employee" or "supplier") || !Guid.TryParse(sourceReference, out var entityId))
            {
                return Results.BadRequest(new { Message = "Statement source type must be customer, employee, or supplier with a valid entity ID." });
            }

            var templateCode = string.IsNullOrWhiteSpace(request.TemplateCode)
                ? normalizedType switch
                {
                    "customer" => "customer_monthly_statement",
                    "employee" => "employee_monthly_statement",
                    _ => "supplier_monthly_statement",
                }
                : request.TemplateCode.Trim();

            StatementPdfFile? statementPdf = null;
            var payload = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            string recipientName;
            string recipientType;

            if (normalizedType == "customer")
            {
                if (!request.Year.HasValue || !request.Month.HasValue)
                {
                    return Results.BadRequest(new { Message = "Customer statements require year and month." });
                }

                var statementService = new StatementOperationalService(dbContext);
                var statement = await statementService.GetCustomerStatementAsync(entityId, request.Year.Value, request.Month.Value);
                if (statement is null)
                {
                    return Results.NotFound();
                }

                if (!statement.DerivedBalance.HasValue)
                {
                    return Results.BadRequest(new { Message = "Customer statement has no supported financial ledger movement for this period." });
                }

                var customer = await dbContext.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken);
                if (customer is null)
                {
                    return Results.NotFound();
                }
                if (string.IsNullOrWhiteSpace(customer.WhatsApp))
                {
                    return Results.BadRequest(new { Message = "العميل لا يملك رقم WhatsApp رسميًا." });
                }

                statementPdf = await pdfService.CreateCustomerStatementAsync(entityId, request.Year.Value, request.Month.Value, cancellationToken);
                if (statementPdf is null)
                {
                    return Results.BadRequest(new { Message = "تعذر إنشاء ملف PDF لكشف العميل." });
                }

                recipientName = customer.Name;
                recipientType = "Customer";
                payload["customerName"] = recipientName;
                payload["year"] = statement.Year;
                payload["month"] = statement.Month;
                payload["currency"] = statement.Currency;
                payload["derivedBalance"] = statement.DerivedBalance.Value;
                payload["outstandingBalance"] = statement.DerivedBalance.Value;
            }
            else if (normalizedType == "employee")
            {
                if (!request.Year.HasValue || !request.Month.HasValue)
                {
                    return Results.BadRequest(new { Message = "Employee statements require year and month." });
                }

                var employeeService = new EmployeeFinancialService(dbContext);
                var statement = await employeeService.GetStatementAsync(entityId, request.Year.Value, request.Month.Value);
                if (statement is null)
                {
                    return Results.NotFound();
                }

                var employee = await dbContext.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken);
                if (employee is null)
                {
                    return Results.NotFound();
                }
                if (string.IsNullOrWhiteSpace(employee.WhatsApp))
                {
                    return Results.BadRequest(new { Message = "الموظف لا يملك رقم WhatsApp رسميًا." });
                }

                statementPdf = await pdfService.CreateEmployeeStatementAsync(entityId, request.Year.Value, request.Month.Value, cancellationToken);
                if (statementPdf is null)
                {
                    return Results.BadRequest(new { Message = "تعذر إنشاء ملف PDF لكشف الموظف." });
                }

                recipientName = employee.Name;
                recipientType = "Employee";
                payload["employeeName"] = recipientName;
                payload["year"] = statement.Year;
                payload["month"] = statement.Month;
                payload["currency"] = YasinWorkshopCurrency.DisplayName;
                payload["derivedBalance"] = statement.DerivedBalance;
                payload["outstandingBalance"] = statement.OutstandingDebt;
            }
            else
            {
                var supplierService = new SupplierFinancialService(dbContext);
                var statement = await supplierService.GetSupplierStatementAsync(entityId, request.From, request.To);
                if (statement is null)
                {
                    return Results.NotFound();
                }

                var supplier = await dbContext.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == entityId, cancellationToken);
                if (supplier is null)
                {
                    return Results.NotFound();
                }
                if (string.IsNullOrWhiteSpace(supplier.WhatsApp))
                {
                    return Results.BadRequest(new { Message = "المورد لا يملك رقم WhatsApp رسميًا." });
                }

                statementPdf = await pdfService.CreateSupplierStatementAsync(entityId, request.From, request.To, cancellationToken);
                if (statementPdf is null)
                {
                    return Results.BadRequest(new { Message = "تعذر إنشاء ملف PDF لكشف المورد." });
                }

                recipientName = statement.SupplierName;
                recipientType = "Supplier";
                payload["supplierName"] = recipientName;
                payload["year"] = request.Year ?? statement.FromOperationDate?.Year ?? DateTime.UtcNow.Year;
                payload["month"] = request.Month ?? statement.FromOperationDate?.Month ?? DateTime.UtcNow.Month;
                payload["currency"] = statement.Currency;
                payload["derivedBalance"] = statement.DerivedBalance;
                payload["outstandingBalance"] = statement.OutstandingBalance;
            }

            payload["recipientName"] = recipientName;
            payload["recipientReference"] = entityId.ToString("D");
            if (statementPdf is not null)
            {
                payload["_attachmentReference"] = statementPdf.FilePath;
                payload["_attachmentFileName"] = statementPdf.FileName;
                payload["_attachmentMimeType"] = statementPdf.MimeType;
            }

            var headerKey = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
            var idempotencyKey = !string.IsNullOrWhiteSpace(request.IdempotencyKey)
                ? request.IdempotencyKey.Trim()
                : !string.IsNullOrWhiteSpace(headerKey)
                    ? headerKey.Trim()
                    : $"statement-{normalizedType}-{entityId:D}-{request.Year?.ToString() ?? request.From?.ToString("yyyyMMdd")}-{request.Month?.ToString("00") ?? request.To?.ToString("yyyyMMdd")}";

            var queueRequest = new EnqueueMessageRequest
            {
                IdempotencyKey = idempotencyKey,
                MessageKey = idempotencyKey,
                TemplateCode = templateCode,
                Provider = "WhatsApp",
                Channel = "WhatsApp",
                RecipientType = recipientType,
                RecipientReference = entityId.ToString("D"),
                MessageType = "Statement",
                Payload = JsonSerializer.Serialize(payload),
                CorrelationId = request.CorrelationId,
                AttachmentReference = statementPdf?.FilePath,
                AttachmentFileName = statementPdf?.FileName,
                AttachmentMimeType = statementPdf?.MimeType
            };

            var queueResult = await messageService.QueueMessageAsync(queueRequest, cancellationToken);
            if (!queueResult.IsSuccess)
            {
                return Results.BadRequest(new { queueResult.Message });
            }

            if (!queueResult.IsReplay)
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "MessageOutbox",
                    Action = "StatementQueued",
                    EntityId = queueResult.OutboxEntry!.Id.ToString("D"),
                    ActorUserName = auth.UserName,
                    CorrelationId = request.CorrelationId,
                    AfterJson = $"{{\"sourceType\":\"{recipientType}\",\"sourceReference\":\"{entityId:D}\",\"templateCode\":\"{templateCode}\",\"status\":\"Queued\"}}"
                });
            }

            return Results.Ok(new
            {
                queueResult.OutboxEntry!.Id,
                queueResult.OutboxEntry.MessageKey,
                queueResult.OutboxEntry.TemplateCode,
                queueResult.OutboxEntry.Status,
                queueResult.IsReplay,
                queueResult.Message
            });
        });

        app.MapGet("/api/messages/statements/{sourceType}/{sourceReference}", async (
            HttpContext httpContext,
            YasinWorkshopDbContext dbContext,
            UserSecurityService userSecurityService,
            StatementOperationalService service,
            string sourceType,
            string sourceReference,
            int year,
            int month,
            CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "statements.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var summary = await service.GetStatementSummaryAsync(sourceType, sourceReference, year, month);
            if (summary is null)
            {
                return Results.BadRequest(new { Message = "Statement summary requires a valid source type, source reference, year, and month." });
            }

            return Results.Ok(summary);
        });

        return app;
    }

    private static string? MaskWhatsAppNumber(string? number)
    {
        if (string.IsNullOrWhiteSpace(number))
        {
            return null;
        }

        var trimmed = number.Trim();
        return trimmed.Length <= 4 ? "***" : $"***{trimmed[^4..]}";
    }

    private static async Task<(bool IsAuthorized, string UserName)> AuthorizeAsync(
        HttpContext httpContext,
        YasinWorkshopDbContext dbContext,
        UserSecurityService userSecurityService,
        string requiredPermission,
        CancellationToken cancellationToken)
    {
        return await userSecurityService.AuthorizeAsync(httpContext, "statements_messages", false, cancellationToken);
    }
}
