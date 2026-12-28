using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record CreateCustomerPaymentRequest
{
    public Guid CustomerId { get; init; }
    public DateTime OperationDate { get; init; }
    public decimal Amount { get; init; }
    public string? PaymentMethod { get; init; }
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string? IdempotencyKey { get; init; }
    public string? CreatedBy { get; init; }
}

public sealed record CustomerPaymentResult
{
    public bool IsSuccess { get; init; }
    public string ResultCode { get; init; } = "ok";
    public string Message { get; init; } = string.Empty;
    public FinancialPosting? Payment { get; init; }
}

public sealed record CorrectCustomerPaymentRequest
{
    public Guid CustomerId { get; init; }
    public Guid PaymentId { get; init; }
    public string ExpectedVersion { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string? PaymentMethod { get; init; }
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string ActorUserName { get; init; } = string.Empty;
    public string IdempotencyKey { get; init; } = string.Empty;
}

public sealed record CustomerPaymentCorrectionState
{
    public decimal Amount { get; init; }
    public string? PaymentMethod { get; init; }
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string Version { get; init; } = string.Empty;
}

public sealed class CustomerPaymentService
{
    public const string OperationScope = "customer-payment";

    private readonly YasinWorkshopDbContext _dbContext;

    public CustomerPaymentService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CustomerPaymentCorrectionState> ReadCorrectionStateAsync(FinancialPosting payment, CancellationToken cancellationToken = default)
    {
        var entityId = payment.Id.ToString("D");
        var latest = await _dbContext.AuditLogs.AsNoTracking()
            .Where(item => item.EntityName == "customer_payments" && item.Action == "correct" && item.EntityId == entityId)
            .OrderByDescending(item => item.OperationTime).ThenByDescending(item => item.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is null)
        {
            return new CustomerPaymentCorrectionState
            {
                Amount = payment.Amount, PaymentMethod = payment.PaymentMethod, Reference = payment.Reference,
                Notes = payment.Notes, Version = payment.Id.ToString("D")
            };
        }
        using var snapshot = JsonDocument.Parse(latest.AfterJson!);
        return new CustomerPaymentCorrectionState
        {
            Amount = snapshot.RootElement.GetProperty("Amount").GetDecimal(),
            PaymentMethod = snapshot.RootElement.GetProperty("PaymentMethod").GetString(),
            Reference = snapshot.RootElement.GetProperty("Reference").GetString(),
            Notes = snapshot.RootElement.GetProperty("Notes").GetString(), Version = latest.Id.ToString("D")
        };
    }

