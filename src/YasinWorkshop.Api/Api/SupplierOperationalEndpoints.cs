using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class SupplierOperationalEndpoints
{
    public static WebApplication MapSupplierOperationalEndpoints(this WebApplication app)
    {
        app.MapGet("/api/suppliers", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, string? search, string? status, string? type, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "suppliers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new SupplierOperationalService(dbContext);
            var suppliers = await service.ListSuppliersAsync(search, status, type);

            return Results.Ok(suppliers.Select(x => new
            {
                x.Id,
                x.SupplierCode,
                x.Name,
                x.ContactName,
                x.Phone,
                x.WhatsApp,
                x.Email,
                x.SupplierType,
                x.Status,
                x.IsArchived,
                x.Notes,
                x.CreatedAt,
                x.UpdatedAt
            }));
        });

        app.MapGet("/api/suppliers/{id:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "suppliers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var supplier = await dbContext.Suppliers
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

            if (supplier is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(new
            {
                supplier.Id,
                supplier.SupplierCode,
                supplier.Name,
                supplier.ContactName,
                supplier.Phone,
                supplier.WhatsApp,
                supplier.Email,
                supplier.SupplierType,
                supplier.Status,
                supplier.IsArchived,
                supplier.Notes,
                supplier.CreatedAt,
                supplier.UpdatedAt
            });
        });

        app.MapPost("/api/suppliers", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CreateSupplierRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "suppliers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new SupplierOperationalService(dbContext);
            var result = await service.CreateSupplierAsync(request);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "suppliers",
                EntityId = result.Supplier!.Id.ToString(),
                Action = "create",
                ActorUserName = auth.UserName,
                Reason = "Supplier created via operational foundation workflow.",
                AfterJson = $"{{\"supplierCode\":\"{result.Supplier.SupplierCode}\",\"name\":\"{result.Supplier.Name}\"}}"
            });

            return Results.Ok(new
            {
                result.Supplier.Id,
                result.Supplier.SupplierCode,
                result.Supplier.Name,
                result.Supplier.ContactName,
                result.Supplier.Phone,
                result.Supplier.WhatsApp,
                result.Supplier.Email,
                result.Supplier.SupplierType,
                result.Supplier.Status,
                result.Supplier.IsArchived,
                result.Supplier.Notes,
                result.Supplier.CreatedAt,
                result.Supplier.UpdatedAt,
                result.Message
            });
        });

        app.MapPatch("/api/suppliers/{id:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, UpdateSupplierRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "suppliers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var supplier = await dbContext.Suppliers.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (supplier is null)
            {
                return Results.NotFound();
            }

            var beforeJson = $"{{\"supplierCode\":\"{supplier.SupplierCode}\",\"name\":\"{supplier.Name}\",\"status\":\"{supplier.Status}\"}}";

            var normalizedCode = string.IsNullOrWhiteSpace(request.SupplierCode) ? supplier.SupplierCode : request.SupplierCode.Trim();
            if (!string.Equals(normalizedCode, supplier.SupplierCode, StringComparison.OrdinalIgnoreCase) &&
                await dbContext.Suppliers.AnyAsync(x => x.Id != supplier.Id && x.SupplierCode == normalizedCode, cancellationToken))
            {
                return Results.BadRequest(new { message = "Supplier code already exists." });
            }

            supplier.SupplierCode = normalizedCode;
            supplier.Name = string.IsNullOrWhiteSpace(request.Name) ? supplier.Name : request.Name.Trim();
            supplier.ContactName = request.ContactName is null ? supplier.ContactName : string.IsNullOrWhiteSpace(request.ContactName) ? null : request.ContactName.Trim();
            supplier.Phone = request.Phone is null ? supplier.Phone : string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
            supplier.WhatsApp = request.WhatsApp is null ? supplier.WhatsApp : string.IsNullOrWhiteSpace(request.WhatsApp) ? null : request.WhatsApp.Trim();
            supplier.Email = request.Email is null ? supplier.Email : string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
            supplier.SupplierType = string.IsNullOrWhiteSpace(request.SupplierType) ? supplier.SupplierType : request.SupplierType.Trim();
            supplier.Status = string.IsNullOrWhiteSpace(request.Status) ? supplier.Status : NormalizeStatus(request.Status);
            supplier.IsArchived = request.IsArchived ?? supplier.IsArchived;
            supplier.Notes = request.Notes is null ? supplier.Notes : string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            supplier.UpdatedAt = DateTime.UtcNow;

            await dbContext.SaveChangesAsync(cancellationToken);
            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "suppliers",
                EntityId = supplier.Id.ToString(),
                Action = "update",
                ActorUserName = auth.UserName,
                Reason = "Supplier profile updated via operational workflow.",
                BeforeJson = beforeJson,
                AfterJson = $"{{\"supplierCode\":\"{supplier.SupplierCode}\",\"name\":\"{supplier.Name}\",\"status\":\"{supplier.Status}\"}}"
            });

            return Results.Ok(new
            {
                supplier.Id,
                supplier.SupplierCode,
                supplier.Name,
                supplier.ContactName,
                supplier.Phone,
                supplier.WhatsApp,
                supplier.Email,
                supplier.SupplierType,
                supplier.Status,
                supplier.IsArchived,
                supplier.Notes,
                supplier.CreatedAt,
                supplier.UpdatedAt,
                Message = "Supplier updated successfully."
            });
        });

        app.MapPost("/api/suppliers/{supplierId:guid}/invoices", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid supplierId, CreateSupplierInvoiceApiRequest apiRequest, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_invoices.create", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = string.IsNullOrWhiteSpace(apiRequest.IdempotencyKey)
                ? httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                : apiRequest.IdempotencyKey;

            var service = new SupplierFinancialService(dbContext);
            var result = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
            {
                SupplierId = supplierId,
                InvoiceNumber = apiRequest.InvoiceNumber,
                OperationDate = apiRequest.OperationDate.UtcDateTime,
                Currency = apiRequest.Currency,
                Lines = apiRequest.Lines.Select(x => new SupplierInvoiceLineRequest
                {
                    Description = x.Description,
                    Quantity = x.Quantity,
                    UnitPrice = x.UnitPrice
                }).ToList(),
                CreatedBy = auth.UserName,
                Reference = apiRequest.Reference,
                Notes = apiRequest.Notes,
                IdempotencyKey = idempotencyKey
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "supplier_invoices",
                    EntityId = result.Invoice!.Id.ToString(),
                    Action = "create",
                    ActorUserName = auth.UserName,
                    Reason = "Supplier purchase invoice created.",
                    AfterJson = $"{{\"invoiceNumber\":\"{result.Invoice.InvoiceNumber}\",\"supplierId\":\"{result.Invoice.SupplierId}\",\"totalAmount\":{result.Invoice.TotalAmount.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"operationDate\":\"{result.Invoice.OperationDate:yyyy-MM-dd}\"}}"
                });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await messagingAutomation.QueueSupplierInvoiceNotificationAsync(result.Invoice!, cancellationToken);
                }
                catch
                {
                }
            }

            return Results.Ok(new
            {
                result.Message,
                Invoice = result.Invoice is null ? null : new
                {
                    result.Invoice.Id,
                    result.Invoice.SupplierId,
                    result.Invoice.InvoiceNumber,
                    result.Invoice.OperationDate,
                    result.Invoice.Currency,
                    result.Invoice.TotalAmount,
                    result.Invoice.Status,
                    result.Invoice.CreatedAt,
                    result.Invoice.CreatedBy,
                    result.Invoice.Reference,
                    result.Invoice.Notes,
                    Lines = result.Invoice.Lines.Select(line => new
                    {
                        line.Id,
                        line.LineNumber,
                        line.Description,
                        line.Quantity,
                        line.UnitPrice,
                        line.LineTotal
                    })
                }
            });
        });

        app.MapGet("/api/suppliers/{supplierId:guid}/invoices", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid supplierId, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_invoices.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var invoices = await dbContext.SupplierInvoices
                .AsNoTracking()
                .Include(x => x.Lines)
                .Include(x => x.Allocations)
                .Where(x => x.SupplierId == supplierId)
                .OrderByDescending(x => x.OperationDate)
                .ThenByDescending(x => x.CreatedAt)
                .ToListAsync(cancellationToken);

            return Results.Ok(invoices.Select(invoice => new
            {
                invoice.Id,
                invoice.SupplierId,
                invoice.InvoiceNumber,
                invoice.OperationDate,
                invoice.Currency,
                invoice.TotalAmount,
                invoice.Status,
                invoice.CreatedAt,
                invoice.CreatedBy,
                Version = SupplierFinancialService.InvoiceVersion(invoice),
                invoice.Reference,
                invoice.Notes,
                invoice.ReversalReference,
                invoice.ReversedAt,
                invoice.ReversalReason,
                Lines = invoice.Lines.OrderBy(x => x.LineNumber).Select(line => new
                {
                    line.Id,
                    line.LineNumber,
                    line.Description,
                    line.Quantity,
                    line.UnitPrice,
                    line.LineTotal
                }),
                Allocations = invoice.Allocations.Select(allocation => new
                {
                    allocation.Id,
                    allocation.PaymentId,
                    allocation.Amount,
                    allocation.AllocationDate,
                    allocation.Status,
                    allocation.CreatedAt,
                    allocation.CreatedBy
                })
            }));
        });

        app.MapPatch("/api/suppliers/{supplierId:guid}/invoices/{invoiceId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid supplierId, Guid invoiceId, CorrectSupplierInvoiceApiRequest apiRequest, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_invoices.create", cancellationToken);
            if (!auth.IsAuthorized) return Results.Forbid();
            var result = await new SupplierFinancialService(dbContext).CorrectInvoiceAsync(new CorrectSupplierInvoiceRequest
            {
                SupplierId = supplierId, InvoiceId = invoiceId, ExpectedVersion = apiRequest.ExpectedVersion,
                InvoiceNumber = apiRequest.InvoiceNumber,
                Lines = apiRequest.Lines.Select(item => new SupplierInvoiceLineRequest { Description = item.Description, Quantity = item.Quantity, UnitPrice = item.UnitPrice }).ToList(),
                Reference = apiRequest.Reference, Notes = apiRequest.Notes, Reason = apiRequest.Reason,
                ActorUserName = auth.UserName, IdempotencyKey = apiRequest.IdempotencyKey
            });
            if (!result.IsSuccess)
            {
                return result.Message switch
                {
                    "not-found" => Results.NotFound(new { result.Message }),
                    "conflict" => Results.Conflict(new { result.Message }),
                    _ => Results.BadRequest(new { result.Message })
                };
            }
            return Results.Ok(new
            {
                result.Message, result.Invoice!.Id, result.Invoice.InvoiceNumber, result.Invoice.TotalAmount,
                result.Invoice.Reference, result.Invoice.Notes, Version = SupplierFinancialService.InvoiceVersion(result.Invoice),
                Lines = result.Invoice.Lines.OrderBy(item => item.LineNumber).Select(item => new { item.Id, item.LineNumber, item.Description, item.Quantity, item.UnitPrice, item.LineTotal })
            });
        });

        app.MapPost("/api/suppliers/{supplierId:guid}/invoices/{invoiceId:guid}/reverse", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid supplierId, Guid invoiceId, ReverseSupplierInvoiceApiRequest apiRequest, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_invoices.create", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = string.IsNullOrWhiteSpace(apiRequest.IdempotencyKey)
                ? httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                : apiRequest.IdempotencyKey;

            var service = new SupplierFinancialService(dbContext);
            var before = await dbContext.SupplierInvoices.AsNoTracking().FirstOrDefaultAsync(x => x.Id == invoiceId && x.SupplierId == supplierId, cancellationToken);
            var result = await service.ReverseInvoiceAsync(new ReverseSupplierInvoiceRequest
            {
                SupplierId = supplierId,
                InvoiceId = invoiceId,
                Reason = apiRequest.Reason,
                ReversalReference = apiRequest.ReversalReference,
                CreatedBy = auth.UserName,
                IdempotencyKey = idempotencyKey
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "supplier_invoices",
                    EntityId = invoiceId.ToString(),
                    Action = "reverse",
                    ActorUserName = auth.UserName,
                    Reason = apiRequest.Reason,
                    BeforeJson = before is null ? null : $"{{\"status\":\"{before.Status}\"}}",
                    AfterJson = $"{{\"status\":\"Reversed\",\"reversalReference\":\"{result.Invoice!.ReversalReference}\"}}"
                });
            }

            return Results.Ok(new
            {
                result.Message,
                Invoice = result.Invoice is null ? null : new
                {
                    result.Invoice.Id,
                    result.Invoice.SupplierId,
                    result.Invoice.InvoiceNumber,
                    result.Invoice.Status,
                    result.Invoice.ReversalReference,
                    result.Invoice.ReversedAt,
                    result.Invoice.ReversalReason
                }
            });
        });

        app.MapPost("/api/suppliers/{supplierId:guid}/payments", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid supplierId, CreateSupplierPaymentApiRequest apiRequest, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_payments.create", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = string.IsNullOrWhiteSpace(apiRequest.IdempotencyKey)
                ? httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                : apiRequest.IdempotencyKey;

            var service = new SupplierFinancialService(dbContext);
            var result = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
            {
                SupplierId = supplierId,
                OperationDate = apiRequest.OperationDate.UtcDateTime,
                Amount = apiRequest.Amount,
                Currency = apiRequest.Currency,
                CreatedBy = auth.UserName,
                Reference = apiRequest.Reference,
                Notes = apiRequest.Notes,
                IdempotencyKey = idempotencyKey
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "supplier_payments",
                    EntityId = result.Payment!.Id.ToString(),
                    Action = "create",
                    ActorUserName = auth.UserName,
                    Reason = "Supplier payment created.",
                    AfterJson = $"{{\"supplierId\":\"{result.Payment.SupplierId}\",\"amount\":{result.Payment.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)},\"operationDate\":\"{result.Payment.OperationDate:yyyy-MM-dd}\"}}"
                });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await messagingAutomation.QueueSupplierPaymentNotificationAsync(result.Payment!, cancellationToken);
                }
                catch
                {
                }
            }

            var allocations = await dbContext.SupplierPaymentAllocations
                .AsNoTracking()
                .Where(x => x.PaymentId == result.Payment!.Id)
                .OrderBy(x => x.AllocationDate)
                .ThenBy(x => x.CreatedAt)
                .ToListAsync(cancellationToken);

            return Results.Ok(new
            {
                result.Message,
                Payment = result.Payment is null ? null : new
                {
                    result.Payment.Id,
                    result.Payment.SupplierId,
                    result.Payment.OperationDate,
                    result.Payment.Currency,
                    result.Payment.Amount,
                    result.Payment.Status,
                    result.Payment.CreatedAt,
                    result.Payment.CreatedBy,
                    result.Payment.Reference,
                    result.Payment.Notes,
                    Allocations = allocations.Select(allocation => new
                    {
                        allocation.Id,
                        allocation.InvoiceId,
                        allocation.Amount,
                        allocation.AllocationDate,
                        allocation.Status
                    })
                }
            });
        });

        app.MapGet("/api/suppliers/{supplierId:guid}/payments", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid supplierId, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_payments.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var payments = await dbContext.SupplierPayments
                .AsNoTracking()
                .Include(x => x.Allocations)
                .Where(x => x.SupplierId == supplierId)
                .OrderByDescending(x => x.OperationDate)
                .ThenByDescending(x => x.CreatedAt)
                .ToListAsync(cancellationToken);

            return Results.Ok(payments.Select(payment => new
            {
                payment.Id,
                payment.SupplierId,
                payment.OperationDate,
                payment.Currency,
                payment.Amount,
                payment.Status,
                payment.CreatedAt,
                payment.CreatedBy,
                Version = SupplierFinancialService.PaymentVersion(payment),
                payment.Reference,
                payment.Notes,
                payment.ReversalReference,
                payment.ReversedAt,
                payment.ReversalReason,
                Allocations = payment.Allocations.Select(allocation => new
                {
                    allocation.Id,
                    allocation.InvoiceId,
                    allocation.Amount,
                    allocation.AllocationDate,
                    allocation.Status,
                    allocation.CreatedAt,
                    allocation.CreatedBy
                })
            }));
        });

        app.MapPatch("/api/suppliers/{supplierId:guid}/payments/{paymentId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid supplierId, Guid paymentId, CorrectSupplierPaymentApiRequest apiRequest, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_payments.create", cancellationToken);
            if (!auth.IsAuthorized) return Results.Forbid();
            var result = await new SupplierFinancialService(dbContext).CorrectPaymentAsync(new CorrectSupplierPaymentRequest
            {
                SupplierId = supplierId, PaymentId = paymentId, ExpectedVersion = apiRequest.ExpectedVersion,
                Amount = apiRequest.Amount, Reference = apiRequest.Reference, Notes = apiRequest.Notes,
                Reason = apiRequest.Reason, ActorUserName = auth.UserName, IdempotencyKey = apiRequest.IdempotencyKey
            });
            if (!result.IsSuccess)
            {
                return result.Message switch
                {
                    "not-found" => Results.NotFound(new { result.Message }),
                    "conflict" => Results.Conflict(new { result.Message }),
                    _ => Results.BadRequest(new { result.Message })
                };
            }
            return Results.Ok(new
            {
                result.Message, result.Payment!.Id, result.Payment.Amount, result.Payment.Reference, result.Payment.Notes,
                Version = SupplierFinancialService.PaymentVersion(result.Payment)
            });
        });

        app.MapPost("/api/suppliers/{supplierId:guid}/payments/{paymentId:guid}/reverse", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid supplierId, Guid paymentId, ReverseSupplierPaymentApiRequest apiRequest, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "supplier_payments.create", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = string.IsNullOrWhiteSpace(apiRequest.IdempotencyKey)
                ? httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                : apiRequest.IdempotencyKey;

            var service = new SupplierFinancialService(dbContext);
            var before = await dbContext.SupplierPayments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId && x.SupplierId == supplierId, cancellationToken);
            var result = await service.ReversePaymentAsync(new ReverseSupplierPaymentRequest
            {
                SupplierId = supplierId,
                PaymentId = paymentId,
                Reason = apiRequest.Reason,
                ReversalReference = apiRequest.ReversalReference,
                CreatedBy = auth.UserName,
                IdempotencyKey = idempotencyKey
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "supplier_payments",
                    EntityId = paymentId.ToString(),
                    Action = "reverse",
                    ActorUserName = auth.UserName,
                    Reason = apiRequest.Reason,
                    BeforeJson = before is null ? null : $"{{\"status\":\"{before.Status}\"}}",
                    AfterJson = $"{{\"status\":\"Reversed\",\"reversalReference\":\"{result.Payment!.ReversalReference}\"}}"
                });
            }

            return Results.Ok(new
            {
                result.Message,
                Payment = result.Payment is null ? null : new
                {
                    result.Payment.Id,
                    result.Payment.SupplierId,
                    result.Payment.Amount,
                    result.Payment.Status,
                    result.Payment.ReversalReference,
                    result.Payment.ReversedAt,
                    result.Payment.ReversalReason
                }
            });
        });

        app.MapGet("/api/suppliers/{supplierId:guid}/statement", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid supplierId, [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "statements.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new SupplierFinancialService(dbContext);
            var statement = await service.GetSupplierStatementAsync(supplierId, from, to);
            if (statement is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(statement);
        });

        app.MapGet("/api/suppliers/{supplierId:guid}/statement/pdf", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, StatementPdfService pdfService, Guid supplierId, [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "statements.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var pdf = await pdfService.CreateSupplierStatementAsync(supplierId, from, to, cancellationToken);
            if (pdf is null)
            {
                return Results.NotFound(new { Message = "Supplier statement PDF could not be created." });
            }

            var bytes = await File.ReadAllBytesAsync(pdf.FilePath, cancellationToken);
            return Results.File(bytes, pdf.MimeType, pdf.FileName);
        });

        app.MapPost("/api/supplier-sync/push", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, SupplierSyncRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "suppliers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var syncService = new SupplierSyncService(dbContext);
            var result = await syncService.ApplySupplierSyncAsync(request);

            if (!result.IsSuccess)
            {
                if (string.Equals(result.ResultCode, "conflict", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(result.ResultCode, "not-found", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Conflict(new
                    {
                        result.ResultCode,
                        result.Message,
                        result.ServerVersion,
                        result.Supplier
                    });
                }

                return Results.BadRequest(new
                {
                    result.ResultCode,
                    result.Message,
                    result.ServerVersion
                });
            }

            return Results.Ok(result);
        });

        app.MapGet("/api/supplier-sync/pull", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, [FromQuery] string? fromVersion, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "suppliers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var syncService = new SupplierSyncService(dbContext);
            var result = await syncService.PullSupplierChangesAsync(fromVersion);
            return Results.Ok(result);
        });

        return app;
    }

    private static string NormalizeStatus(string status)
    {
        var normalized = status.Trim();
        if (string.Equals(normalized, "Active", StringComparison.OrdinalIgnoreCase))
        {
            return "Active";
        }

        if (string.Equals(normalized, "Inactive", StringComparison.OrdinalIgnoreCase))
        {
            return "Inactive";
        }

        if (string.Equals(normalized, "Stopped", StringComparison.OrdinalIgnoreCase))
        {
            return "Stopped";
        }

        return normalized;
    }

    private static async Task<(bool IsAuthorized, string UserName)> AuthorizeAsync(
        HttpContext httpContext,
        YasinWorkshopDbContext dbContext,
        UserSecurityService userSecurityService,
        string requiredPermission,
        CancellationToken cancellationToken)
    {
        var screenKey = requiredPermission == "statements.read"
            ? "statements_messages"
            : "suppliers";

        return await userSecurityService.AuthorizeAsync(httpContext, screenKey, false, cancellationToken);
    }

    /// <summary>Supplier purchase invoice line submitted by an API client.</summary>
    public sealed record SupplierInvoiceLineApiRequest
    {
        public string Description { get; init; } = string.Empty;
        public decimal Quantity { get; init; }
        public decimal UnitPrice { get; init; }
    }

    /// <summary>Request to create a supplier purchase invoice.</summary>
    public sealed record CreateSupplierInvoiceApiRequest
    {
        public string InvoiceNumber { get; init; } = string.Empty;
        public DateTimeOffset OperationDate { get; init; }
        public string Currency { get; init; } = YasinWorkshopCurrency.Code;
        public List<SupplierInvoiceLineApiRequest> Lines { get; init; } = new();
        public string? Reference { get; init; }
        public string? Notes { get; init; }
        public string? IdempotencyKey { get; init; }
    }

    /// <summary>Request to correct a supplier invoice and its lines.</summary>
    public sealed record CorrectSupplierInvoiceApiRequest
    {
        public string ExpectedVersion { get; init; } = string.Empty;
        public string InvoiceNumber { get; init; } = string.Empty;
        public List<SupplierInvoiceLineApiRequest> Lines { get; init; } = new();
        public string? Reference { get; init; }
        public string? Notes { get; init; }
        public string Reason { get; init; } = string.Empty;
        public string IdempotencyKey { get; init; } = string.Empty;
    }

    /// <summary>Request to create a supplier payment.</summary>
    public sealed record CreateSupplierPaymentApiRequest
    {
        public DateTimeOffset OperationDate { get; init; }
        public decimal Amount { get; init; }
        public string Currency { get; init; } = YasinWorkshopCurrency.Code;
        public string? Reference { get; init; }
        public string? Notes { get; init; }
        public string? IdempotencyKey { get; init; }
    }

    /// <summary>Request to correct a supplier payment.</summary>
    public sealed record CorrectSupplierPaymentApiRequest
    {
        public string ExpectedVersion { get; init; } = string.Empty;
        public decimal Amount { get; init; }
        public string? Reference { get; init; }
        public string? Notes { get; init; }
        public string Reason { get; init; } = string.Empty;
        public string IdempotencyKey { get; init; } = string.Empty;
    }

    /// <summary>Request to reverse a supplier purchase invoice.</summary>
    public sealed record ReverseSupplierInvoiceApiRequest
    {
        public string Reason { get; init; } = string.Empty;
        public string? ReversalReference { get; init; }
        public string? IdempotencyKey { get; init; }
    }

    /// <summary>Request to reverse a supplier payment.</summary>
    public sealed record ReverseSupplierPaymentApiRequest
    {
        public string Reason { get; init; } = string.Empty;
        public string? ReversalReference { get; init; }
        public string? IdempotencyKey { get; init; }
    }

    public sealed record UpdateSupplierRequest
    {
        public string? SupplierCode { get; init; }
        public string? Name { get; init; }
        public string? ContactName { get; init; }
        public string? Phone { get; init; }
        public string? WhatsApp { get; init; }
        public string? Email { get; init; }
        public string? SupplierType { get; init; }
        public string? Status { get; init; }
        public bool? IsArchived { get; init; }
        public string? Notes { get; init; }
    }
}
