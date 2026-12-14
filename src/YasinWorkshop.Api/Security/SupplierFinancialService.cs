using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record SupplierInvoiceLineRequest
{
    public string Description { get; init; } = string.Empty;
    public decimal Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}

public sealed record CreateSupplierInvoiceRequest
{
    public Guid SupplierId { get; init; }
    public string InvoiceNumber { get; init; } = string.Empty;
    public DateTime OperationDate { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public List<SupplierInvoiceLineRequest> Lines { get; init; } = new();
    public string CreatedBy { get; init; } = "system";
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed record CreateSupplierPaymentRequest
{
    public Guid SupplierId { get; init; }
    public DateTime OperationDate { get; init; }
    public decimal Amount { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public string CreatedBy { get; init; } = "system";
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string? IdempotencyKey { get; init; }
}

public sealed record ReverseSupplierInvoiceRequest
{
    public Guid SupplierId { get; init; }
    public Guid InvoiceId { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string? ReversalReference { get; init; }
    public string CreatedBy { get; init; } = "system";
    public string? IdempotencyKey { get; init; }
}

public sealed record ReverseSupplierPaymentRequest
{
    public Guid SupplierId { get; init; }
    public Guid PaymentId { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string? ReversalReference { get; init; }
    public string CreatedBy { get; init; } = "system";
    public string? IdempotencyKey { get; init; }
}

public sealed record SupplierFinancialActionResult
{
    public bool IsSuccess { get; init; }
    public string Message { get; init; } = string.Empty;
    public SupplierInvoice? Invoice { get; init; }
    public SupplierPayment? Payment { get; init; }
}

public sealed record SupplierStatementLine
{
    public string EntryType { get; init; } = string.Empty;
    public Guid EntryId { get; init; }
    public DateTime OperationDate { get; init; }
    public DateTime CreatedAt { get; init; }
    public string Reference { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string Status { get; init; } = string.Empty;
    public decimal RunningBalance { get; init; }
}

public sealed record SupplierStatementInvoice
{
    public Guid Id { get; init; }
    public string InvoiceNumber { get; init; } = string.Empty;
    public string? Reference { get; init; }
    public DateTime OperationDate { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public decimal TotalAmount { get; init; }
    public string Status { get; init; } = string.Empty;
}

public sealed record SupplierStatementPayment
{
    public Guid Id { get; init; }
    public string? Reference { get; init; }
    public DateTime OperationDate { get; init; }
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public decimal Amount { get; init; }
    public string Status { get; init; } = string.Empty;
}

public sealed record SupplierStatementAllocation
{
    public Guid Id { get; init; }
    public Guid PaymentId { get; init; }
    public Guid InvoiceId { get; init; }
    public decimal Amount { get; init; }
    public DateTime AllocationDate { get; init; }
    public string Status { get; init; } = string.Empty;
}

public sealed record SupplierStatementSummary
{
    public Guid SupplierId { get; init; }
    public string SupplierCode { get; init; } = string.Empty;
    public string SupplierName { get; init; } = string.Empty;
    public string Currency { get; init; } = YasinWorkshopCurrency.Code;
    public decimal TotalInvoiced { get; init; }
    public decimal TotalPayments { get; init; }
    public decimal TotalAllocated { get; init; }
    public decimal OutstandingBalance { get; init; }
    public decimal SupplierCredit { get; init; }
    public decimal DerivedBalance { get; init; }
    public IReadOnlyList<SupplierStatementLine> Lines { get; init; } = Array.Empty<SupplierStatementLine>();
    public IReadOnlyList<SupplierStatementInvoice> Invoices { get; init; } = Array.Empty<SupplierStatementInvoice>();
    public IReadOnlyList<SupplierStatementPayment> Payments { get; init; } = Array.Empty<SupplierStatementPayment>();
    public IReadOnlyList<SupplierStatementAllocation> Allocations { get; init; } = Array.Empty<SupplierStatementAllocation>();
    public DateTime? FromOperationDate { get; init; }
    public DateTime? ToOperationDate { get; init; }
}

public sealed class SupplierFinancialService
{
    private readonly YasinWorkshopDbContext _dbContext;

    public SupplierFinancialService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<SupplierFinancialActionResult> CreateInvoiceAsync(CreateSupplierInvoiceRequest request)
    {
        var idempotencyKey = NormalizeIdempotencyKey(request.IdempotencyKey);
        if (idempotencyKey is null)
        {
            return Failed("IdempotencyKey is required.");
        }

        var replay = await TryGetInvoiceReplayAsync(idempotencyKey);
        if (replay is not null)
        {
            return new SupplierFinancialActionResult { IsSuccess = true, Message = "replay", Invoice = replay };
        }

        var supplier = await _dbContext.Suppliers.FirstOrDefaultAsync(x => x.Id == request.SupplierId);
        if (supplier is null)
        {
            return Failed("Supplier was not found.");
        }

        if (supplier.IsArchived || !IsActiveStatus(supplier.Status))
        {
            return Failed("Inactive or archived suppliers cannot receive new invoices.");
        }

        var invoiceNumber = request.InvoiceNumber?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(invoiceNumber) || invoiceNumber.Length > 64)
        {
            return Failed("A valid supplier invoice number is required.");
        }

        if (await _dbContext.SupplierInvoices.AnyAsync(x => x.SupplierId == request.SupplierId && x.InvoiceNumber == invoiceNumber))
        {
            return Failed("An invoice with this number already exists for the supplier.");
        }

        if (request.Lines is null || request.Lines.Count == 0)
        {
            return Failed("At least one invoice line is required.");
        }

        var now = DateTime.UtcNow;
        var operationDate = request.OperationDate == default ? now.Date : request.OperationDate.Date;
        var currency = NormalizeCurrency(request.Currency);

        var invoice = new SupplierInvoice
        {
            Id = Guid.NewGuid(),
            SupplierId = supplier.Id,
            InvoiceNumber = invoiceNumber,
            OperationDate = operationDate,
            Currency = currency,
            Status = "Posted",
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = NormalizeCreatedBy(request.CreatedBy),
            Reference = NormalizeOptional(request.Reference),
            Notes = NormalizeOptional(request.Notes),
            TotalAmount = 0m
        };

        var lineNumber = 1;
        decimal total = 0m;
        foreach (var sourceLine in request.Lines)
        {
            var description = sourceLine.Description?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(description) || description.Length > 512)
            {
                return Failed("A valid invoice line description is required.");
            }

            if (sourceLine.Quantity <= 0m)
            {
                return Failed("Invoice line quantity must be greater than zero.");
            }

            if (sourceLine.UnitPrice < 0m)
            {
                return Failed("Invoice line unit price cannot be negative.");
            }

            var quantity = RoundMoney(sourceLine.Quantity);
            var unitPrice = RoundMoney(sourceLine.UnitPrice);
            var lineTotal = RoundMoney(quantity * unitPrice);
            if (lineTotal <= 0m)
            {
                return Failed("Invoice line total must be greater than zero.");
            }

            total = RoundMoney(total + lineTotal);
            invoice.Lines.Add(new SupplierInvoiceLine
            {
                Id = Guid.NewGuid(),
                InvoiceId = invoice.Id,
                LineNumber = lineNumber++,
                Description = description,
                Quantity = quantity,
                UnitPrice = unitPrice,
                LineTotal = lineTotal
            });
        }

        invoice.TotalAmount = total;
        _dbContext.SupplierInvoices.Add(invoice);
        await _dbContext.SaveChangesAsync();
        await SaveIdempotencyRecordAsync("supplier-invoice", idempotencyKey, invoice.Id.ToString());

        return new SupplierFinancialActionResult
        {
            IsSuccess = true,
            Message = "Supplier invoice created successfully.",
            Invoice = invoice
        };
    }

    public async Task<SupplierFinancialActionResult> CreatePaymentAsync(CreateSupplierPaymentRequest request)
    {
        var idempotencyKey = NormalizeIdempotencyKey(request.IdempotencyKey);
        if (idempotencyKey is null)
        {
            return Failed("IdempotencyKey is required.");
        }

        var replay = await TryGetPaymentReplayAsync(idempotencyKey);
        if (replay is not null)
        {
            return new SupplierFinancialActionResult { IsSuccess = true, Message = "replay", Payment = replay };
        }

        var supplier = await _dbContext.Suppliers.FirstOrDefaultAsync(x => x.Id == request.SupplierId);
        if (supplier is null)
        {
            return Failed("Supplier was not found.");
        }

        if (supplier.IsArchived || !IsActiveStatus(supplier.Status))
        {
            return Failed("Inactive or archived suppliers cannot receive new payments.");
        }

        var amount = RoundMoney(request.Amount);
        if (amount <= 0m)
        {
            return Failed("Supplier payment amount must be greater than zero.");
        }

        var now = DateTime.UtcNow;
        var operationDate = request.OperationDate == default ? now.Date : request.OperationDate.Date;

        var payment = new SupplierPayment
        {
            Id = Guid.NewGuid(),
            SupplierId = supplier.Id,
            OperationDate = operationDate,
            Currency = NormalizeCurrency(request.Currency),
            Amount = amount,
            Status = "Posted",
            CreatedAt = now,
            UpdatedAt = now,
            CreatedBy = NormalizeCreatedBy(request.CreatedBy),
            Reference = NormalizeOptional(request.Reference),
            Notes = NormalizeOptional(request.Notes)
        };

        _dbContext.SupplierPayments.Add(payment);

        var activeAllocations = await _dbContext.SupplierPaymentAllocations
            .Where(x => x.Status == "Allocated")
            .ToListAsync();

        var allocatedByInvoice = activeAllocations
            .GroupBy(x => x.InvoiceId)
            .ToDictionary(x => x.Key, x => x.Sum(y => y.Amount));

        var openInvoices = await _dbContext.SupplierInvoices
            .Where(x => x.SupplierId == supplier.Id && x.Status == "Posted")
            .OrderBy(x => x.OperationDate)
            .ThenBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .ToListAsync();

        var remaining = amount;
        foreach (var invoice in openInvoices)
        {
            if (remaining <= 0m)
            {
                break;
            }

            allocatedByInvoice.TryGetValue(invoice.Id, out var alreadyAllocated);
            var outstanding = RoundMoney(invoice.TotalAmount - alreadyAllocated);
            if (outstanding <= 0m)
            {
                continue;
            }

            var allocationAmount = RoundMoney(Math.Min(remaining, outstanding));
            if (allocationAmount <= 0m)
            {
                continue;
            }

            _dbContext.SupplierPaymentAllocations.Add(new SupplierPaymentAllocation
            {
                Id = Guid.NewGuid(),
                PaymentId = payment.Id,
                InvoiceId = invoice.Id,
                Amount = allocationAmount,
                AllocationDate = operationDate,
                Status = "Allocated",
                CreatedAt = now,
                CreatedBy = payment.CreatedBy,
                Notes = "Allocated from oldest supplier invoice balance."
            });

            remaining = RoundMoney(remaining - allocationAmount);
        }

        await _dbContext.SaveChangesAsync();
        await SaveIdempotencyRecordAsync("supplier-payment", idempotencyKey, payment.Id.ToString());

        return new SupplierFinancialActionResult
        {
            IsSuccess = true,
            Message = "Supplier payment created successfully.",
            Payment = payment
        };
    }

    public async Task<SupplierFinancialActionResult> ReverseInvoiceAsync(ReverseSupplierInvoiceRequest request)
    {
        var idempotencyKey = NormalizeIdempotencyKey(request.IdempotencyKey);
        if (idempotencyKey is null)
        {
            return Failed("IdempotencyKey is required.");
        }

        var replay = await TryGetInvoiceReplayAsync(idempotencyKey);
        if (replay is not null)
        {
            return new SupplierFinancialActionResult { IsSuccess = true, Message = "replay", Invoice = replay };
        }

        var invoice = await _dbContext.SupplierInvoices
            .Include(x => x.Allocations)
            .FirstOrDefaultAsync(x => x.Id == request.InvoiceId && x.SupplierId == request.SupplierId);
        if (invoice is null)
        {
            return Failed("Supplier invoice was not found.");
        }

        if (!string.Equals(invoice.Status, "Posted", StringComparison.OrdinalIgnoreCase))
        {
            return Failed("Supplier invoice is already reversed or not posted.");
        }

        var reason = NormalizeOptional(request.Reason);
        if (reason is null)
        {
            return Failed("A reversal reason is required.");
        }

        var now = DateTime.UtcNow;
        invoice.Status = "Reversed";
        invoice.UpdatedAt = now;
        invoice.ReversedAt = now;
        invoice.ReversalReference = NormalizeOptional(request.ReversalReference) ?? $"INV-REV-{invoice.Id:N}";
        invoice.ReversalReason = reason;

        foreach (var allocation in invoice.Allocations.Where(x => x.Status == "Allocated"))
        {
            allocation.Status = "Reversed";
            allocation.Notes = "Reversed with the linked supplier invoice.";
        }

        await _dbContext.SaveChangesAsync();
        await SaveIdempotencyRecordAsync("supplier-invoice-reversal", idempotencyKey, invoice.Id.ToString());

        return new SupplierFinancialActionResult
        {
            IsSuccess = true,
            Message = "Supplier invoice reversed successfully.",
            Invoice = invoice
        };
    }

    public async Task<SupplierFinancialActionResult> ReversePaymentAsync(ReverseSupplierPaymentRequest request)
    {
        var idempotencyKey = NormalizeIdempotencyKey(request.IdempotencyKey);
        if (idempotencyKey is null)
        {
            return Failed("IdempotencyKey is required.");
        }

        var replay = await TryGetPaymentReplayAsync(idempotencyKey);
        if (replay is not null)
        {
            return new SupplierFinancialActionResult { IsSuccess = true, Message = "replay", Payment = replay };
        }

        var payment = await _dbContext.SupplierPayments
            .Include(x => x.Allocations)
            .FirstOrDefaultAsync(x => x.Id == request.PaymentId && x.SupplierId == request.SupplierId);
        if (payment is null)
        {
            return Failed("Supplier payment was not found.");
        }

        if (!string.Equals(payment.Status, "Posted", StringComparison.OrdinalIgnoreCase))
        {
            return Failed("Supplier payment is already reversed or not posted.");
        }

        var reason = NormalizeOptional(request.Reason);
        if (reason is null)
        {
            return Failed("A reversal reason is required.");
        }

        var now = DateTime.UtcNow;
        payment.Status = "Reversed";
        payment.UpdatedAt = now;
        payment.ReversedAt = now;
        payment.ReversalReference = NormalizeOptional(request.ReversalReference) ?? $"PAY-REV-{payment.Id:N}";
        payment.ReversalReason = reason;

        foreach (var allocation in payment.Allocations.Where(x => x.Status == "Allocated"))
        {
            allocation.Status = "Reversed";
            allocation.Notes = "Reversed with the linked supplier payment.";
        }

        await _dbContext.SaveChangesAsync();
        await SaveIdempotencyRecordAsync("supplier-payment-reversal", idempotencyKey, payment.Id.ToString());

        return new SupplierFinancialActionResult
        {
            IsSuccess = true,
            Message = "Supplier payment reversed successfully.",
            Payment = payment
        };
    }

    public async Task<SupplierStatementSummary?> GetSupplierStatementAsync(Guid supplierId)
    {
        return await GetSupplierStatementAsync(supplierId, null, null);
    }

    public async Task<SupplierStatementSummary?> GetSupplierStatementAsync(Guid supplierId, DateTime? fromOperationDate, DateTime? toOperationDate)
    {
        if (fromOperationDate.HasValue && toOperationDate.HasValue && fromOperationDate.Value > toOperationDate.Value)
        {
            return null;
        }

        var supplier = await _dbContext.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == supplierId);
        if (supplier is null)
        {
            return null;
        }

        var allInvoices = await _dbContext.SupplierInvoices
            .AsNoTracking()
            .Where(x => x.SupplierId == supplierId)
            .ToListAsync();

        var allPayments = await _dbContext.SupplierPayments
            .AsNoTracking()
            .Where(x => x.SupplierId == supplierId)
            .ToListAsync();

        var invoices = allInvoices
            .Where(x => !fromOperationDate.HasValue || x.OperationDate >= fromOperationDate.Value)
            .Where(x => !toOperationDate.HasValue || x.OperationDate <= toOperationDate.Value)
            .ToList();

        var payments = allPayments
            .Where(x => !fromOperationDate.HasValue || x.OperationDate >= fromOperationDate.Value)
            .Where(x => !toOperationDate.HasValue || x.OperationDate <= toOperationDate.Value)
            .ToList();

        var allocations = await _dbContext.SupplierPaymentAllocations
            .AsNoTracking()
            .Where(x => x.Status == "Allocated")
            .Where(x => payments.Select(p => p.Id).Contains(x.PaymentId))
            .ToListAsync();

        var totalInvoiced = RoundMoney(invoices
            .Where(x => x.Status == "Posted")
            .Sum(x => (decimal?)x.TotalAmount) ?? 0m);

        var totalPayments = RoundMoney(payments
            .Where(x => x.Status == "Posted")
            .Sum(x => (decimal?)x.Amount) ?? 0m);

        var totalAllocated = RoundMoney(allocations.Sum(x => (decimal?)x.Amount) ?? 0m);
        var derivedBalance = RoundMoney(totalInvoiced - totalPayments);

        var outstandingSourceInvoices = allInvoices
            .Where(x => x.Status == "Posted")
            .Where(x => !toOperationDate.HasValue || x.OperationDate <= toOperationDate.Value)
            .Sum(x => (decimal?)x.TotalAmount) ?? 0m;
        var outstandingSourcePayments = allPayments
            .Where(x => x.Status == "Posted")
            .Where(x => !toOperationDate.HasValue || x.OperationDate <= toOperationDate.Value)
            .Sum(x => (decimal?)x.Amount) ?? 0m;
        var outstandingDerivedBalance = RoundMoney(outstandingSourceInvoices - outstandingSourcePayments);
        var outstandingBalance = RoundMoney(outstandingDerivedBalance > 0m ? outstandingDerivedBalance : 0m);
        var supplierCredit = RoundMoney(outstandingDerivedBalance < 0m ? -outstandingDerivedBalance : 0m);

        var movementLines = new List<SupplierStatementLine>();
        foreach (var invoice in invoices)
        {
            if (string.Equals(invoice.Status, "Posted", StringComparison.OrdinalIgnoreCase))
            {
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "Invoice",
                    EntryId = invoice.Id,
                    OperationDate = invoice.OperationDate,
                    CreatedAt = invoice.CreatedAt,
                    Reference = invoice.InvoiceNumber,
                    Amount = invoice.TotalAmount,
                    Status = invoice.Status,
                    RunningBalance = 0m
                });
            }
            else if (invoice.ReversedAt.HasValue)
            {
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "InvoiceReversal",
                    EntryId = invoice.Id,
                    OperationDate = invoice.ReversedAt.Value.Date,
                    CreatedAt = invoice.ReversedAt.Value,
                    Reference = invoice.ReversalReference ?? invoice.InvoiceNumber,
                    Amount = -invoice.TotalAmount,
                    Status = invoice.Status,
                    RunningBalance = 0m
                });
            }
        }

        foreach (var payment in payments)
        {
            if (string.Equals(payment.Status, "Posted", StringComparison.OrdinalIgnoreCase))
            {
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "Payment",
                    EntryId = payment.Id,
                    OperationDate = payment.OperationDate,
                    CreatedAt = payment.CreatedAt,
                    Reference = payment.Reference ?? payment.Id.ToString("N"),
                    Amount = -payment.Amount,
                    Status = payment.Status,
                    RunningBalance = 0m
                });
            }
            else if (payment.ReversedAt.HasValue)
            {
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "PaymentReversal",
                    EntryId = payment.Id,
                    OperationDate = payment.ReversedAt.Value.Date,
                    CreatedAt = payment.ReversedAt.Value,
                    Reference = payment.ReversalReference ?? payment.Id.ToString("N"),
                    Amount = payment.Amount,
                    Status = payment.Status,
                    RunningBalance = 0m
                });
            }
        }

        decimal runningBalance = 0m;
        var orderedLines = movementLines
            .OrderBy(x => x.OperationDate)
            .ThenBy(x => x.CreatedAt)
            .ThenBy(x => x.EntryType)
            .Select(line =>
            {
                runningBalance = RoundMoney(runningBalance + line.Amount);
                return line with { RunningBalance = runningBalance };
            })
            .ToList();

        return new SupplierStatementSummary
        {
            SupplierId = supplier.Id,
            SupplierCode = supplier.SupplierCode,
            SupplierName = supplier.Name,
            Currency = YasinWorkshopCurrency.Normalize(invoices.FirstOrDefault()?.Currency ?? payments.FirstOrDefault()?.Currency),
            TotalInvoiced = totalInvoiced,
            TotalPayments = totalPayments,
            TotalAllocated = totalAllocated,
            OutstandingBalance = outstandingBalance,
            SupplierCredit = supplierCredit,
            DerivedBalance = derivedBalance,
            FromOperationDate = fromOperationDate,
            ToOperationDate = toOperationDate,
            Lines = orderedLines,
            Invoices = invoices.Select(x => new SupplierStatementInvoice
            {
                Id = x.Id,
                InvoiceNumber = x.InvoiceNumber,
                Reference = x.Reference,
                OperationDate = x.OperationDate,
                Currency = YasinWorkshopCurrency.Normalize(x.Currency),
                TotalAmount = x.TotalAmount,
                Status = x.Status
            }).ToList(),
            Payments = payments.Select(x => new SupplierStatementPayment
            {
                Id = x.Id,
                Reference = x.Reference,
                OperationDate = x.OperationDate,
                Currency = YasinWorkshopCurrency.Normalize(x.Currency),
                Amount = x.Amount,
                Status = x.Status
            }).ToList(),
            Allocations = allocations.Select(x => new SupplierStatementAllocation
            {
                Id = x.Id,
                PaymentId = x.PaymentId,
                InvoiceId = x.InvoiceId,
                Amount = x.Amount,
                AllocationDate = x.AllocationDate,
                Status = x.Status
            }).ToList()
        };
    }

    public Task<SupplierStatementSummary?> GetStatementAsync(Guid supplierId)
    {
        return GetSupplierStatementAsync(supplierId);
    }

    private async Task<SupplierInvoice?> TryGetInvoiceReplayAsync(string idempotencyKey)
    {
        var record = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x =>
                (x.OperationScope == "supplier-invoice" || x.OperationScope == "supplier-invoice-reversal")
                && x.IdempotencyKeyValue == idempotencyKey);
        if (record is null || string.IsNullOrWhiteSpace(record.ResponsePayload))
        {
            return null;
        }

        if (!Guid.TryParse(record.ResponsePayload, out var invoiceId))
        {
            return null;
        }

        return await _dbContext.SupplierInvoices
            .Include(x => x.Lines)
            .Include(x => x.Allocations)
            .FirstOrDefaultAsync(x => x.Id == invoiceId);
    }

    private async Task<SupplierPayment?> TryGetPaymentReplayAsync(string idempotencyKey)
    {
        var record = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x =>
                (x.OperationScope == "supplier-payment" || x.OperationScope == "supplier-payment-reversal")
                && x.IdempotencyKeyValue == idempotencyKey);
        if (record is null || string.IsNullOrWhiteSpace(record.ResponsePayload))
        {
            return null;
        }

        if (!Guid.TryParse(record.ResponsePayload, out var paymentId))
        {
            return null;
        }

        return await _dbContext.SupplierPayments
            .Include(x => x.Allocations)
            .FirstOrDefaultAsync(x => x.Id == paymentId);
    }

    private async Task SaveIdempotencyRecordAsync(string operationScope, string idempotencyKey, string responsePayload)
    {
        var existing = await _dbContext.IdempotencyKeys
            .FirstOrDefaultAsync(x => x.OperationScope == operationScope && x.IdempotencyKeyValue == idempotencyKey);

        if (existing is not null)
        {
            existing.Status = "success";
            existing.ResponsePayload = responsePayload;
            await _dbContext.SaveChangesAsync();
            return;
        }

        _dbContext.IdempotencyKeys.Add(new IdempotencyKey
        {
            Id = Guid.NewGuid(),
            OperationScope = operationScope,
            IdempotencyKeyValue = idempotencyKey,
            RequestHash = null,
            Status = "success",
            ResponsePayload = responsePayload,
            CreatedAt = DateTime.UtcNow
        });

        await _dbContext.SaveChangesAsync();
    }

    private static SupplierFinancialActionResult Failed(string message)
    {
        return new SupplierFinancialActionResult { IsSuccess = false, Message = message };
    }

    private static string? NormalizeIdempotencyKey(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static string NormalizeCreatedBy(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? "system" : normalized;
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    private static string NormalizeCurrency(string? value)
    {
        return YasinWorkshopCurrency.Normalize(value);
    }

    private static bool IsActiveStatus(string? status)
    {
        return string.Equals(status?.Trim(), "Active", StringComparison.OrdinalIgnoreCase);
    }

    private static decimal RoundMoney(decimal value)
    {
        return decimal.Round(value, 4, MidpointRounding.AwayFromZero);
    }
}