    public async Task<CustomerPaymentResult> CorrectAsync(CorrectCustomerPaymentRequest request, CancellationToken cancellationToken = default)
    {
        const string scope = "customer-payment-correction";
        var key = request.IdempotencyKey?.Trim() ?? string.Empty;
        var actor = request.ActorUserName?.Trim() ?? string.Empty;
        var reason = request.Reason?.Trim() ?? string.Empty;
        var paymentMethod = NormalizeOptional(request.PaymentMethod);
        var reference = NormalizeOptional(request.Reference);
        var notes = NormalizeOptional(request.Notes);
        var amount = decimal.Round(request.Amount, 4, MidpointRounding.AwayFromZero);
        if (key.Length is 0 or > 128 || actor.Length is 0 or > 128 || reason.Length is 0 or > 512 ||
            paymentMethod?.Length > 64 || reference?.Length > 128 || string.IsNullOrWhiteSpace(request.ExpectedVersion) ||
            amount <= 0m || amount > 99999999999999.9999m)
            return Failed("invalid-request", "Invalid correction request.");
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            request.CustomerId, request.PaymentId, request.ExpectedVersion, amount, paymentMethod, reference, notes, reason, actor
        }))));
        var strategy = _dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            _dbContext.ChangeTracker.Clear();
            await using var transaction = _dbContext.Database.IsRelational()
                ? await _dbContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
                : null;
            var replay = await _dbContext.IdempotencyKeys.FirstOrDefaultAsync(item => item.OperationScope == scope && item.IdempotencyKeyValue == key, cancellationToken);
            if (replay is not null)
            {
                if (!string.Equals(replay.RequestHash, fingerprint, StringComparison.Ordinal)) return Failed("conflict", "Idempotency key conflict.");
                var existing = await _dbContext.FinancialPostings.AsNoTracking().FirstOrDefaultAsync(item =>
                    item.Id == request.PaymentId && item.SourceType == "Customer" && item.SourceReference == request.CustomerId.ToString("D") && item.PostingType == "CustomerPayment", cancellationToken);
                return existing is null ? Failed("not-found", "Payment not found.") : new CustomerPaymentResult { IsSuccess = true, ResultCode = "idempotent-replay", Payment = existing };
            }
            var customerId = request.CustomerId.ToString("D");
            var payment = await _dbContext.FinancialPostings.AsNoTracking().FirstOrDefaultAsync(item =>
                item.Id == request.PaymentId && item.SourceType == "Customer" && item.SourceReference == customerId &&
                item.PostingType == "CustomerPayment" && item.Status == "Posted", cancellationToken);
            if (payment is null) return Failed("not-found", "Payment not found.");
            var current = await ReadCorrectionStateAsync(payment, cancellationToken);
            if (!string.Equals(current.Version, request.ExpectedVersion, StringComparison.Ordinal)) return Failed("conflict", "Payment has changed.");
            var now = DateTime.UtcNow;
            var lastOperation = await _dbContext.AuditLogs.AsNoTracking().Where(item => item.EntityName == "customer_payments" && item.Action == "correct" && item.EntityId == payment.Id.ToString("D"))
                .OrderByDescending(item => item.OperationTime).Select(item => (DateTime?)item.OperationTime).FirstOrDefaultAsync(cancellationToken);
            if (lastOperation.HasValue && now <= lastOperation.Value) now = lastOperation.Value.AddTicks(1);
            var difference = decimal.Round(amount - current.Amount, 4, MidpointRounding.AwayFromZero);
            if (difference != 0m)
            {
                _dbContext.FinancialPostings.Add(new FinancialPosting
                {
                    Id = Guid.NewGuid(), PostingType = "CustomerPaymentCorrection", SourceType = "Customer", SourceReference = customerId,
                    OperationDate = now.Date, Year = now.Year, Month = now.Month, Amount = Math.Abs(difference),
                    Direction = difference > 0m ? "Credit" : "Debit", Status = "Posted", ReversalReference = payment.Id.ToString("D"),
                    PaymentMethod = paymentMethod, Reference = reference, Notes = reason, CreatedBy = actor,
                    IdempotencyKey = key, CreatedAt = now
                });
            }
            var auditId = Guid.NewGuid();
            _dbContext.AuditLogs.Add(new AuditLog
            {
                Id = auditId, EntityName = "customer_payments", EntityId = payment.Id.ToString("D"), Action = "correct",
                ActorUserName = actor, Reason = reason, BeforeJson = JsonSerializer.Serialize(current),
                AfterJson = JsonSerializer.Serialize(new { Amount = amount, PaymentMethod = paymentMethod, Reference = reference, Notes = notes }),
                OperationTime = now
            });
            _dbContext.IdempotencyKeys.Add(new IdempotencyKey
            {
                Id = Guid.NewGuid(), OperationScope = scope, IdempotencyKeyValue = key, RequestHash = fingerprint,
                Status = "Completed", ResponsePayload = payment.Id.ToString("D"), CreatedAt = now
            });
            await _dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null) await transaction.CommitAsync(cancellationToken);
            return new CustomerPaymentResult { IsSuccess = true, ResultCode = "corrected", Payment = payment };
        });
    }

    public async Task<CustomerPaymentResult> CreateAsync(
        CreateCustomerPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        var idempotencyKey = request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Failed("invalid-request", "IdempotencyKey is required.");
        }

        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == request.CustomerId, cancellationToken);
        if (customer is null)
        {
            return Failed("customer-not-found", "Customer was not found.");
        }

        if (customer.IsArchived || !IsActiveStatus(customer.Status))
        {
            return Failed("customer-inactive", "Inactive or archived customers cannot receive payments.");
        }

        if (request.Amount <= 0m)
        {
            return Failed("invalid-amount", "Customer payment amount must be greater than zero.");
        }

        var amount = decimal.Round(request.Amount, 4, MidpointRounding.AwayFromZero);
        var operationDate = request.OperationDate == default
            ? DateTime.UtcNow.Date
            : request.OperationDate.Date;

        var existing = await _dbContext.FinancialPostings
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.PostingType == "CustomerPayment" &&
                x.IdempotencyKey == idempotencyKey,
                cancellationToken);
        if (existing is not null)
        {
            var sameCustomer = string.Equals(existing.SourceReference, request.CustomerId.ToString("D"), StringComparison.OrdinalIgnoreCase);
            var sameAmount = existing.Amount == amount;
            var sameOperationDate = existing.OperationDate.Date == operationDate;
            var samePaymentMethod = string.Equals(existing.PaymentMethod, NormalizeOptional(request.PaymentMethod), StringComparison.Ordinal);
            var sameReference = string.Equals(existing.Reference, NormalizeOptional(request.Reference), StringComparison.Ordinal);
            var sameNotes = string.Equals(existing.Notes, NormalizeOptional(request.Notes), StringComparison.Ordinal);
            if (!sameCustomer || !sameAmount || !sameOperationDate || !samePaymentMethod || !sameReference || !sameNotes)
            {
                return Failed("conflict", "The idempotency key was already used with a different customer payment.");
            }

            return new CustomerPaymentResult
            {
                IsSuccess = true,
                ResultCode = "idempotent-replay",
                Message = "Customer payment replayed.",
                Payment = existing
            };
        }

        var now = DateTime.UtcNow;
        var posting = new FinancialPosting
        {
            Id = Guid.NewGuid(),
            PostingType = "CustomerPayment",
            SourceType = "Customer",
            SourceReference = request.CustomerId.ToString("D"),
            OperationDate = operationDate,
            Year = operationDate.Year,
            Month = operationDate.Month,
            Amount = amount,
            Direction = "Credit",
            Status = "Posted",
            ReversalReference = null,
            PaymentMethod = NormalizeOptional(request.PaymentMethod),
            Reference = NormalizeOptional(request.Reference),
            Notes = NormalizeOptional(request.Notes),
            CreatedBy = NormalizeOptional(request.CreatedBy) ?? "system",
            IdempotencyKey = idempotencyKey,
            CreatedAt = now
        };

        _dbContext.FinancialPostings.Add(posting);
        _dbContext.IdempotencyKeys.Add(new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = OperationScope,
            IdempotencyKeyValue = idempotencyKey,
            RequestHash = JsonSerializer.Serialize(new
            {
                customerId = request.CustomerId,
                operationDate,
                amount,
                paymentMethod = posting.PaymentMethod,
                reference = posting.Reference,
                notes = posting.Notes
            }),
            Status = "Completed",
            ResponsePayload = JsonSerializer.Serialize(new
            {
                paymentId = posting.Id,
                customerId = posting.SourceReference,
                operationDate = posting.OperationDate,
                amount = posting.Amount
            }),
            CreatedAt = now
        });

        await _dbContext.SaveChangesAsync(cancellationToken);

        return new CustomerPaymentResult
        {
            IsSuccess = true,
            ResultCode = "created",
            Message = "Customer payment posted successfully.",
            Payment = posting
        };
    }

    public async Task<List<FinancialPosting>> ListAsync(
        Guid customerId,
        CancellationToken cancellationToken = default)
    {
        return await _dbContext.FinancialPostings
            .AsNoTracking()
            .Where(x =>
                x.SourceType == "Customer" &&
                x.SourceReference == customerId.ToString("D") &&
                x.PostingType == "CustomerPayment" &&
                x.Status == "Posted")
            .OrderByDescending(x => x.OperationDate)
            .ThenByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    private static bool IsActiveStatus(string? status)
    {
        return CustomerStatusPolicy.IsActive(status);
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static CustomerPaymentResult Failed(string code, string message)
    {
        return new CustomerPaymentResult
        {
            IsSuccess = false,
            ResultCode = code,
            Message = message
        };
    }
}
