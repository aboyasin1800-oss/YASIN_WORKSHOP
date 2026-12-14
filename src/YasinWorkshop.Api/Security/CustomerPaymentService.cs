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

public sealed class CustomerPaymentService
{
    public const string OperationScope = "customer-payment";

    private readonly YasinWorkshopDbContext _dbContext;

    public CustomerPaymentService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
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

        var postedPostings = await _dbContext.FinancialPostings
            .AsNoTracking()
            .Where(x =>
                x.SourceType == "Customer" &&
                x.SourceReference == request.CustomerId.ToString("D") &&
                x.Status == "Posted")
            .ToListAsync(cancellationToken);

        var debits = postedPostings
            .Where(x => x.Direction.Equals("Debit", StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.Amount);
        var credits = postedPostings
            .Where(x => x.Direction.Equals("Credit", StringComparison.OrdinalIgnoreCase))
            .Sum(x => x.Amount);
        var remaining = decimal.Round(debits - credits, 4, MidpointRounding.AwayFromZero);

        if (amount > remaining)
        {
            return Failed("overpayment", $"Customer payment exceeds the remaining balance of {remaining:N2} {YasinWorkshopCurrency.DisplayName}.");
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
