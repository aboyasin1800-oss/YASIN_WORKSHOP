using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class CustomerOperationalEndpoints
{
    public static WebApplication MapCustomerOperationalEndpoints(this WebApplication app)
    {
        app.MapGet("/api/customers", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, string? search, string? status, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new CustomerOperationalService(dbContext);
            var customers = await service.ListCustomersAsync(search, status);

            return Results.Ok(customers.Select(x => new
            {
                x.Id,
                x.Name,
                x.ContactName,
                x.Phone,
                x.WhatsApp,
                x.Email,
                x.RelationshipType,
                x.DeliveryLocation,
                x.Status,
                x.IsArchived,
                x.Notes,
                x.CreatedAt,
                x.UpdatedAt
            }));
        });

        app.MapGet("/api/customers/{id:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var customer = await dbContext.Customers
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

            if (customer is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(new
            {
                customer.Id,
                customer.Name,
                customer.ContactName,
                customer.Phone,
                customer.WhatsApp,
                customer.Email,
                customer.RelationshipType,
                customer.DeliveryLocation,
                customer.Status,
                customer.IsArchived,
                customer.Notes,
                customer.CreatedAt,
                customer.UpdatedAt
            });
        });

        app.MapPost("/api/customers", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CreateCustomerRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new CustomerOperationalService(dbContext);
            var result = await service.CreateCustomerAsync(request);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "customers",
                EntityId = result.Customer!.Id.ToString(),
                Action = "create",
                ActorUserName = auth.UserName,
                Reason = "Customer created via operational foundation workflow.",
                AfterJson = $"{{\"customerName\":\"{result.Customer.Name}\"}}"
            });

            return Results.Ok(new
            {
                result.Customer.Id,
                result.Customer.Name,
                result.Customer.ContactName,
                result.Customer.Phone,
                result.Customer.WhatsApp,
                result.Customer.Email,
                result.Customer.RelationshipType,
                result.Customer.DeliveryLocation,
                result.Customer.Status,
                result.Customer.IsArchived,
                result.Customer.Notes,
                result.Customer.CreatedAt,
                result.Customer.UpdatedAt,
                result.Message
            });
        });

        app.MapPatch("/api/customers/{id:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, UpdateCustomerRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var customer = await dbContext.Customers.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (customer is null)
            {
                return Results.NotFound();
            }

            var beforeJson = $"{{\"name\":\"{customer.Name}\",\"status\":\"{customer.Status}\",\"isArchived\":{customer.IsArchived.ToString().ToLowerInvariant()} }}";

            customer.Name = string.IsNullOrWhiteSpace(request.Name) ? customer.Name : request.Name.Trim();
            customer.ContactName = request.ContactName is null ? customer.ContactName : string.IsNullOrWhiteSpace(request.ContactName) ? null : request.ContactName.Trim();
            customer.Phone = request.Phone is null ? customer.Phone : string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
            customer.WhatsApp = request.WhatsApp is null ? customer.WhatsApp : string.IsNullOrWhiteSpace(request.WhatsApp) ? null : request.WhatsApp.Trim();
            customer.Email = request.Email is null ? customer.Email : string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
            customer.RelationshipType = string.IsNullOrWhiteSpace(request.RelationshipType) ? customer.RelationshipType : request.RelationshipType.Trim();
            customer.DeliveryLocation = request.DeliveryLocation is null ? customer.DeliveryLocation : string.IsNullOrWhiteSpace(request.DeliveryLocation) ? null : request.DeliveryLocation.Trim();
            customer.Status = string.IsNullOrWhiteSpace(request.Status) ? customer.Status : CustomerStatusPolicy.Normalize(request.Status);
            customer.IsArchived = request.IsArchived ?? customer.IsArchived;
            customer.Notes = request.Notes is null ? customer.Notes : string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            customer.UpdatedAt = DateTime.UtcNow;

            await dbContext.SaveChangesAsync(cancellationToken);
            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "customers",
                EntityId = customer.Id.ToString(),
                Action = "update",
                ActorUserName = auth.UserName,
                Reason = "Customer profile updated via operational workflow.",
                BeforeJson = beforeJson,
                AfterJson = $"{{\"name\":\"{customer.Name}\",\"status\":\"{customer.Status}\",\"isArchived\":{customer.IsArchived.ToString().ToLowerInvariant()} }}"
            });

            return Results.Ok(new
            {
                customer.Id,
                customer.Name,
                customer.ContactName,
                customer.Phone,
                customer.WhatsApp,
                customer.Email,
                customer.RelationshipType,
                customer.DeliveryLocation,
                customer.Status,
                customer.IsArchived,
                customer.Notes,
                customer.CreatedAt,
                customer.UpdatedAt,
                Message = "Customer updated successfully."
            });
        });

        app.MapPost("/api/customers/{id:guid}/monthly-price", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CustomerMonthlyPriceInput input, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new CustomerOperationalService(dbContext);
            var result = await service.SetMonthlyPriceAsync(id, input.Year, input.Month, input.MonthlyRate, YasinWorkshopCurrency.Normalize(input.Currency));
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "customer_monthly_prices",
                EntityId = result.Price!.Id.ToString(),
                Action = "create",
                ActorUserName = auth.UserName,
                Reason = "Monthly customer price saved.",
                AfterJson = $"{{\"customerId\":\"{id}\",\"year\":{input.Year},\"month\":{input.Month},\"monthlyRate\":{result.Price.MonthlyRate}}}"
            });

            return Results.Ok(new
            {
                result.Price.Id,
                result.Price.CustomerId,
                result.Price.Year,
                result.Price.Month,
                result.Price.MonthlyRate,
                result.Price.Currency,
                result.Price.IsCurrent,
                result.Message
            });
        });

        app.MapPost("/api/customers/{id:guid}/piece-batches", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid id, CreateCustomerPieceBatchInput input, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var actionAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerPieceBatchesCreatePermission, false, cancellationToken);
            if (!actionAuth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = !string.IsNullOrWhiteSpace(input.IdempotencyKey)
                ? input.IdempotencyKey
                : httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();

            var pieces = input.Pieces.Select(piece => new CustomerPieceInput
            {
                PieceId = piece.PieceId,
                PieceName = piece.PieceName,
                PageNumber = piece.PageNumber
            }).ToList();

            var service = new CustomerPieceBatchService(dbContext);
            var result = await service.CreateAsync(new CreateCustomerPieceBatchRequest
            {
                CustomerId = id,
                BatchId = input.BatchId,
                OperationDate = input.OperationDate,
                IdempotencyKey = idempotencyKey,
                Notes = input.Notes,
                Pieces = pieces
            }, auth.UserName, cancellationToken);

            if (!result.IsSuccess)
            {
                return result.ResultCode switch
                {
                    "monthly-price-missing" => Results.BadRequest(new { result.ResultCode, result.Message }),
                    "customer-not-found" => Results.NotFound(new { result.ResultCode, result.Message }),
                    "conflict" => Results.Conflict(new { result.ResultCode, result.Message }),
                    _ => Results.BadRequest(new { result.ResultCode, result.Message })
                };
            }

            if (result.ResultCode == "created")
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "customer_piece_batches",
                    EntityId = result.Batch!.Id.ToString("D"),
                    Action = "create",
                    ActorUserName = auth.UserName,
                    Reason = "Customer piece batch created.",
                    AfterJson = $"{{\"customerId\":\"{id}\",\"operationDate\":\"{result.Batch.OperationDate:yyyy-MM-dd}\",\"pieceCount\":{result.Batch.PieceCount},\"appliedUnitPrice\":{result.Batch.AppliedUnitPrice},\"totalAmount\":{result.Batch.TotalAmount}}}"
                });

                try
                {
                    await messagingAutomation.QueueCustomerPieceBatchNotificationAsync(result.Batch, cancellationToken);
                }
                catch
                {
                }
            }

            return Results.Ok(new
            {
                result.Batch!.Id,
                result.Batch.CustomerId,
                result.Batch.OperationDate,
                result.Batch.Year,
                result.Batch.Month,
                result.Batch.MonthlyPriceId,
                result.Batch.AppliedUnitPrice,
                result.Batch.Currency,
                result.Batch.PieceCount,
                result.Batch.TotalAmount,
                result.Batch.Status,
                result.Batch.IdempotencyKey,
                result.Batch.Notes,
                result.Batch.CreatedAt,
                result.Batch.CreatedBy,
                result.ResultCode,
                result.Message,
                Pieces = result.Batch.Pieces.Select(piece => new
                {
                    piece.Id,
                    piece.PieceName,
                    piece.PageNumber,
                    piece.AppliedUnitPrice,
                    piece.Currency,
                    piece.OperationDate,
                    piece.Status,
                    piece.CreatedAt
                })
            });
        });

        app.MapGet("/api/customers/{id:guid}/piece-batches", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new CustomerPieceBatchService(dbContext);
            var batches = await service.ListAsync(id, cancellationToken);
            return Results.Ok(batches.Select(batch => new
            {
                batch.Id,
                batch.CustomerId,
                batch.OperationDate,
                batch.Year,
                batch.Month,
                batch.MonthlyPriceId,
                batch.AppliedUnitPrice,
                batch.Currency,
                batch.PieceCount,
                batch.TotalAmount,
                batch.Status,
                batch.IdempotencyKey,
                batch.Notes,
                batch.CreatedAt,
                batch.CreatedBy
            }));
        });

        app.MapGet("/api/customers/{id:guid}/piece-batches/{batchId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, Guid batchId, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new CustomerPieceBatchService(dbContext);
            var batch = await service.GetAsync(id, batchId, cancellationToken);
            if (batch is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(new
            {
                batch.Id,
                batch.CustomerId,
                batch.OperationDate,
                batch.Year,
                batch.Month,
                batch.MonthlyPriceId,
                batch.AppliedUnitPrice,
                batch.Currency,
                batch.PieceCount,
                batch.TotalAmount,
                batch.Status,
                batch.IdempotencyKey,
                batch.Notes,
                batch.CreatedAt,
                batch.CreatedBy,
                Pieces = batch.Pieces.Select(piece => new
                {
                    piece.Id,
                    piece.PieceName,
                    piece.PageNumber,
                    piece.AppliedUnitPrice,
                    piece.Currency,
                    piece.OperationDate,
                    piece.Status,
                    piece.CreatedAt
                })
            });
        });

        app.MapPost("/api/customers/{id:guid}/payments", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid id, CreateCustomerPaymentInput input, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var actionAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerPaymentsCreatePermission, false, cancellationToken);
            if (!actionAuth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = !string.IsNullOrWhiteSpace(input.IdempotencyKey)
                ? input.IdempotencyKey
                : httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();

            var service = new CustomerPaymentService(dbContext);
            var result = await service.CreateAsync(new CreateCustomerPaymentRequest
            {
                CustomerId = id,
                OperationDate = input.OperationDate,
                Amount = input.Amount,
                PaymentMethod = input.PaymentMethod,
                Reference = input.Reference,
                Notes = input.Notes,
                IdempotencyKey = idempotencyKey,
                CreatedBy = auth.UserName
            }, cancellationToken);

            if (!result.IsSuccess)
            {
                return result.ResultCode switch
                {
                    "customer-not-found" => Results.NotFound(new { result.ResultCode, result.Message }),
                    "invalid-request" or "invalid-amount" or "customer-inactive" => Results.BadRequest(new { result.ResultCode, result.Message }),
                    "conflict" => Results.Conflict(new { result.ResultCode, result.Message }),
                    _ => Results.BadRequest(new { result.ResultCode, result.Message })
                };
            }

            if (result.ResultCode == "created")
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "customer_payments",
                    EntityId = result.Payment!.Id.ToString("D"),
                    Action = "create",
                    ActorUserName = auth.UserName,
                    Reason = "Customer financial payment posted.",
                    AfterJson = $"{{\"customerId\":\"{id}\",\"operationDate\":\"{result.Payment.OperationDate:yyyy-MM-dd}\",\"amount\":{result.Payment.Amount.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}"
                });

                try
                {
                    await messagingAutomation.QueueCustomerPaymentNotificationAsync(result.Payment, cancellationToken);
                }
                catch
                {
                }
            }

            var currency = result.Payment is null
                ? string.Empty
                : await ResolveCustomerCurrencyAsync(dbContext, id, result.Payment.OperationDate, cancellationToken);

            return Results.Ok(new
            {
                result.IsSuccess,
                result.ResultCode,
                result.Message,
                Payment = result.Payment is null ? null : new
                {
                    result.Payment.Id,
                    CustomerId = id,
                    result.Payment.OperationDate,
                    result.Payment.Year,
                    result.Payment.Month,
                    result.Payment.Amount,
                    result.Payment.PaymentMethod,
                    result.Payment.Reference,
                    result.Payment.Notes,
                    result.Payment.Status,
                    Currency = currency,
                    result.Payment.CreatedBy,
                    result.Payment.CreatedAt,
                    result.Payment.IdempotencyKey
                }
            });
        });

        app.MapGet("/api/customers/{id:guid}/payments", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var financialAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerFinancialsReadPermission, false, cancellationToken);
            if (!financialAuth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new CustomerPaymentService(dbContext);
            var payments = await service.ListAsync(id, cancellationToken);
            var response = new List<object>(payments.Count);
            foreach (var payment in payments)
            {
                var currency = await ResolveCustomerCurrencyAsync(dbContext, id, payment.OperationDate, cancellationToken);
                var correction = await service.ReadCorrectionStateAsync(payment, cancellationToken);
                response.Add(new
                {
                    payment.Id,
                    CustomerId = id,
                    payment.OperationDate,
                    payment.Year,
                    payment.Month,
                    correction.Amount,
                    correction.PaymentMethod,
                    correction.Reference,
                    correction.Notes,
                    correction.Version,
                    payment.Status,
                    Currency = currency,
                    payment.CreatedBy,
                    payment.CreatedAt,
                    payment.IdempotencyKey
                });
            }
            return Results.Ok(response);
        });

        app.MapPatch("/api/customers/{id:guid}/payments/{paymentId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, Guid paymentId, CorrectCustomerPaymentInput input, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            var paymentAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerPaymentsCreatePermission, false, cancellationToken);
            if (!auth.IsAuthorized || !paymentAuth.IsAuthorized) return Results.Forbid();
            var service = new CustomerPaymentService(dbContext);
            var result = await service.CorrectAsync(new CorrectCustomerPaymentRequest
            {
                CustomerId = id, PaymentId = paymentId, ExpectedVersion = input.ExpectedVersion, Amount = input.Amount,
                PaymentMethod = input.PaymentMethod, Reference = input.Reference, Notes = input.Notes,
                Reason = input.Reason, ActorUserName = auth.UserName, IdempotencyKey = input.IdempotencyKey
            }, cancellationToken);
            if (!result.IsSuccess)
            {
                return result.ResultCode switch
                {
                    "not-found" => Results.NotFound(new { result.ResultCode }),
                    "conflict" => Results.Conflict(new { result.ResultCode }),
                    _ => Results.BadRequest(new { result.ResultCode })
                };
            }
            var state = await service.ReadCorrectionStateAsync(result.Payment!, cancellationToken);
            return Results.Ok(new { result.ResultCode, result.Payment!.Id, state.Amount, state.PaymentMethod, state.Reference, state.Notes, state.Version });
        });

        app.MapGet("/api/revenue/piece-summary", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "revenue.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new WorkshopRevenueService(dbContext);
            var summary = await service.GetSummaryAsync(cancellationToken);
            return Results.Ok(new
            {
                totalPieces = summary.TotalPieces,
                deliveredPieces = summary.DeliveredPieces,
                remainingUndeliveredPieces = summary.RemainingUndeliveredPieces,
                totalPieceValue = summary.TotalPieceValue,
                totalPaid = summary.TotalPaid,
                totalRemaining = summary.TotalRemaining,
                monthly = summary.Monthly.Select(month => new
                {
                    year = month.Year,
                    month = month.Month,
                    totalPieces = month.TotalPieces,
                    pieceValue = month.PieceValue,
                    paid = month.Paid,
                    remaining = month.Remaining,
                    hasMultipleRates = month.HasMultipleRates,
                    singleRate = month.SingleRate
                }).ToList()
            });
        });

        app.MapGet("/api/customers/{id:guid}/pieces", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new CustomerPieceDeliveryService(dbContext);
            var pieces = await service.ListAsync(id, cancellationToken);
            return Results.Ok(pieces.Select(piece => new
            {
                piece.Id,
                piece.BatchId,
                piece.CustomerId,
                piece.OperationDate,
                piece.PieceName,
                piece.PageNumber,
                piece.AppliedUnitPrice,
                piece.Currency,
                piece.Status,
                piece.IsDelivered,
                piece.DeliveredAt,
                piece.DeliveredBy,
                piece.CreatedAt,
                Version = CustomerPieceBatchService.GetPieceCorrectionVersion(piece.Batch)
            }));
        });

        app.MapPatch("/api/customers/{id:guid}/pieces/{pieceId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, Guid pieceId, CorrectCustomerPieceInput input, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            var actionAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerPieceBatchesCreatePermission, false, cancellationToken);
            if (!auth.IsAuthorized || !actionAuth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var result = await new CustomerPieceBatchService(dbContext).CorrectPieceAsync(new CorrectCustomerPieceRequest
            {
                CustomerId = id,
                PieceId = pieceId,
                OriginalPieceName = input.OriginalPieceName,
                OriginalPageNumber = input.OriginalPageNumber,
                ExpectedVersion = input.ExpectedVersion,
                PieceName = input.PieceName,
                PageNumber = input.PageNumber,
                Reason = input.Reason,
                IdempotencyKey = input.IdempotencyKey,
                ActorUserName = auth.UserName
            }, cancellationToken);

            if (!result.IsSuccess)
            {
                return result.ResultCode switch
                {
                    "not-found" => Results.NotFound(new { result.ResultCode }),
                    "conflict" => Results.Conflict(new { result.ResultCode }),
                    _ => Results.BadRequest(new { result.ResultCode })
                };
            }
            return Results.Ok(new { result.ResultCode, Version = CustomerPieceBatchService.GetPieceCorrectionVersion(result.Piece!.Batch), Piece = new { result.Piece.Id, result.Piece.PieceName, result.Piece.PageNumber } });
        });

        app.MapPost("/api/customers/{id:guid}/pieces/deliver", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid id, DeliverCustomerPiecesInput input, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = !string.IsNullOrWhiteSpace(input.IdempotencyKey)
                ? input.IdempotencyKey
                : httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();

            var service = new CustomerPieceDeliveryService(dbContext);
            var result = await service.DeliverManyAsync(new DeliverCustomerPiecesRequest
            {
                CustomerId = id,
                PieceIds = input.PieceIds,
                IdempotencyKey = idempotencyKey,
                DeliveredBy = auth.UserName
            }, cancellationToken);

            if (!result.IsSuccess)
            {
                return result.ResultCode switch
                {
                    "customer-not-found" or "piece-not-found" => Results.NotFound(new { result.ResultCode, result.Message }),
                    "conflict" => Results.Conflict(new { result.ResultCode, result.Message }),
                    _ => Results.BadRequest(new { result.ResultCode, result.Message })
                };
            }

            if (result.ResultCode == "delivered")
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "customer_piece_delivery",
                    EntityId = idempotencyKey ?? id.ToString("D"),
                    Action = "deliver",
                    ActorUserName = auth.UserName,
                    Reason = "Customer piece delivery operation confirmed.",
                    AfterJson = $"{{\"customerId\":\"{id}\",\"deliveredCount\":{result.DeliveredCount},\"remainingCount\":{result.RemainingCount}}}"
                });

                try
                {
                    await messagingAutomation.QueueCustomerPieceDeliveryNotificationAsync(
                        id,
                        idempotencyKey!,
                        result.DeliveredCount,
                        cancellationToken);
                }
                catch
                {
                }
            }

            return Results.Ok(new
            {
                result.IsSuccess,
                result.ResultCode,
                result.Message,
                result.DeliveredCount,
                result.RemainingCount,
                Pieces = result.Pieces.Select(piece => new
                {
                    piece.Id,
                    piece.BatchId,
                    piece.CustomerId,
                    piece.OperationDate,
                    piece.PieceName,
                    piece.PageNumber,
                    piece.IsDelivered,
                    piece.DeliveredAt,
                    piece.DeliveredBy,
                    piece.CreatedAt
                })
            });
        });

        app.MapPost("/api/customers/{id:guid}/pieces/{pieceId:guid}/deliver", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid id, Guid pieceId, DeliverCustomerPieceInput input, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = !string.IsNullOrWhiteSpace(input.IdempotencyKey)
                ? input.IdempotencyKey
                : httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();

            var service = new CustomerPieceDeliveryService(dbContext);
            var result = await service.DeliverAsync(new DeliverCustomerPieceRequest
            {
                CustomerId = id,
                PieceId = pieceId,
                IdempotencyKey = idempotencyKey,
                DeliveredBy = auth.UserName
            }, cancellationToken);

            if (!result.IsSuccess)
            {
                return result.ResultCode switch
                {
                    "customer-not-found" or "piece-not-found" => Results.NotFound(new { result.ResultCode, result.Message }),
                    _ => Results.BadRequest(new { result.ResultCode, result.Message })
                };
            }

            if (result.ResultCode == "delivered")
            {
                await userSecurityService.WriteAuditAsync(new WriteAuditRequest
                {
                    EntityName = "customer_pieces",
                    EntityId = result.Piece!.Id.ToString("D"),
                    Action = "deliver",
                    ActorUserName = auth.UserName,
                    Reason = "Customer piece delivery confirmed.",
                    AfterJson = $"{{\"customerId\":\"{id}\",\"pieceId\":\"{pieceId}\",\"pieceName\":\"{result.Piece.PieceName.Replace("\\", "\\\\")}\",\"pageNumber\":\"{result.Piece.PageNumber.Replace("\\", "\\\\")}\",\"deliveredAt\":\"{result.Piece.DeliveredAt:O}\"}}"
                });

                try
                {
                    await messagingAutomation.QueueCustomerPieceDeliveryNotificationAsync(
                        id,
                        idempotencyKey!,
                        result.DeliveredCount,
                        cancellationToken);
                }
                catch
                {
                }
            }

            return Results.Ok(new
            {
                result.IsSuccess,
                result.ResultCode,
                result.Message,
                Piece = result.Piece is null ? null : new
                {
                    result.Piece.Id,
                    result.Piece.BatchId,
                    result.Piece.CustomerId,
                    result.Piece.OperationDate,
                    result.Piece.PieceName,
                    result.Piece.PageNumber,
                    result.Piece.AppliedUnitPrice,
                    result.Piece.Currency,
                    result.Piece.Status,
                    result.Piece.IsDelivered,
                    result.Piece.DeliveredAt,
                    result.Piece.DeliveredBy,
                    result.Piece.CreatedAt
                }
            });
        });

        app.MapGet("/api/customers/{id:guid}/statement", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, [FromQuery] int year, [FromQuery] int month, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var financialAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerFinancialsReadPermission, false, cancellationToken);
            if (!financialAuth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new StatementOperationalService(dbContext);
            var summary = await service.GetCustomerStatementAsync(id, year, month);
            if (summary is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(summary);
        });

        app.MapGet("/api/customers/{id:guid}/statement/pdf", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, StatementPdfService pdfService, Guid id, [FromQuery] int year, [FromQuery] int month, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var financialAuth = await userSecurityService.AuthorizeAsync(httpContext, UserSecurityService.CustomerFinancialsReadPermission, false, cancellationToken);
            if (!financialAuth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var pdf = await pdfService.CreateCustomerStatementAsync(id, year, month, cancellationToken);
            if (pdf is null)
            {
                return Results.NotFound(new { Message = "Customer statement PDF could not be created." });
            }

            var bytes = await File.ReadAllBytesAsync(pdf.FilePath, cancellationToken);
            return Results.File(bytes, pdf.MimeType, pdf.FileName);
        });

        app.MapGet("/api/customers/{id:guid}/monthly-prices", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "customers.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var customer = await dbContext.Customers.AnyAsync(x => x.Id == id, cancellationToken);
            if (!customer)
            {
                return Results.NotFound();
            }

            var service = new CustomerOperationalService(dbContext);
            var prices = await service.GetMonthlyPricesAsync(id);
            return Results.Ok(prices.Select(x => new
            {
                x.Id,
                x.CustomerId,
                x.Year,
                x.Month,
                x.MonthlyRate,
                x.Currency,
                x.IsCurrent,
                x.CreatedAt,
                x.UpdatedAt
            }));
        });

        return app;
    }

    private static async Task<string> ResolveCustomerCurrencyAsync(YasinWorkshopDbContext dbContext, Guid customerId, DateTime operationDate, CancellationToken cancellationToken)
    {
        var monthlyPrice = await dbContext.CustomerMonthlyPrices
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.CustomerId == customerId &&
                x.Year == operationDate.Year &&
                x.Month == operationDate.Month,
                cancellationToken);
        if (!string.IsNullOrWhiteSpace(monthlyPrice?.Currency))
        {
            return monthlyPrice.Currency.Trim();
        }

        var batch = await dbContext.CustomerPieceBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.CustomerId == customerId &&
                x.Year == operationDate.Year &&
                x.Month == operationDate.Month,
                cancellationToken);
        return string.IsNullOrWhiteSpace(batch?.Currency) ? string.Empty : batch.Currency.Trim();
    }

    private static async Task<(bool IsAuthorized, string UserName)> AuthorizeAsync(
        HttpContext httpContext,
        YasinWorkshopDbContext dbContext,
        UserSecurityService userSecurityService,
        string requiredPermission,
        CancellationToken cancellationToken)
    {
        var screenKey = requiredPermission switch
        {
            "revenue.read" => "revenue",
            "statements.read" => "statements_messages",
            _ => "customers"
        };

        return await userSecurityService.AuthorizeAsync(httpContext, screenKey, false, cancellationToken);
    }

    public sealed record UpdateCustomerRequest
    {
        public string? Name { get; init; }
        public string? ContactName { get; init; }
        public string? Phone { get; init; }
        public string? WhatsApp { get; init; }
        public string? Email { get; init; }
        public string? RelationshipType { get; init; }
        public string? DeliveryLocation { get; init; }
        public string? Status { get; init; }
        public bool? IsArchived { get; init; }
        public string? Notes { get; init; }
    }

    public sealed record CustomerMonthlyPriceInput
    {
        public int Year { get; init; }
        public int Month { get; init; }
        public decimal MonthlyRate { get; init; }
        public string? Currency { get; init; }
    }

    public sealed record DeliverCustomerPieceInput
    {
        public string? IdempotencyKey { get; init; }
    }

    public sealed record CorrectCustomerPieceInput
    {
        public string OriginalPieceName { get; init; } = string.Empty;
        public string OriginalPageNumber { get; init; } = string.Empty;
        public string ExpectedVersion { get; init; } = string.Empty;
        public string PieceName { get; init; } = string.Empty;
        public string PageNumber { get; init; } = string.Empty;
        public string Reason { get; init; } = string.Empty;
        public string IdempotencyKey { get; init; } = string.Empty;
    }

    public sealed record DeliverCustomerPiecesInput
    {
        public List<Guid> PieceIds { get; init; } = new();
        public string? IdempotencyKey { get; init; }
    }

    public sealed record CreateCustomerPaymentInput
    {
        public DateTime OperationDate { get; init; }
        public decimal Amount { get; init; }
        public string? PaymentMethod { get; init; }
        public string? Reference { get; init; }
        public string? Notes { get; init; }
        public string? IdempotencyKey { get; init; }
    }

    public sealed record CorrectCustomerPaymentInput
    {
        public string ExpectedVersion { get; init; } = string.Empty;
        public decimal Amount { get; init; }
        public string? PaymentMethod { get; init; }
        public string? Reference { get; init; }
        public string? Notes { get; init; }
        public string Reason { get; init; } = string.Empty;
        public string IdempotencyKey { get; init; } = string.Empty;
    }

    public sealed record CreateCustomerPieceBatchInput
    {
        public Guid? BatchId { get; init; }
        public DateTime OperationDate { get; init; }
        public string? IdempotencyKey { get; init; }
        public string? Notes { get; init; }
        public List<CreateCustomerPieceInput> Pieces { get; init; } = new();
    }

    public sealed record CreateCustomerPieceInput
    {
        public Guid? PieceId { get; init; }
        public string PieceName { get; init; } = string.Empty;
        public string PageNumber { get; init; } = string.Empty;
    }
}
