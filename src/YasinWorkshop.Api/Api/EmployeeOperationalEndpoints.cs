using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Api.Api;

public static class EmployeeOperationalEndpoints
{
    public static WebApplication MapEmployeeOperationalEndpoints(this WebApplication app)
    {
        app.MapGet("/api/employees", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, string? search, string? status, string? type, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new EmployeeOperationalService(dbContext);
            var employees = await service.ListEmployeesAsync(search, status, type);

            var now = DateTime.UtcNow;
            var items = new List<object>();
            foreach (var employee in employees)
            {
                decimal? pieceUnitRate = null;
                if (string.Equals(employee.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase))
                {
                    var financialService = new EmployeeFinancialService(dbContext);
                    var contract = await financialService.GetEffectiveCompensationAsync(employee.Id, now.Year, now.Month);
                    if (contract is not null && string.Equals(contract.CompensationType, "Piece", StringComparison.OrdinalIgnoreCase))
                    {
                        pieceUnitRate = contract.Amount;
                    }
                }

                items.Add(new
                {
                    employee.Id,
                    employee.EmployeeCode,
                    employee.Name,
                    employee.Phone,
                    employee.WhatsApp,
                    employee.Email,
                    employee.EmployeeType,
                    employee.Status,
                    employee.IsArchived,
                    employee.StartDate,
                    employee.EndDate,
                    employee.Notes,
                    PieceUnitRate = pieceUnitRate,
                    employee.CreatedAt,
                    employee.UpdatedAt
                });
            }

            return Results.Ok(items);
        });

