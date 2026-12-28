using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public interface IEmployeeClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemEmployeeClock : IEmployeeClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public sealed record CreateEmployeeMonthlyCompensationRequest
{
    public Guid EmployeeId { get; init; }
    public int Year { get; init; }
    public int Month { get; init; }
    public string CompensationType { get; init; } = "Piece";
    public decimal Amount { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public string? Notes { get; init; }
}

public sealed record CreateEmployeeProductionRequest
{
    public Guid EmployeeId { get; init; }
    public DateTime OperationDate { get; init; }
    public decimal Quantity { get; init; }
    public decimal ResolvedUnitRate { get; init; }
    public string CreatedBy { get; init; } = "system";
    public string? Notes { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed record CorrectEmployeeProductionRequest
{
    public Guid EmployeeId { get; init; }
    public Guid ProductionId { get; init; }
    public string ExpectedVersion { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public string? Notes { get; init; }
    public string? Reason { get; init; }
    public string ActorUserName { get; init; } = string.Empty;
    public bool IsPrivileged { get; init; }
    public string IdempotencyKey { get; init; } = string.Empty;
}

public sealed record CreateEmployeeExpenseRequest
{
    public Guid EmployeeId { get; init; }
    public DateTime OperationDate { get; init; }
    public decimal Amount { get; init; }
    public string CreatedBy { get; init; } = "system";
    public string? Notes { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed record UpdateEmployeeExpenseRequest
{
    public Guid ExpenseId { get; init; }
    public DateTime? OperationDate { get; init; }
    public decimal? Amount { get; init; }
    public string? CreatedBy { get; init; }
    public string? Reason { get; init; }
    public bool AcceptedByPrivilege { get; init; }
    public string? Notes { get; init; }
}

public sealed record CreateEmployeeSettlementRequest
{
    public Guid EmployeeId { get; init; }
    public DateTime SettlementDate { get; init; }
    public decimal Amount { get; init; }
    public string CreatedBy { get; init; } = "system";
    public string? Notes { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed record EmployeeFinancialActionResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public EmployeeMonthlyCompensation? Compensation { get; init; }
    public EmployeeProductionEntry? Production { get; init; }
    public EmployeeExpense? Expense { get; init; }
    public EmployeeSettlement? Settlement { get; init; }
}

public sealed record EmployeeProductionEntrySummary
{
    public Guid Id { get; init; }
    public DateTime OperationDate { get; init; }
    public decimal Quantity { get; init; }
    public decimal ResolvedUnitRate { get; init; }
    public decimal CalculatedAmount { get; init; }
    public string? Notes { get; init; }
    public DateTime FirstSavedAt { get; init; }
    public string Version { get; init; } = string.Empty;
    public bool IsCorrected { get; init; }
}

public sealed record EmployeeExpenseEntrySummary
{
    public Guid Id { get; init; }
    public DateTime OperationDate { get; init; }
    public decimal Amount { get; init; }
    public string? Notes { get; init; }
}

public sealed record EmployeeEmploymentMovementSummary
{
    public Guid Id { get; init; }
    public DateTime OperationDate { get; init; }
    public decimal Amount { get; init; }
    public decimal? Quantity { get; init; }
}

public sealed record EmployeeEmploymentPeriodSummary
{
    public Guid Id { get; init; }
    public DateTime StartDate { get; init; }
    public DateTime? EndDate { get; init; }
    public decimal ProductionQuantity { get; init; }
    public decimal ProductionEarnings { get; init; }
    public decimal Expenses { get; init; }
    public decimal ProductionExpenseNet { get; init; }
    public IReadOnlyList<EmployeeEmploymentMovementSummary> ProductionEntries { get; init; } = Array.Empty<EmployeeEmploymentMovementSummary>();
    public IReadOnlyList<EmployeeEmploymentMovementSummary> ExpenseEntries { get; init; } = Array.Empty<EmployeeEmploymentMovementSummary>();
}

public sealed record EmployeeStatementSummary
{
    public Guid EmployeeId { get; init; }
    public int Year { get; init; }
    public int Month { get; init; }
    public decimal ProductionQuantity { get; init; }
    public decimal MonthlyNet { get; init; }
    public decimal AccountProductionQuantity { get; init; }
    public decimal AccountProductionEarnings { get; init; }
    public decimal AccountExpenseTotal { get; init; }
    public decimal AccountAdjustments { get; init; }
    public decimal AccountOutsidePeriodNet { get; init; }
    public bool AccountHasOutsidePeriodMovements { get; init; }
    public bool AccountPeriodValid { get; init; }
    public DateTime? AccountPeriodStart { get; init; }
    public DateTime? AccountPeriodEnd { get; init; }
    public decimal AccountBalance { get; init; }
    public decimal AccountTotalProductionQuantity { get; init; }
    public decimal AccountTotalProductionEarnings { get; init; }
    public decimal AccountTotalExpenses { get; init; }
    public IReadOnlyList<EmployeeEmploymentPeriodSummary> EmploymentPeriods { get; init; } = Array.Empty<EmployeeEmploymentPeriodSummary>();
    public int UnassignedProductionCount { get; init; }
    public int UnassignedExpenseCount { get; init; }
    public decimal UnassignedProductionExpenseNet { get; init; }
    public decimal ProductionEarnings { get; init; }
    public decimal MonthlySalaryEntitlement { get; init; }
    public decimal ExpenseTotal { get; init; }
    public decimal Settlements { get; init; }
    public decimal DebtCreated { get; init; }
    public decimal DebtRecovery { get; init; }
    public decimal OutstandingDebt { get; init; }
    public decimal OpeningBalance { get; init; }
    public decimal DerivedBalance { get; init; }
    public IReadOnlyList<EmployeeProductionEntrySummary> ProductionEntries { get; init; } = Array.Empty<EmployeeProductionEntrySummary>();
    public IReadOnlyList<EmployeeExpenseEntrySummary> ExpenseEntries { get; init; } = Array.Empty<EmployeeExpenseEntrySummary>();
}

public sealed class EmployeeFinancialService
{
    private readonly YasinWorkshopDbContext _dbContext;
    private readonly IEmployeeClock _clock;

    public EmployeeFinancialService(YasinWorkshopDbContext dbContext, IEmployeeClock? clock = null)
    {
        _dbContext = dbContext;
        _clock = clock ?? new SystemEmployeeClock();
    }

    public async Task<EmployeeFinancialActionResult> SetMonthlyCompensationAsync(
        Guid employeeId,
        int year,
        int month,
        string compensationType,
        decimal amount,
        string currency = YasinWorkshopCurrency.Code,
        string? notes = null)
    {
        if (year < 2000 || month is < 1 or > 12)
        {
            return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Year and month must be valid." };
        }

        if (amount < 0)
        {
            return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Amount cannot be negative." };
        }

        var normalizedType = (compensationType ?? string.Empty).Trim();
        if (!string.Equals(normalizedType, "Piece", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(normalizedType, "Salary", StringComparison.OrdinalIgnoreCase))
        {
            return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Compensation type must be Piece or Salary." };
        }

        var strategy = _dbContext.Database.CreateExecutionStrategy();
        var retry = false;
        return await strategy.ExecuteAsync(async () =>
        {
            if (retry) _dbContext.ChangeTracker.Clear();
            retry = true;
            await using var transaction = _dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction is null
                ? await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
                : null;
            var employee = await _dbContext.Employees.FirstOrDefaultAsync(x => x.Id == employeeId);
            if (employee is null)
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Employee was not found." };
            }

            var existing = await _dbContext.EmployeeMonthlyCompensations
                .FirstOrDefaultAsync(x => x.EmployeeId == employeeId && x.Year == year && x.Month == month);
            if (existing is not null)
            {
                existing.CompensationType = normalizedType;
                existing.Amount = amount;
                existing.Currency = YasinWorkshopCurrency.Normalize(currency);
                existing.IsCurrent = true;
                existing.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
                existing.UpdatedAt = _clock.UtcNow;
                await _dbContext.SaveChangesAsync();
                if (transaction is not null) await transaction.CommitAsync();
                return new EmployeeFinancialActionResult
                {
                    IsSuccess = true,
                    Message = "Compensation contract updated successfully.",
                    Compensation = existing
                };
            }

            var contract = new EmployeeMonthlyCompensation
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                Year = year,
                Month = month,
                CompensationType = normalizedType,
                Amount = amount,
                Currency = YasinWorkshopCurrency.Normalize(currency),
                IsCurrent = true,
                Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
                CreatedAt = _clock.UtcNow,
                UpdatedAt = _clock.UtcNow
            };
            _dbContext.EmployeeMonthlyCompensations.Add(contract);
            if (string.Equals(normalizedType, "Salary", StringComparison.OrdinalIgnoreCase))
                await RecoverOpenDebtAsync(employeeId, "monthly-compensation", contract.Amount, "system", contract.Id, contract.Year, contract.Month);
            await _dbContext.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return new EmployeeFinancialActionResult
            {
                IsSuccess = true,
                Message = "Compensation contract saved successfully.",
                Compensation = contract
            };
        });
    }

    public async Task<EmployeeMonthlyCompensation?> GetEffectiveCompensationAsync(Guid employeeId, int year, int month)
    {
        var exact = await _dbContext.EmployeeMonthlyCompensations
            .AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.Year == year && x.Month == month)
            .OrderByDescending(x => x.Year)
            .ThenByDescending(x => x.Month)
            .FirstOrDefaultAsync();

        if (exact is not null)
        {
            return exact;
        }

        var latest = await _dbContext.EmployeeMonthlyCompensations
            .AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && (x.Year < year || (x.Year == year && x.Month < month)))
            .OrderByDescending(x => x.Year)
            .ThenByDescending(x => x.Month)
            .FirstOrDefaultAsync();

        return latest;
    }

    public async Task<EmployeeFinancialActionResult> CreateProductionAsync(CreateEmployeeProductionRequest request)
    {
        var normalizedIdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim();
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            if (!string.IsNullOrWhiteSpace(normalizedIdempotencyKey))
            {
                var replay = await TryGetProductionReplayAsync(normalizedIdempotencyKey);
                if (replay is not null)
                {
                    return new EmployeeFinancialActionResult
                    {
                        IsSuccess = true,
                        Message = "replay",
                        Production = replay
                    };
                }
            }

            var employee = await _dbContext.Employees.FirstOrDefaultAsync(x => x.Id == request.EmployeeId);
            if (employee is null)
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Employee was not found." };
            }

            if (employee.IsArchived || !string.Equals(employee.Status?.Trim(), "Active", StringComparison.OrdinalIgnoreCase))
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Inactive or archived employees cannot create production entries." };
            }

            if (!string.Equals(employee.EmployeeType, "Piece", StringComparison.OrdinalIgnoreCase))
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Only Piece workers can create production entries." };
            }

            if (request.Quantity < 0)
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Quantity cannot be negative." };
            }

            var contract = await GetEffectiveCompensationAsync(employee.Id, request.OperationDate.Year, request.OperationDate.Month);
            if (contract is null)
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "No valid Piece unit rate exists for the operation month." };
            }
            if (!string.Equals(contract.CompensationType, "Piece", StringComparison.OrdinalIgnoreCase))
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "No valid Piece unit rate exists for the operation month." };
            }
            if (contract.Amount <= 0m)
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "The official Piece unit rate must be greater than zero." };
            }

            var now = _clock.UtcNow;
            var production = new EmployeeProductionEntry
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                OperationDate = request.OperationDate.Date,
                Quantity = request.Quantity,
                ResolvedUnitRate = contract.Amount,
                CalculatedAmount = request.Quantity * contract.Amount,
                FirstSavedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? "system" : request.CreatedBy.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
            };

            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction = null;
            var ownsTransaction = false;
            try
            {
                if (_dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction is null)
                {
                    transaction = await _dbContext.Database.BeginTransactionAsync();
                    ownsTransaction = true;
                }

                _dbContext.EmployeeProductionEntries.Add(production);
                if (!string.IsNullOrWhiteSpace(normalizedIdempotencyKey))
                {
                    await SaveIdempotencyRecordAsync("employee-production", normalizedIdempotencyKey, production.Id.ToString());
                }

                await RecoverOpenDebtAsync(employee.Id, "production", production.CalculatedAmount, production.CreatedBy, production.Id, production.OperationDate.Year, production.OperationDate.Month);
                await _dbContext.SaveChangesAsync();

                if (transaction is not null && ownsTransaction)
                {
                    await transaction.CommitAsync();
                }

                return new EmployeeFinancialActionResult
                {
                    IsSuccess = true,
                    Message = "Production entry created successfully.",
                    Production = production
                };
            }
            catch
            {
                if (transaction is not null && ownsTransaction)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
            finally
            {
                if (transaction is not null && ownsTransaction)
                {
                    await transaction.DisposeAsync();
                }
            }
        });
    }

    public static string ProductionVersion(EmployeeProductionEntry entry) =>
        (entry.UpdatedAt ?? entry.CreatedAt).Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public async Task<EmployeeFinancialActionResult> CorrectProductionAsync(CorrectEmployeeProductionRequest request)
    {
        const string scope = "employee-production-correction";
        var key = request.IdempotencyKey?.Trim() ?? string.Empty;
        var actor = request.ActorUserName?.Trim() ?? string.Empty;
        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        var quantity = decimal.Round(request.Quantity, 4, MidpointRounding.AwayFromZero);
        if (key.Length is 0 or > 128 || actor.Length is 0 or > 128 || reason?.Length > 512 ||
            string.IsNullOrWhiteSpace(request.ExpectedVersion) || quantity < 0m || quantity > 99999999999999.9999m)
            return new EmployeeFinancialActionResult { Message = "invalid-request" };
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            request.EmployeeId, request.ProductionId, request.ExpectedVersion, quantity, notes, reason, actor
        }))));
        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var transaction = _dbContext.Database.IsRelational()
                ? await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
                : null;
            var replay = await _dbContext.IdempotencyKeys.FirstOrDefaultAsync(item => item.OperationScope == scope && item.IdempotencyKeyValue == key);
            if (replay is not null)
            {
                if (replay.RequestHash != fingerprint) return new EmployeeFinancialActionResult { Message = "conflict" };
                var previous = await _dbContext.EmployeeProductionEntries.FirstOrDefaultAsync(item => item.Id == request.ProductionId && item.EmployeeId == request.EmployeeId);
                return previous is null ? new EmployeeFinancialActionResult { Message = "not-found" } :
                    new EmployeeFinancialActionResult { IsSuccess = true, Message = "replay", Production = previous };
            }
            var entry = await _dbContext.EmployeeProductionEntries.FirstOrDefaultAsync(item => item.Id == request.ProductionId && item.EmployeeId == request.EmployeeId);
            if (entry is null) return new EmployeeFinancialActionResult { Message = "not-found" };
            var source = entry.Id.ToString();
            if (await _dbContext.AuditLogs.AnyAsync(item => item.EntityName == "employee_production_entries" && item.EntityId == source && item.Action == "correct"))
                return new EmployeeFinancialActionResult { Message = "already-corrected" };
            if (ProductionVersion(entry) != request.ExpectedVersion) return new EmployeeFinancialActionResult { Message = "conflict" };
            var now = _clock.UtcNow;
            if (now - entry.FirstSavedAt > TimeSpan.FromHours(24) && (!request.IsPrivileged || reason is null))
                return new EmployeeFinancialActionResult { Message = "privilege-or-reason-required" };
            var calculated = decimal.Round(quantity * entry.ResolvedUnitRate, 4, MidpointRounding.AwayFromZero);
            if (calculated > 99999999999999.9999m) return new EmployeeFinancialActionResult { Message = "invalid-request" };
            if (await _dbContext.EmployeeSettlements.AnyAsync(item => item.EmployeeId == request.EmployeeId && item.Status == "Created"))
                return new EmployeeFinancialActionResult { Message = "financial-reconciliation-required" };
            var allocations = await _dbContext.EmployeeSettlementAllocations
                .Where(item => item.EmployeeId == request.EmployeeId && item.SourceType == "production" && item.SourceReference == source)
                .Select(item => item.Amount).ToListAsync();
            var allocated = allocations.Sum();
            var recoveries = await _dbContext.EmployeeDebtRecoveries.Include(item => item.Debt)
                .Where(item => item.EmployeeId == request.EmployeeId && item.SourceType == "production" && item.SourceReference == source).ToListAsync();
            var recoveryIds = recoveries.Select(item => item.Id).ToList();
            if (allocations.Any(amount => amount < 0m) ||
                recoveries.Any(item => item.Amount <= 0m) ||
                allocated + recoveries.Sum(item => item.Amount) > entry.CalculatedAmount ||
                await _dbContext.EmployeeDebtRecoveryReversals.AnyAsync(item => recoveryIds.Contains(item.RecoveryId)))
                return new EmployeeFinancialActionResult { Message = "financial-reconciliation-required" };
            var toReverse = Math.Max(0m, allocated + recoveries.Sum(item => item.Amount) - calculated);
            var plannedReversals = new List<(EmployeeDebtRecovery Recovery, decimal Amount)>();
            foreach (var recovery in recoveries.OrderByDescending(item => item.CreatedAt).ThenByDescending(item => item.Id))
            {
                var amount = Math.Min(toReverse, recovery.Amount);
                if (amount <= 0m) break;
                if (recovery.Debt.OutstandingAmount < 0m || recovery.Debt.OutstandingAmount + amount > recovery.Debt.Amount)
                    return new EmployeeFinancialActionResult { Message = "financial-reconciliation-required" };
                plannedReversals.Add((recovery, amount));
                toReverse -= amount;
            }
            foreach (var (recovery, amount) in plannedReversals)
            {
                _dbContext.EmployeeDebtRecoveryReversals.Add(new EmployeeDebtRecoveryReversal
                {
                    Id = Guid.NewGuid(), RecoveryId = recovery.Id, Amount = amount,
                    Reason = reason ?? "Production quantity correction", CreatedBy = actor, CreatedAt = now
                });
                recovery.Debt.OutstandingAmount += amount;
                recovery.Debt.Status = "Open";
                recovery.Debt.UpdatedAt = now;
            }
            var amountDelta = calculated - entry.CalculatedAmount;
            var before = JsonSerializer.Serialize(new { entry.Quantity, entry.CalculatedAmount, entry.Notes, entry.OperationDate, entry.FirstSavedAt, Version = ProductionVersion(entry) });
            entry.Quantity = quantity;
            entry.CalculatedAmount = calculated;
            entry.Notes = notes;
            var previousVersion = entry.UpdatedAt ?? entry.CreatedAt;
            entry.UpdatedAt = now > previousVersion ? now : previousVersion.AddTicks(1);
            _dbContext.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(), EntityName = "employee_production_entries", EntityId = source, Action = "correct",
                ActorUserName = actor, Reason = reason, BeforeJson = before,
                AfterJson = JsonSerializer.Serialize(new { entry.Quantity, entry.CalculatedAmount, AmountDelta = amountDelta, entry.Notes, entry.OperationDate, entry.FirstSavedAt, Version = ProductionVersion(entry) }),
                OperationTime = entry.UpdatedAt.Value
            });
            _dbContext.IdempotencyKeys.Add(new IdempotencyKey
            {
                Id = Guid.NewGuid(), OperationScope = scope, IdempotencyKeyValue = key, RequestHash = fingerprint,
                Status = "Completed", ResponsePayload = entry.Id.ToString(), CreatedAt = now
            });
            await _dbContext.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return new EmployeeFinancialActionResult { IsSuccess = true, Message = "corrected", Production = entry };
        });
    }

    public async Task<EmployeeFinancialActionResult> CreateExpenseAsync(CreateEmployeeExpenseRequest request)
    {
        var normalizedIdempotencyKey = string.IsNullOrWhiteSpace(request.IdempotencyKey) ? null : request.IdempotencyKey.Trim();
        var strategy = _dbContext.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();

            if (!string.IsNullOrWhiteSpace(normalizedIdempotencyKey))
            {
                var replay = await TryGetExpenseReplayAsync(normalizedIdempotencyKey);
                if (replay is not null)
                {
                    return new EmployeeFinancialActionResult
                    {
                        IsSuccess = true,
                        Message = "replay",
                        Expense = replay
                    };
                }
            }

            var employee = await _dbContext.Employees.FirstOrDefaultAsync(x => x.Id == request.EmployeeId);
            if (employee is null)
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Employee was not found." };
            }

            if (request.Amount < 0)
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Amount cannot be negative." };
            }

            var now = _clock.UtcNow;
            var expense = new EmployeeExpense
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                OperationDate = request.OperationDate.Date,
                Amount = request.Amount,
                FirstSavedAt = now,
                CreatedAt = now,
                UpdatedAt = now,
                CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? "system" : request.CreatedBy.Trim(),
                Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
            };

            Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction = null;
            var ownsTransaction = false;
            try
            {
                if (_dbContext.Database.IsRelational() && _dbContext.Database.CurrentTransaction is null)
                {
                    transaction = await _dbContext.Database.BeginTransactionAsync();
                    ownsTransaction = true;
                }

                _dbContext.EmployeeExpenses.Add(expense);
                if (!string.IsNullOrWhiteSpace(normalizedIdempotencyKey))
                {
                    await SaveIdempotencyRecordAsync("employee-expense", normalizedIdempotencyKey, expense.Id.ToString());
                }

                await _dbContext.SaveChangesAsync();

                if (transaction is not null && ownsTransaction)
                {
                    await transaction.CommitAsync();
                }

                return new EmployeeFinancialActionResult
                {
                    IsSuccess = true,
                    Message = "Expense recorded successfully.",
                    Expense = expense
                };
            }
            catch
            {
                if (transaction is not null && ownsTransaction)
                {
                    await transaction.RollbackAsync();
                }
                throw;
            }
            finally
            {
                if (transaction is not null && ownsTransaction)
                {
                    await transaction.DisposeAsync();
                }
            }
        });
    }

    private async Task SaveIdempotencyRecordAsync(string operationScope, string idempotencyKey, string responsePayload)
    {
        var existing = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x => x.OperationScope == operationScope && x.IdempotencyKeyValue == idempotencyKey);

        if (existing is not null)
        {
            existing.Status = "success";
            existing.ResponsePayload = responsePayload;
            existing.CreatedAt = existing.CreatedAt == default ? _clock.UtcNow : existing.CreatedAt;
            return;
        }

        _dbContext.IdempotencyKeys.Add(new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = operationScope,
            IdempotencyKeyValue = idempotencyKey,
            Status = "success",
            RequestHash = null,
            ResponsePayload = responsePayload,
            CreatedAt = _clock.UtcNow
        });

        await _dbContext.SaveChangesAsync();
    }

    private async Task<EmployeeProductionEntry?> TryGetProductionReplayAsync(string idempotencyKey)
    {
        var record = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x => x.OperationScope == "employee-production" && x.IdempotencyKeyValue == idempotencyKey);

        if (record is null || string.IsNullOrWhiteSpace(record.ResponsePayload))
        {
            return null;
        }

        if (!Guid.TryParse(record.ResponsePayload, out var productionId))
        {
            return null;
        }

        return await _dbContext.EmployeeProductionEntries.FirstOrDefaultAsync(x => x.Id == productionId);
    }

    private async Task<EmployeeExpense?> TryGetExpenseReplayAsync(string idempotencyKey)
    {
        var record = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x => x.OperationScope == "employee-expense" && x.IdempotencyKeyValue == idempotencyKey);

        if (record is null || string.IsNullOrWhiteSpace(record.ResponsePayload))
        {
            return null;
        }

        if (!Guid.TryParse(record.ResponsePayload, out var expenseId))
        {
            return null;
        }

        return await _dbContext.EmployeeExpenses.FirstOrDefaultAsync(x => x.Id == expenseId);
    }

    public async Task<EmployeeFinancialActionResult> UpdateExpenseAsync(UpdateEmployeeExpenseRequest request)
    {
        var expense = await _dbContext.EmployeeExpenses.FirstOrDefaultAsync(x => x.Id == request.ExpenseId);
        if (expense is null)
        {
            return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Expense was not found." };
        }

        var now = _clock.UtcNow;
        var windowElapsed = now - expense.FirstSavedAt;
        var withinWindow = windowElapsed <= TimeSpan.FromHours(24);
        if (!withinWindow && !request.AcceptedByPrivilege)
        {
            return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Expense updates are denied after 24 hours unless a privileged correction is approved." };
        }

        if (!withinWindow && request.AcceptedByPrivilege)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return new EmployeeFinancialActionResult { IsSuccess = false, Message = "A correction reason is required for privileged expense updates after 24 hours." };
            }
        }

        expense.OperationDate = (request.OperationDate ?? expense.OperationDate).Date;
        expense.Amount = request.Amount ?? expense.Amount;
        expense.UpdatedAt = now;
        expense.Notes = string.IsNullOrWhiteSpace(request.Notes) ? expense.Notes : request.Notes.Trim();

        await _dbContext.SaveChangesAsync();

        return new EmployeeFinancialActionResult
        {
            IsSuccess = true,
            Message = "Expense updated successfully.",
            Expense = expense
        };
    }

    public async Task<EmployeeFinancialActionResult> CreateSettlementAsync(CreateEmployeeSettlementRequest request)
    {
        if (request.Amount < 0)
        {
            return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Settlement amount cannot be negative." };
        }
        if (_dbContext.ChangeTracker.HasChanges())
        {
            return new EmployeeFinancialActionResult { Message = "financial-reconciliation-required" };
        }

        var settlementId = Guid.NewGuid();
        var strategy = _dbContext.Database.CreateExecutionStrategy();
        var retry = false;
        return await strategy.ExecuteAsync(() =>
        {
            if (retry) _dbContext.ChangeTracker.Clear();
            retry = true;
            return CreateSettlementCoreAsync(request, settlementId);
        });
    }

    public async Task<EmployeeFinancialActionResult> CancelPendingSettlementAsync(Guid employeeId, string? idempotencyKey)
    {
        const string scope = "employee-settlement";
        var key = idempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 256)
            return new EmployeeFinancialActionResult { Message = "invalid-request" };
        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var transaction = _dbContext.Database.IsRelational()
                ? await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
                : null;
            if (_dbContext.Database.IsSqlServer())
                await _dbContext.IdempotencyKeys.FromSqlInterpolated($"SELECT * FROM [idempotency_keys] WITH (UPDLOCK, HOLDLOCK) WHERE [OperationScope] = {scope} AND [IdempotencyKeyValue] = {key}")
                    .AsNoTracking().ToListAsync();
            var existing = await _dbContext.IdempotencyKeys.FirstOrDefaultAsync(item => item.OperationScope == scope && item.IdempotencyKeyValue == key);
            if (existing is not null)
                return existing.Status == "Cancelled" && existing.ResponsePayload == employeeId.ToString()
                    ? new EmployeeFinancialActionResult { IsSuccess = true, Message = "cancelled" }
                    : new EmployeeFinancialActionResult { Message = "settlement-already-recorded-or-key-conflict" };
            if (!await _dbContext.Employees.AnyAsync(item => item.Id == employeeId))
                return new EmployeeFinancialActionResult { Message = "Employee was not found." };
            _dbContext.IdempotencyKeys.Add(new IdempotencyKey
            {
                Id = Guid.NewGuid(), OperationScope = scope, IdempotencyKeyValue = key,
                Status = "Cancelled", ResponsePayload = employeeId.ToString(), CreatedAt = _clock.UtcNow
            });
            await _dbContext.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return new EmployeeFinancialActionResult { IsSuccess = true, Message = "cancelled" };
        });
    }

    private async Task<EmployeeFinancialActionResult> CreateSettlementCoreAsync(CreateEmployeeSettlementRequest request, Guid settlementId)
    {
        const string scope = "employee-settlement";
        var key = request.IdempotencyKey?.Trim();
        if (key?.Length > 256)
            return new EmployeeFinancialActionResult { Message = "invalid-request" };
        var fingerprint = string.IsNullOrEmpty(key) ? null : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            request.EmployeeId, SettlementDate = request.SettlementDate.Date, request.Amount,
            CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? "system" : request.CreatedBy.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
        }))));
        var currentTransaction = _dbContext.Database.CurrentTransaction;
        if (currentTransaction is not null && currentTransaction.GetDbTransaction().IsolationLevel != System.Data.IsolationLevel.Serializable)
        {
            return new EmployeeFinancialActionResult { Message = "financial-reconciliation-required" };
        }
        await using var transaction = _dbContext.Database.IsRelational() && currentTransaction is null
            ? await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
            : null;

        if (!string.IsNullOrEmpty(key))
        {
            if (_dbContext.Database.IsSqlServer())
                await _dbContext.IdempotencyKeys.FromSqlInterpolated($"SELECT * FROM [idempotency_keys] WITH (UPDLOCK, HOLDLOCK) WHERE [OperationScope] = {scope} AND [IdempotencyKeyValue] = {key}")
                    .AsNoTracking().ToListAsync();
            var existing = await _dbContext.IdempotencyKeys.FirstOrDefaultAsync(item => item.OperationScope == scope && item.IdempotencyKeyValue == key);
            if (existing is not null)
            {
                if (existing.Status == "Cancelled")
                    return new EmployeeFinancialActionResult { Message = "settlement-cancelled" };
                if (existing.RequestHash != fingerprint || !Guid.TryParse(existing.ResponsePayload, out var existingId))
                    return new EmployeeFinancialActionResult { Message = "conflict" };
                var previous = await _dbContext.EmployeeSettlements.FirstOrDefaultAsync(item => item.Id == existingId && item.EmployeeId == request.EmployeeId);
                return previous is null ? new EmployeeFinancialActionResult { Message = "financial-reconciliation-required" } :
                    new EmployeeFinancialActionResult { IsSuccess = true, Message = "replay", Settlement = previous };
            }
        }

        var employee = await _dbContext.Employees.FirstOrDefaultAsync(x => x.Id == request.EmployeeId);
        if (employee is null)
        {
            return new EmployeeFinancialActionResult { IsSuccess = false, Message = "Employee was not found." };
        }

        var settlement = new EmployeeSettlement
        {
            Id = settlementId,
            EmployeeId = employee.Id,
            SettlementDate = request.SettlementDate.Date,
            TotalAmount = request.Amount,
            Currency = YasinWorkshopCurrency.Code,
            Status = "Created",
            CreatedAt = _clock.UtcNow,
            UpdatedAt = _clock.UtcNow,
            CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy) ? "system" : request.CreatedBy.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim()
        };

        var payable = request.Amount;
        var positiveEntries = await _dbContext.EmployeeProductionEntries
            .AsNoTracking()
            .Where(x => x.EmployeeId == employee.Id)
            .OrderBy(x => x.OperationDate)
            .ThenBy(x => x.CreatedAt)
            .ToListAsync();
        var salaryEntries = await _dbContext.EmployeeMonthlyCompensations
            .AsNoTracking()
            .Where(item => item.EmployeeId == employee.Id && item.CompensationType == "Salary")
            .OrderBy(item => item.Year).ThenBy(item => item.Month).ThenBy(item => item.Id)
            .ToListAsync();
        var existingAllocations = await _dbContext.EmployeeSettlementAllocations
            .AsNoTracking()
            .Where(x => x.EmployeeId == employee.Id && (x.SourceType == "production" || x.SourceType == "monthly-compensation"))
            .ToListAsync();
        var recoveries = await _dbContext.EmployeeDebtRecoveries
            .AsNoTracking()
            .Where(x => x.EmployeeId == employee.Id && (x.SourceType == "production" || x.SourceType == "monthly-compensation"))
            .ToListAsync();
        var recoveryReversals = await _dbContext.EmployeeDebtRecoveryReversals.AsNoTracking()
            .Where(item => item.Recovery.EmployeeId == employee.Id && (item.Recovery.SourceType == "production" || item.Recovery.SourceType == "monthly-compensation"))
            .ToDictionaryAsync(item => item.RecoveryId, item => item.Amount);
        var sources = positiveEntries.Select(entry => (Type: "production", Reference: entry.Id.ToString(), Amount: entry.CalculatedAmount))
            .Concat(salaryEntries.Select(entry => (Type: "monthly-compensation", Reference: entry.Id.ToString(), Amount: entry.Amount))).ToList();
        var plannedAllocations = new List<(string Type, string Reference, decimal Amount)>();
        decimal Consumed(string sourceType, string sourceReference)
        {
            return existingAllocations.Where(item => item.SourceType == sourceType && string.Equals(item.SourceReference, sourceReference, StringComparison.OrdinalIgnoreCase)).Sum(item => item.Amount) +
                recoveries.Where(item => item.SourceType == sourceType && string.Equals(item.SourceReference, sourceReference, StringComparison.OrdinalIgnoreCase))
                    .Sum(item => item.Amount - recoveryReversals.GetValueOrDefault(item.Id));
        }
        var outstandingDebt = await _dbContext.EmployeeDebts
            .Where(item => item.EmployeeId == employee.Id && item.Status == "Open" && item.OutstandingAmount > 0)
            .SumAsync(item => (decimal?)item.OutstandingAmount) ?? 0m;
        var expenses = await _dbContext.EmployeeExpenses
            .Where(item => item.EmployeeId == employee.Id)
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var uncovered = expenses + outstandingDebt + sources.Sum(source => Math.Max(0m, Consumed(source.Type, source.Reference) - source.Amount));

        foreach (var source in sources)
        {
            if (payable <= 0)
            {
                break;
            }

            var available = Math.Max(0m, source.Amount - Consumed(source.Type, source.Reference));
            var offset = Math.Min(available, uncovered);
            uncovered -= offset;
            var allocated = Math.Min(available - offset, payable);
            if (allocated <= 0)
            {
                continue;
            }
            plannedAllocations.Add((source.Type, source.Reference, allocated));
            payable -= allocated;
        }

        _dbContext.EmployeeSettlements.Add(settlement);
        foreach (var (sourceType, sourceReference, allocated) in plannedAllocations)
        {
            _dbContext.EmployeeSettlementAllocations.Add(new EmployeeSettlementAllocation
            {
                Id = Guid.NewGuid(),
                SettlementId = settlement.Id,
                EmployeeId = employee.Id,
                SourceType = sourceType,
                SourceReference = sourceReference,
                Amount = allocated,
                AllocationDate = _clock.UtcNow.Date,
                CreatedAt = _clock.UtcNow,
                CreatedBy = settlement.CreatedBy,
                Notes = $"Allocation for {sourceType} {sourceReference}"
            });
        }

        if (payable > 0)
        {
            var debt = new EmployeeDebt
            {
                Id = Guid.NewGuid(),
                EmployeeId = employee.Id,
                Amount = payable,
                OutstandingAmount = payable,
                DebtType = "Shortfall",
                Status = "Open",
                CreatedAt = _clock.UtcNow,
                UpdatedAt = _clock.UtcNow,
                CreatedBy = settlement.CreatedBy,
                Reason = "Settlement shortfall created because available balance was insufficient."
            };

            _dbContext.EmployeeDebts.Add(debt);
        }

        settlement.Status = payable <= 0 ? "Settled" : "Partial";
        settlement.TotalAllocated = request.Amount - payable;
        settlement.UpdatedAt = _clock.UtcNow;
        if (!string.IsNullOrEmpty(key))
            _dbContext.IdempotencyKeys.Add(new IdempotencyKey
            {
                Id = Guid.NewGuid(), OperationScope = scope, IdempotencyKeyValue = key, RequestHash = fingerprint,
                Status = "Completed", ResponsePayload = settlement.Id.ToString(), CreatedAt = _clock.UtcNow
            });
        await _dbContext.SaveChangesAsync();
        if (transaction is not null) await transaction.CommitAsync();

        return new EmployeeFinancialActionResult
        {
            IsSuccess = true,
            Message = "Settlement recorded successfully.",
            Settlement = settlement
        };
    }

    public async Task<EmployeeStatementSummary?> GetStatementAsync(Guid employeeId, int year, int month)
    {
        if (year < 1900 || month is < 1 or > 12)
        {
            return null;
        }

        var employee = await _dbContext.Employees
            .AsNoTracking()
            .Where(x => x.Id == employeeId && !x.IsArchived)
            .Select(x => new { x.StartDate, x.EndDate })
            .FirstOrDefaultAsync();
        if (employee is null)
        {
            return null;
        }

        var productionEntries = await _dbContext.EmployeeProductionEntries
            .AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.OperationDate.Year == year && x.OperationDate.Month == month)
            .OrderBy(x => x.OperationDate)
            .ThenBy(x => x.CreatedAt)
            .ToListAsync();
        var production = productionEntries.Sum(x => x.CalculatedAmount);
        var productionIds = productionEntries.Select(item => item.Id.ToString()).ToList();
        var correctedProductionIds = await _dbContext.AuditLogs.AsNoTracking()
            .Where(item => item.EntityName == "employee_production_entries" && item.Action == "correct" && item.EntityId != null && productionIds.Contains(item.EntityId))
            .Select(item => item.EntityId).ToListAsync();
        var correctedProduction = correctedProductionIds.ToHashSet(StringComparer.OrdinalIgnoreCase);

        var salaryContracts = await _dbContext.EmployeeMonthlyCompensations
            .Where(x => x.EmployeeId == employeeId && x.Year == year && x.Month == month && x.CompensationType == "Salary")
            .ToListAsync();
        var salary = salaryContracts.Sum(x => x.Amount);

        var expenseEntries = await _dbContext.EmployeeExpenses
            .AsNoTracking()
            .Where(x => x.EmployeeId == employeeId && x.OperationDate.Year == year && x.OperationDate.Month == month)
            .OrderBy(x => x.OperationDate)
            .ThenBy(x => x.CreatedAt)
            .ToListAsync();
        var expenses = expenseEntries.Sum(x => x.Amount);

        var settlements = await _dbContext.EmployeeSettlementAllocations
            .Where(x => x.EmployeeId == employeeId && x.AllocationDate.Year == year && x.AllocationDate.Month == month)
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;

        var debtCreated = await _dbContext.EmployeeDebts
            .Where(x => x.EmployeeId == employeeId && x.CreatedAt.Year == year && x.CreatedAt.Month == month)
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;

        var debtRecovery = await _dbContext.EmployeeDebtRecoveries
            .Where(x => x.EmployeeId == employeeId && x.CreatedAt.Year == year && x.CreatedAt.Month == month)
            .SumAsync(x => (decimal?)x.Amount) ?? 0m;
        debtRecovery -= await _dbContext.EmployeeDebtRecoveryReversals
            .Where(item => item.Recovery.EmployeeId == employeeId && item.Recovery.CreatedAt.Year == year && item.Recovery.CreatedAt.Month == month)
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;

        var periodStart = new DateTime(year, month, 1);
        var priorProduction = await _dbContext.EmployeeProductionEntries
            .Where(item => item.EmployeeId == employeeId && item.OperationDate < periodStart)
            .SumAsync(item => (decimal?)item.CalculatedAmount) ?? 0m;
        var priorSalary = await _dbContext.EmployeeMonthlyCompensations
            .Where(item => item.EmployeeId == employeeId && item.CompensationType == "Salary" &&
                (item.Year < year || (item.Year == year && item.Month < month)))
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var priorExpenses = await _dbContext.EmployeeExpenses
            .Where(item => item.EmployeeId == employeeId && item.OperationDate < periodStart)
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var priorSettlements = await _dbContext.EmployeeSettlementAllocations
            .Where(item => item.EmployeeId == employeeId && item.AllocationDate < periodStart)
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var priorDebts = await _dbContext.EmployeeDebts
            .Where(item => item.EmployeeId == employeeId && item.CreatedAt < periodStart)
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var openingBalance = priorProduction + priorSalary - priorExpenses - priorSettlements - priorDebts;

        var outstandingDebt = await _dbContext.EmployeeDebts
            .Where(x => x.EmployeeId == employeeId && x.Status == "Open")
            .SumAsync(x => (decimal?)x.OutstandingAmount) ?? 0m;

        var derivedBalance = openingBalance + production + salary - expenses - settlements - debtCreated;
        var allProduction = _dbContext.EmployeeProductionEntries.AsNoTracking().Where(item => item.EmployeeId == employeeId);
        var allExpenses = _dbContext.EmployeeExpenses.AsNoTracking().Where(item => item.EmployeeId == employeeId);
        var startDate = employee.StartDate?.Date;
        var endDate = employee.EndDate?.Date;
        var periodValid = !startDate.HasValue || !endDate.HasValue || startDate <= endDate;
        var periodProduction = allProduction;
        var periodExpenses = allExpenses;
        if (periodValid && startDate.HasValue)
        {
            periodProduction = periodProduction.Where(item => item.OperationDate >= startDate.Value);
            periodExpenses = periodExpenses.Where(item => item.OperationDate >= startDate.Value);
        }
        if (periodValid && endDate.HasValue)
        {
            periodProduction = periodProduction.Where(item => item.OperationDate <= endDate.Value);
            periodExpenses = periodExpenses.Where(item => item.OperationDate <= endDate.Value);
        }
        var accountQuantity = await periodProduction.SumAsync(item => (decimal?)item.Quantity) ?? 0m;
        var accountProduction = await periodProduction.SumAsync(item => (decimal?)item.CalculatedAmount) ?? 0m;
        var accountExpenses = await periodExpenses.SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var totalProduction = await allProduction.SumAsync(item => (decimal?)item.CalculatedAmount) ?? 0m;
        var totalExpenses = await allExpenses.SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var hasOutsideMovements = periodValid &&
            (await allProduction.AnyAsync(item => (startDate.HasValue && item.OperationDate < startDate.Value) || (endDate.HasValue && item.OperationDate > endDate.Value)) ||
             await allExpenses.AnyAsync(item => (startDate.HasValue && item.OperationDate < startDate.Value) || (endDate.HasValue && item.OperationDate > endDate.Value)));
        var accountSalary = await _dbContext.EmployeeMonthlyCompensations
            .Where(item => item.EmployeeId == employeeId && item.CompensationType == "Salary")
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var accountSettlements = await _dbContext.EmployeeSettlementAllocations.Where(item => item.EmployeeId == employeeId)
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;
        var accountDebts = await _dbContext.EmployeeDebts.Where(item => item.EmployeeId == employeeId)
            .SumAsync(item => (decimal?)item.Amount) ?? 0m;

        var employmentPeriods = await _dbContext.EmployeeEmploymentPeriods.AsNoTracking()
            .Where(item => item.EmployeeId == employeeId).OrderBy(item => item.StartDate).ToListAsync();
        var allProductionMovements = await allProduction.OrderBy(item => item.OperationDate).ThenBy(item => item.CreatedAt)
            .Select(item => new EmployeeEmploymentMovementSummary { Id = item.Id, OperationDate = item.OperationDate, Amount = item.CalculatedAmount, Quantity = item.Quantity }).ToListAsync();
        var allExpenseMovements = await allExpenses.OrderBy(item => item.OperationDate).ThenBy(item => item.CreatedAt)
            .Select(item => new EmployeeEmploymentMovementSummary { Id = item.Id, OperationDate = item.OperationDate, Amount = item.Amount }).ToListAsync();
        var periodSummaries = employmentPeriods.Select(period =>
        {
            var periodProductionMovements = allProductionMovements.Where(item => item.OperationDate.Date >= period.StartDate.Date && (!period.EndDate.HasValue || item.OperationDate.Date <= period.EndDate.Value.Date)).ToList();
            var periodExpenseMovements = allExpenseMovements.Where(item => item.OperationDate.Date >= period.StartDate.Date && (!period.EndDate.HasValue || item.OperationDate.Date <= period.EndDate.Value.Date)).ToList();
            var productionAmount = periodProductionMovements.Sum(item => item.Amount);
            var expenseAmount = periodExpenseMovements.Sum(item => item.Amount);
            return new EmployeeEmploymentPeriodSummary
            {
                Id = period.Id,
                StartDate = period.StartDate,
                EndDate = period.EndDate,
                ProductionQuantity = periodProductionMovements.Sum(item => item.Quantity ?? 0m),
                ProductionEarnings = productionAmount,
                Expenses = expenseAmount,
                ProductionExpenseNet = productionAmount - expenseAmount,
                ProductionEntries = periodProductionMovements,
                ExpenseEntries = periodExpenseMovements
            };
        }).ToList();

        return new EmployeeStatementSummary
        {
            EmployeeId = employeeId,
            Year = year,
            Month = month,
            ProductionQuantity = productionEntries.Sum(item => item.Quantity),
            MonthlyNet = production - expenses,
            AccountProductionQuantity = accountQuantity,
            AccountProductionEarnings = accountProduction,
            AccountExpenseTotal = accountExpenses,
            AccountAdjustments = accountSalary - accountSettlements - accountDebts,
            AccountOutsidePeriodNet = totalProduction - accountProduction - totalExpenses + accountExpenses,
            AccountHasOutsidePeriodMovements = hasOutsideMovements,
            AccountPeriodValid = periodValid,
            AccountPeriodStart = startDate,
            AccountPeriodEnd = endDate,
            AccountBalance = totalProduction + accountSalary - totalExpenses - accountSettlements - accountDebts,
            AccountTotalProductionQuantity = allProductionMovements.Sum(item => item.Quantity ?? 0m),
            AccountTotalProductionEarnings = totalProduction,
            AccountTotalExpenses = totalExpenses,
            EmploymentPeriods = periodSummaries,
            UnassignedProductionCount = allProductionMovements.Count - periodSummaries.Sum(item => item.ProductionEntries.Count),
            UnassignedExpenseCount = allExpenseMovements.Count - periodSummaries.Sum(item => item.ExpenseEntries.Count),
            UnassignedProductionExpenseNet = totalProduction - totalExpenses - periodSummaries.Sum(item => item.ProductionExpenseNet),
            ProductionEarnings = production,
            MonthlySalaryEntitlement = salary,
            ExpenseTotal = expenses,
            Settlements = settlements,
            DebtCreated = debtCreated,
            DebtRecovery = debtRecovery,
            OutstandingDebt = outstandingDebt,
            OpeningBalance = openingBalance,
            DerivedBalance = derivedBalance,
            ProductionEntries = productionEntries.Select(x => new EmployeeProductionEntrySummary
            {
                Id = x.Id,
                OperationDate = x.OperationDate,
                Quantity = x.Quantity,
                ResolvedUnitRate = x.ResolvedUnitRate,
                CalculatedAmount = x.CalculatedAmount,
                Notes = x.Notes,
                FirstSavedAt = x.FirstSavedAt,
                Version = ProductionVersion(x),
                IsCorrected = correctedProduction.Contains(x.Id.ToString())
            }).ToList(),
            ExpenseEntries = expenseEntries.Select(x => new EmployeeExpenseEntrySummary
            {
                Id = x.Id,
                OperationDate = x.OperationDate,
                Amount = x.Amount,
                Notes = x.Notes
            }).ToList()
        };
    }

    private async Task RecoverOpenDebtAsync(Guid employeeId, string sourceType, decimal amount, string createdBy, Guid sourceId, int year, int month)
    {
        if (amount <= 0)
        {
            return;
        }

        var debtQuery = _dbContext.Database.IsSqlServer()
            ? _dbContext.EmployeeDebts.FromSqlInterpolated($"SELECT * FROM [employee_debts] WITH (UPDLOCK, HOLDLOCK) WHERE [EmployeeId] = {employeeId} AND [Status] = N'Open' AND [OutstandingAmount] > 0")
            : _dbContext.EmployeeDebts.Where(x => x.EmployeeId == employeeId && x.Status == "Open" && x.OutstandingAmount > 0);
        var openDebts = await debtQuery
            .OrderBy(x => x.CreatedAt)
            .ToListAsync();

        if (openDebts.Count == 0)
        {
            return;
        }

        foreach (var debt in openDebts)
        {
            if (amount <= 0)
            {
                break;
            }

            var used = Math.Min(amount, debt.OutstandingAmount);
            if (used <= 0)
            {
                continue;
            }

            var existingRecovery = await _dbContext.EmployeeDebtRecoveries.AnyAsync(x =>
                x.EmployeeId == employeeId && x.DebtId == debt.Id && x.SourceType == sourceType && x.SourceReference == sourceId.ToString());
            if (existingRecovery)
            {
                continue;
            }

            _dbContext.EmployeeDebtRecoveries.Add(new EmployeeDebtRecovery
            {
                Id = Guid.NewGuid(),
                EmployeeId = employeeId,
                DebtId = debt.Id,
                SourceType = sourceType,
                SourceReference = sourceId.ToString(),
                Amount = used,
                RecoveryDate = _clock.UtcNow.Date,
                CreatedAt = _clock.UtcNow,
                CreatedBy = createdBy,
                Notes = $"Automatic recovery for {sourceType}"
            });

            debt.OutstandingAmount -= used;
            debt.UpdatedAt = _clock.UtcNow;
            if (debt.OutstandingAmount <= 0)
            {
                debt.OutstandingAmount = 0;
                debt.Status = "Recovered";
            }

            amount -= used;
        }
    }
}