        app.MapGet("/api/employees/{id:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var employee = await dbContext.Employees
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

            if (employee is null)
            {
                return Results.NotFound();
            }

            decimal? pieceUnitRate = null;
            if (string.Equals(employee.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase))
            {
                var now = DateTime.UtcNow;
                var contract = await new EmployeeFinancialService(dbContext).GetEffectiveCompensationAsync(employee.Id, now.Year, now.Month);
                if (contract is not null && string.Equals(contract.CompensationType, "Piece", StringComparison.OrdinalIgnoreCase))
                {
                    pieceUnitRate = contract.Amount;
                }
            }

            return Results.Ok(new
            {
                employee.Id,
                employee.EmployeeCode,
                employee.Name,
                employee.Phone,
                employee.WhatsApp,
                employee.Email,
                employee.EmployeeType,
                employee.Status,
                employee.IsArchived,
                employee.StartDate,
                employee.EndDate,
                employee.Notes,
                PieceUnitRate = pieceUnitRate,
                employee.CreatedAt,
                employee.UpdatedAt
            });
        });

        app.MapPost("/api/employees", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CreateEmployeeRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            if (string.Equals(request.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase) &&
                (!request.PieceUnitRate.HasValue || request.PieceUnitRate.Value <= 0m))
            {
                return Results.BadRequest(new { Message = "Piece unit rate is required and must be greater than zero." });
            }

            var service = new EmployeeOperationalService(dbContext);
            var result = await service.CreateEmployeeAsync(request);
            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (string.Equals(request.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase) &&
                request.PieceUnitRate.HasValue && request.PieceUnitRate.Value > 0m)
            {
                var now = DateTime.UtcNow;
                var financialService = new EmployeeFinancialService(dbContext);
                await financialService.SetMonthlyCompensationAsync(
                    result.Employee!.Id,
                    now.Year,
                    now.Month,
                    "Piece",
                    request.PieceUnitRate.Value,
                    YasinWorkshopCurrency.Code,
                    "Official Piece unit rate from employee creation.");
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "employees",
                EntityId = result.Employee!.Id.ToString(),
                Action = "create",
                ActorUserName = auth.UserName,
                Reason = "Employee created via operational foundation workflow.",
                AfterJson = $"{{\"employeeCode\":\"{result.Employee.EmployeeCode}\",\"name\":\"{result.Employee.Name}\"}}"
            });

            return Results.Ok(new
            {
                result.Employee.Id,
                result.Employee.EmployeeCode,
                result.Employee.Name,
                result.Employee.Phone,
                result.Employee.WhatsApp,
                result.Employee.Email,
                result.Employee.EmployeeType,
                result.Employee.Status,
                result.Employee.IsArchived,
                result.Employee.StartDate,
                result.Employee.EndDate,
                result.Employee.Notes,
                PieceUnitRate = string.Equals(result.Employee.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase)
                    ? request.PieceUnitRate
                    : null,
                result.Employee.CreatedAt,
                result.Employee.UpdatedAt,
                result.Message
            });
        });

        app.MapPatch("/api/employees/{id:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid id, UpdateEmployeeRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var retryUpdate = false;
            return await dbContext.Database.CreateExecutionStrategy().ExecuteAsync<IResult>(async () =>
            {
            if (retryUpdate) dbContext.ChangeTracker.Clear();
            retryUpdate = true;
            await using var transaction = dbContext.Database.IsRelational() && dbContext.Database.CurrentTransaction is null
                ? await dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
                : null;
            var employee = dbContext.Database.IsSqlServer()
                ? await dbContext.Employees.FromSqlInterpolated($"SELECT * FROM [employees] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}").SingleOrDefaultAsync(cancellationToken)
                : await dbContext.Employees.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
            if (employee is null)
            {
                return Results.NotFound();
            }

            var beforeJson = $"{{\"employeeCode\":\"{employee.EmployeeCode}\",\"name\":\"{employee.Name}\",\"status\":\"{employee.Status}\"}}";

            if (request.StartDate.HasValue && employee.EndDate.HasValue && request.StartDate.Value.Date != employee.StartDate?.Date &&
                !string.IsNullOrWhiteSpace(request.EmployeeCode) && !string.Equals(request.EmployeeCode.Trim(), employee.EmployeeCode, StringComparison.Ordinal))
            {
                return Results.Conflict(new { Message = "Employee code cannot change during rehire." });
            }
            var datesResult = await new EmployeeOperationalService(dbContext).ApplyEmploymentDatesAsync(employee, request.StartDate, request.EndDate);
            if (!datesResult.IsSuccess)
            {
                return Results.Conflict(new { datesResult.Message });
            }

            employee.EmployeeCode = string.IsNullOrWhiteSpace(request.EmployeeCode) ? employee.EmployeeCode : request.EmployeeCode.Trim();
            employee.Name = string.IsNullOrWhiteSpace(request.Name) ? employee.Name : request.Name.Trim();
            employee.Phone = request.Phone is null ? employee.Phone : string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim();
            employee.WhatsApp = request.WhatsApp is null ? employee.WhatsApp : string.IsNullOrWhiteSpace(request.WhatsApp) ? null : request.WhatsApp.Trim();
            employee.Email = request.Email is null ? employee.Email : string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
            employee.EmployeeType = string.IsNullOrWhiteSpace(request.EmployeeType) ? employee.EmployeeType : request.EmployeeType.Trim();
            employee.Status = string.IsNullOrWhiteSpace(request.Status) ? employee.Status : request.Status.Trim();
            employee.IsArchived = request.IsArchived ?? employee.IsArchived;
            employee.Notes = request.Notes is null ? employee.Notes : string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
            employee.UpdatedAt = DateTime.UtcNow;

            await dbContext.SaveChangesAsync(cancellationToken);

            if (string.Equals(employee.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase) &&
                request.PieceUnitRate.HasValue && request.PieceUnitRate.Value > 0m)
            {
                var now = DateTime.UtcNow;
                var financialService = new EmployeeFinancialService(dbContext);
                await financialService.SetMonthlyCompensationAsync(
                    employee.Id,
                    now.Year,
                    now.Month,
                    "Piece",
                    request.PieceUnitRate.Value,
                    YasinWorkshopCurrency.Code,
                    "Official Piece unit rate from employee create/update.");
            }

            await userSecurityService.WriteAuditAsync(new WriteAuditRequest
            {
                EntityName = "employees",
                EntityId = employee.Id.ToString(),
                Action = "update",
                ActorUserName = auth.UserName,
                Reason = "Employee profile updated via operational workflow.",
                BeforeJson = beforeJson,
                AfterJson = $"{{\"employeeCode\":\"{employee.EmployeeCode}\",\"name\":\"{employee.Name}\",\"status\":\"{employee.Status}\"}}"
            });

            decimal? pieceUnitRate = null;
            if (string.Equals(employee.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase))
            {
                var now = DateTime.UtcNow;
                var contract = await new EmployeeFinancialService(dbContext).GetEffectiveCompensationAsync(employee.Id, now.Year, now.Month);
                pieceUnitRate = contract is not null ? contract.Amount : null;
            }

            if (transaction is not null)
                await transaction.CommitAsync(cancellationToken);
            return Results.Ok(new
            {
                employee.Id,
                employee.EmployeeCode,
                employee.Name,
                employee.Phone,
                employee.WhatsApp,
                employee.Email,
                employee.EmployeeType,
                employee.Status,
                employee.IsArchived,
                employee.StartDate,
                employee.EndDate,
                employee.Notes,
                PieceUnitRate = pieceUnitRate,
                employee.CreatedAt,
                employee.UpdatedAt,
                Message = "Employee updated successfully."
            });
            });
        });

        app.MapPost("/api/employee-sync/push", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, EmployeeSyncRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var syncService = new EmployeeSyncService(dbContext);
            var result = await syncService.ApplyEmployeeSyncAsync(request);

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
                        result.Employee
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

        app.MapGet("/api/employee-sync/pull", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, [FromQuery] string? fromVersion, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var syncService = new EmployeeSyncService(dbContext);
            var result = await syncService.PullEmployeeChangesAsync(fromVersion);
            return Results.Ok(result);
        });

        app.MapGet("/api/employees/{employeeId:guid}/effective-piece-rate", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, [FromQuery] int year, [FromQuery] int month, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var employee = await dbContext.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == employeeId && !x.IsArchived, cancellationToken);
            if (employee is null)
            {
                return Results.NotFound(new { Message = "Employee was not found." });
            }
            if (!string.Equals(employee.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { ResultCode = "not-piece-worker", Message = "Only Piece workers can create production entries." });
            }

            var service = new EmployeeFinancialService(dbContext);
            var contract = await service.GetEffectiveCompensationAsync(employeeId, year, month);
            if (contract is null || !string.Equals(contract.CompensationType, "Piece", StringComparison.OrdinalIgnoreCase) || contract.Amount <= 0m)
            {
                return Results.BadRequest(new { ResultCode = "piece-rate-missing", Message = "No valid Piece unit rate exists for the operation month." });
            }

            return Results.Ok(new
            {
                employeeId,
                year,
                month,
                compensationType = contract.CompensationType,
                unitRate = contract.Amount,
                currency = contract.Currency,
                contractId = contract.Id
            });
        });

        app.MapPost("/api/employees/{employeeId:guid}/production", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid employeeId, CreateEmployeeProductionRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new EmployeeFinancialService(dbContext);
            var result = await service.CreateProductionAsync(new CreateEmployeeProductionRequest
            {
                EmployeeId = employeeId,
                OperationDate = request.OperationDate,
                Quantity = request.Quantity,
                CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? auth.UserName : request.CreatedBy,
                Notes = request.Notes,
                IdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                    ? httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                    : request.IdempotencyKey
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await messagingAutomation.QueueEmployeeProductionNotificationAsync(result.Production!, cancellationToken);
                }
                catch
                {
                }
            }

            return Results.Ok(new
            {
                result.Message,
                Production = result.Production is null ? null : new
                {
                    result.Production.Id,
                    result.Production.EmployeeId,
                    result.Production.OperationDate,
                    result.Production.Quantity,
                    result.Production.ResolvedUnitRate,
                    result.Production.CalculatedAmount,
                    result.Production.FirstSavedAt,
                    result.Production.CreatedAt,
                    result.Production.UpdatedAt,
                    result.Production.CreatedBy,
                    result.Production.Notes
                },
                CreatedAt = result.Production?.CreatedAt,
                FirstSavedAt = result.Production?.FirstSavedAt
            });
        });

        app.MapGet("/api/employees/{employeeId:guid}/production", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, [FromQuery] int year, [FromQuery] int month, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.read", cancellationToken);
            if (!auth.IsAuthorized) return Results.Forbid();
            if (year < 1900 || month is < 1 or > 12) return Results.BadRequest();
            var statement = await new EmployeeFinancialService(dbContext).GetStatementAsync(employeeId, year, month);
            return statement is null ? Results.NotFound() : Results.Ok(statement.ProductionEntries);
        });

        app.MapPatch("/api/employees/{employeeId:guid}/production/{productionId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, Guid productionId, CorrectEmployeeProductionApiRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized) return Results.Forbid();
            if (!request.Quantity.HasValue) return Results.BadRequest(new { Message = "invalid-request" });
            var privileged = await CanOverrideProductionWindowAsync(httpContext, dbContext, userSecurityService, cancellationToken);
            var result = await new EmployeeFinancialService(dbContext).CorrectProductionAsync(new CorrectEmployeeProductionRequest
            {
                EmployeeId = employeeId, ProductionId = productionId, ExpectedVersion = request.ExpectedVersion,
                Quantity = request.Quantity.Value, Notes = request.Notes, Reason = request.Reason,
                ActorUserName = auth.UserName, IsPrivileged = privileged, IdempotencyKey = request.IdempotencyKey
            });
            if (!result.IsSuccess)
            {
                return result.Message switch
                {
                    "not-found" => Results.NotFound(new { result.Message }),
                    "conflict" or "financial-reconciliation-required" or "already-corrected" => Results.Conflict(new { result.Message }),
                    "privilege-or-reason-required" => Results.Json(new { result.Message }, statusCode: StatusCodes.Status403Forbidden),
                    _ => Results.BadRequest(new { result.Message })
                };
            }
            var entry = result.Production!;
            return Results.Ok(new
            {
                result.Message, entry.Id, entry.EmployeeId, entry.OperationDate, entry.Quantity,
                entry.ResolvedUnitRate, entry.CalculatedAmount, entry.FirstSavedAt, entry.Notes,
                Version = EmployeeFinancialService.ProductionVersion(entry), IsCorrected = true
            });
        });

        app.MapPost("/api/employees/{employeeId:guid}/expenses", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, MessagingAutomationService messagingAutomation, Guid employeeId, CreateEmployeeExpenseRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new EmployeeFinancialService(dbContext);
            var result = await service.CreateExpenseAsync(new CreateEmployeeExpenseRequest
            {
                EmployeeId = employeeId,
                OperationDate = request.OperationDate,
                Amount = request.Amount,
                CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? auth.UserName : request.CreatedBy,
                Notes = request.Notes,
                IdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                    ? httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                    : request.IdempotencyKey
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            if (!string.Equals(result.Message, "replay", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    await messagingAutomation.QueueEmployeeExpenseNotificationAsync(result.Expense!, cancellationToken);
                }
                catch
                {
                }
            }

            return Results.Ok(new
            {
                result.Message,
                Expense = result.Expense is null ? null : new
                {
                    result.Expense.Id,
                    result.Expense.EmployeeId,
                    result.Expense.OperationDate,
                    result.Expense.Amount,
                    result.Expense.FirstSavedAt,
                    result.Expense.CreatedAt,
                    result.Expense.UpdatedAt,
                    result.Expense.CreatedBy,
                    result.Expense.Notes
                },
                CreatedAt = result.Expense?.CreatedAt,
                FirstSavedAt = result.Expense?.FirstSavedAt
            });
        });

        app.MapPost("/api/employees/{employeeId:guid}/compensation", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, CreateEmployeeMonthlyCompensationApiRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new EmployeeFinancialService(dbContext);
            var result = await service.SetMonthlyCompensationAsync(
                employeeId,
                request.Year,
                request.Month,
                request.CompensationType,
                request.Amount,
                YasinWorkshopCurrency.Normalize(request.Currency),
                request.Notes);

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(new
            {
                result.Message,
                Compensation = result.Compensation is null ? null : new
                {
                    result.Compensation.Id,
                    result.Compensation.EmployeeId,
                    result.Compensation.Year,
                    result.Compensation.Month,
                    result.Compensation.CompensationType,
                    result.Compensation.Amount,
                    result.Compensation.Currency,
                    result.Compensation.IsCurrent,
                    result.Compensation.Notes
                }
            });
        });

        app.MapPatch("/api/employees/{employeeId:guid}/expenses/{expenseId:guid}", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, Guid expenseId, UpdateEmployeeExpenseApiRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var expense = await dbContext.EmployeeExpenses
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == expenseId && x.EmployeeId == employeeId, cancellationToken);
            if (expense is null)
            {
                return Results.NotFound();
            }

            var service = new EmployeeFinancialService(dbContext);
            var result = await service.UpdateExpenseAsync(new UpdateEmployeeExpenseRequest
            {
                ExpenseId = expenseId,
                OperationDate = request.OperationDate,
                Amount = request.Amount,
                CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? auth.UserName : request.CreatedBy,
                AcceptedByPrivilege = request.AcceptedByPrivilege,
                Reason = request.Reason,
                Notes = request.Notes
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(new
            {
                result.Message,
                Expense = result.Expense is null ? null : new
                {
                    result.Expense.Id,
                    result.Expense.EmployeeId,
                    result.Expense.OperationDate,
                    result.Expense.Amount,
                    result.Expense.FirstSavedAt,
                    result.Expense.UpdatedAt,
                    result.Expense.CreatedBy,
                    result.Expense.Notes
                }
            });
        });

        app.MapPost("/api/employees/{employeeId:guid}/settlements", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, CreateEmployeeSettlementApiRequest request, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var idempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey)
                ? httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault()
                : request.IdempotencyKey;
            if (string.IsNullOrWhiteSpace(idempotencyKey))
                return Results.BadRequest(new { Message = "IdempotencyKey is required." });

            var service = new EmployeeFinancialService(dbContext);
            var result = await service.CreateSettlementAsync(new CreateEmployeeSettlementRequest
            {
                EmployeeId = employeeId,
                SettlementDate = request.SettlementDate,
                Amount = request.Amount,
                CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? auth.UserName : request.CreatedBy,
                Notes = request.Notes,
                IdempotencyKey = idempotencyKey
            });

            if (!result.IsSuccess)
            {
                return Results.BadRequest(new { result.Message });
            }

            return Results.Ok(new
            {
                result.Message,
                Settlement = result.Settlement is null ? null : new
                {
                    result.Settlement.Id,
                    result.Settlement.EmployeeId,
                    result.Settlement.SettlementDate,
                    result.Settlement.TotalAmount,
                    result.Settlement.TotalAllocated,
                    result.Settlement.Currency,
                    result.Settlement.Status,
                    result.Settlement.Notes
                }
            });
        });

        app.MapPost("/api/employees/{employeeId:guid}/settlements/cancel-pending", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "employees.write", cancellationToken);
            if (!auth.IsAuthorized) return Results.Forbid();
            var key = httpContext.Request.Headers["Idempotency-Key"].FirstOrDefault();
            var result = await new EmployeeFinancialService(dbContext).CancelPendingSettlementAsync(employeeId, key);
            if (result.IsSuccess) return Results.Ok(new { result.Message });
            return result.Message == "settlement-already-recorded-or-key-conflict"
                ? Results.Conflict(new { result.Message })
                : Results.BadRequest(new { result.Message });
        });

        app.MapGet("/api/employees/{employeeId:guid}/statement", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, Guid employeeId, [FromQuery] int year, [FromQuery] int month, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "statements.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var service = new EmployeeFinancialService(dbContext);
            var summary = await service.GetStatementAsync(employeeId, year, month);
            if (summary is null)
            {
                return Results.NotFound();
            }

            return Results.Ok(summary);
        });

        app.MapGet("/api/employees/{employeeId:guid}/statement/pdf", async (HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, StatementPdfService pdfService, Guid employeeId, [FromQuery] int year, [FromQuery] int month, CancellationToken cancellationToken) =>
        {
            var auth = await AuthorizeAsync(httpContext, dbContext, userSecurityService, "statements.read", cancellationToken);
            if (!auth.IsAuthorized)
            {
                return Results.Forbid();
            }

            var pdf = await pdfService.CreateEmployeeStatementAsync(employeeId, year, month, cancellationToken);
            if (pdf is null)
            {
                return Results.NotFound(new { Message = "Employee statement PDF could not be created." });
            }

            var bytes = await File.ReadAllBytesAsync(pdf.FilePath, cancellationToken);
            return Results.File(bytes, pdf.MimeType, pdf.FileName);
        });

        return app;
    }

    private static async Task<bool> CanOverrideProductionWindowAsync(HttpContext httpContext, YasinWorkshopDbContext dbContext, UserSecurityService userSecurityService, CancellationToken cancellationToken)
    {
        var access = await userSecurityService.AuthorizeAsync(httpContext, "employees", false, cancellationToken);
        if (!access.IsAuthorized) return false;
        var owner = await userSecurityService.AuthorizeAsync(httpContext, null, true, cancellationToken);
        if (owner.IsAuthorized) return true;
        var value = httpContext.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var userId) && await dbContext.UserRoles.AnyAsync(userRole =>
            userRole.UserId == userId && userRole.Role.IsActive && userRole.Role.RolePermissions.Any(rolePermission =>
                rolePermission.Permission.IsActive && rolePermission.Permission.Code == "employees.production.correct.after24h"), cancellationToken);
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
            : "employees";

        return await userSecurityService.AuthorizeAsync(httpContext, screenKey, false, cancellationToken);
    }

    public sealed record CreateEmployeeMonthlyCompensationApiRequest
    {
        public int Year { get; init; }
        public int Month { get; init; }
        public string CompensationType { get; init; } = "Piece";
        public decimal Amount { get; init; }
        public string? Currency { get; init; }
        public string? Notes { get; init; }
        public decimal? PieceUnitRate { get; init; }
    }

    public sealed record UpdateEmployeeExpenseApiRequest
    {
        public DateTime? OperationDate { get; init; }
        public decimal? Amount { get; init; }
        public string? CreatedBy { get; init; }
        public bool AcceptedByPrivilege { get; init; }
        public string? Reason { get; init; }
        public string? Notes { get; init; }
    }

    public sealed record CorrectEmployeeProductionApiRequest
    {
        public string ExpectedVersion { get; init; } = string.Empty;
        public decimal? Quantity { get; init; }
        public string? Notes { get; init; }
        public string? Reason { get; init; }
        public string IdempotencyKey { get; init; } = string.Empty;
    }

    public sealed record CreateEmployeeSettlementApiRequest
    {
        public DateTime SettlementDate { get; init; }
        public decimal Amount { get; init; }
        public string? CreatedBy { get; init; }
        public string? Notes { get; init; }
        public string? IdempotencyKey { get; init; }
    }

    public sealed record UpdateEmployeeRequest
    {
        public string? EmployeeCode { get; init; }
        public string? Name { get; init; }
        public string? Phone { get; init; }
        public string? WhatsApp { get; init; }
        public string? Email { get; init; }
        public string? EmployeeType { get; init; }
        public string? Status { get; init; }
        public bool? IsArchived { get; init; }
        public DateTime? StartDate { get; init; }
        public DateTime? EndDate { get; init; }
        public string? Notes { get; init; }
        public decimal? PieceUnitRate { get; init; }
    }
}
