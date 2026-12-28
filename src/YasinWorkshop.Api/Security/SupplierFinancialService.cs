using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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

public sealed record CorrectSupplierPaymentRequest
{
    public Guid SupplierId { get; init; }
    public Guid PaymentId { get; init; }
    public string ExpectedVersion { get; init; } = string.Empty;
    public decimal Amount { get; init; }
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string ActorUserName { get; init; } = string.Empty;
    public string IdempotencyKey { get; init; } = string.Empty;
}

public sealed record CorrectSupplierInvoiceRequest
{
    public Guid SupplierId { get; init; }
    public Guid InvoiceId { get; init; }
    public string ExpectedVersion { get; init; } = string.Empty;
    public string InvoiceNumber { get; init; } = string.Empty;
    public List<SupplierInvoiceLineRequest> Lines { get; init; } = new();
    public string? Reference { get; init; }
    public string? Notes { get; init; }
    public string Reason { get; init; } = string.Empty;
    public string ActorUserName { get; init; } = string.Empty;
    public string IdempotencyKey { get; init; } = string.Empty;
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

    public static string InvoiceVersion(SupplierInvoice invoice) =>
        (invoice.UpdatedAt ?? invoice.CreatedAt).ToString("yyyy-MM-ddTHH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<SupplierFinancialActionResult> CorrectInvoiceAsync(CorrectSupplierInvoiceRequest request)
    {
        const string scope = "supplier-invoice-correction";
        var key = request.IdempotencyKey?.Trim() ?? string.Empty;
        var actor = request.ActorUserName?.Trim() ?? string.Empty;
        var reason = request.Reason?.Trim() ?? string.Empty;
        var invoiceNumber = request.InvoiceNumber?.Trim() ?? string.Empty;
        var reference = NormalizeOptional(request.Reference);
        var notes = NormalizeOptional(request.Notes);
        if (key.Length is 0 or > 128 || actor.Length is 0 or > 128 || reason.Length is 0 or > 512 ||
            invoiceNumber.Length is 0 or > 64 || reference?.Length > 128 ||
            string.IsNullOrWhiteSpace(request.ExpectedVersion) || request.Lines is null || request.Lines.Count == 0)
            return Failed("invalid-request");
        var lines = request.Lines.Select(item => new
        {
            Description = item.Description?.Trim() ?? string.Empty,
            Quantity = RoundMoney(item.Quantity), UnitPrice = RoundMoney(item.UnitPrice)
        }).ToList();
        if (lines.Any(item => item.Description.Length is 0 or > 512 || item.Quantity <= 0m || item.UnitPrice < 0m || RoundMoney(item.Quantity * item.UnitPrice) <= 0m))
            return Failed("invalid-request");
        var total = RoundMoney(lines.Sum(item => RoundMoney(item.Quantity * item.UnitPrice)));
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            request.SupplierId, request.InvoiceId, request.ExpectedVersion, invoiceNumber, lines, reference, notes, reason, actor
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
                if (!string.Equals(replay.RequestHash, fingerprint, StringComparison.Ordinal)) return Failed("conflict");
                var existing = await _dbContext.SupplierInvoices.Include(item => item.Lines).Include(item => item.Allocations)
                    .FirstOrDefaultAsync(item => item.Id == request.InvoiceId && item.SupplierId == request.SupplierId);
                return existing is null ? Failed("not-found") : new SupplierFinancialActionResult { IsSuccess = true, Message = "replay", Invoice = existing };
            }
            var invoice = await _dbContext.SupplierInvoices.Include(item => item.Lines).Include(item => item.Allocations).ThenInclude(item => item.Payment)
                .FirstOrDefaultAsync(item => item.Id == request.InvoiceId && item.SupplierId == request.SupplierId);
            if (invoice is null) return Failed("not-found");
            if (invoice.Status != "Posted" || InvoiceVersion(invoice) != request.ExpectedVersion) return Failed("conflict");
            if (await _dbContext.SupplierInvoices.AnyAsync(item => item.SupplierId == request.SupplierId && item.Id != invoice.Id && item.InvoiceNumber == invoiceNumber))
                return Failed("conflict");
            var before = JsonSerializer.Serialize(new
            {
                invoice.InvoiceNumber, invoice.TotalAmount, invoice.Reference, invoice.Notes,
                Lines = invoice.Lines.OrderBy(item => item.LineNumber).Select(item => new { item.Id, item.LineNumber, item.Description, item.Quantity, item.UnitPrice, item.LineTotal }).ToArray(),
                Allocations = invoice.Allocations.OrderBy(item => item.Id).Select(item => new { item.Id, item.PaymentId, item.Amount, item.Status }).ToArray()
            });
            var existingLines = invoice.Lines.OrderBy(item => item.LineNumber).ToList();
            for (var index = 0; index < lines.Count; index++)
            {
                var line = index < existingLines.Count ? existingLines[index] : new SupplierInvoiceLine { Id = Guid.NewGuid(), InvoiceId = invoice.Id, LineNumber = index + 1 };
                if (index >= existingLines.Count) invoice.Lines.Add(line);
                line.Description = lines[index].Description;
                line.Quantity = lines[index].Quantity;
                line.UnitPrice = lines[index].UnitPrice;
                line.LineTotal = RoundMoney(line.Quantity * line.UnitPrice);
            }
            foreach (var removed in existingLines.Skip(lines.Count))
            {
                invoice.Lines.Remove(removed);
                _dbContext.SupplierInvoiceLines.Remove(removed);
            }
            var active = invoice.Allocations.Where(item => item.Status == "Allocated")
                .OrderByDescending(item => item.Payment.OperationDate).ThenByDescending(item => item.Payment.CreatedAt).ThenByDescending(item => item.PaymentId).ToList();
            var remainingToRelease = RoundMoney(Math.Max(0m, active.Sum(item => item.Amount) - total));
            foreach (var allocation in active)
            {
                var released = Math.Min(remainingToRelease, allocation.Amount);
                allocation.Amount = RoundMoney(allocation.Amount - released);
                remainingToRelease = RoundMoney(remainingToRelease - released);
                if (allocation.Amount == 0m) allocation.Status = "ReleasedByCorrection";
                if (remainingToRelease == 0m) break;
            }
            if (total > invoice.TotalAmount)
            {
                var supplierAllocations = await _dbContext.SupplierPaymentAllocations.Include(item => item.Invoice)
                    .Where(item => item.Invoice.SupplierId == request.SupplierId).ToListAsync();
                var orderedInvoices = await _dbContext.SupplierInvoices.Where(item => item.SupplierId == request.SupplierId && item.Status == "Posted")
                    .OrderBy(item => item.OperationDate).ThenBy(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync();
                var earlierOutstanding = orderedInvoices.TakeWhile(item => item.Id != invoice.Id).Any(item =>
                    item.TotalAmount > supplierAllocations.Where(allocation => allocation.InvoiceId == item.Id && allocation.Status == "Allocated").Sum(allocation => allocation.Amount));
                var remainingToAllocate = RoundMoney(total - invoice.Allocations.Where(item => item.Status == "Allocated").Sum(item => item.Amount));
                if (!earlierOutstanding)
                {
                    var payments = await _dbContext.SupplierPayments
                        .Where(item => item.SupplierId == request.SupplierId && item.Status == "Posted")
                        .OrderBy(item => item.OperationDate).ThenBy(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync();
                    foreach (var payment in payments)
                    {
                        if (remainingToAllocate <= 0m) break;
                        var allocation = invoice.Allocations.FirstOrDefault(item => item.PaymentId == payment.Id);
                        if (allocation is not null && allocation.Status is not ("Allocated" or "ReleasedByCorrection")) continue;
                        var paymentAllocated = supplierAllocations.Where(item => item.PaymentId == payment.Id && item.Status == "Allocated").Sum(item => item.Amount);
                        var addition = RoundMoney(Math.Min(remainingToAllocate, Math.Max(0m, payment.Amount - paymentAllocated)));
                        if (addition <= 0m) continue;
                        if (allocation is null)
                        {
                            allocation = new SupplierPaymentAllocation
                            {
                                Id = Guid.NewGuid(), PaymentId = payment.Id, InvoiceId = invoice.Id,
                                AllocationDate = DateTime.UtcNow.Date, CreatedAt = DateTime.UtcNow,
                                CreatedBy = actor, Notes = "Allocated during supplier invoice correction."
                            };
                            invoice.Allocations.Add(allocation);
                            _dbContext.SupplierPaymentAllocations.Add(allocation);
                        }
                        allocation.Amount = RoundMoney(allocation.Amount + addition);
                        allocation.Status = "Allocated";
                        remainingToAllocate = RoundMoney(remainingToAllocate - addition);
                    }
                }
            }
            var now = DateTime.UtcNow;
            var previousVersion = invoice.UpdatedAt ?? invoice.CreatedAt;
            invoice.InvoiceNumber = invoiceNumber;
            invoice.TotalAmount = total;
            invoice.Reference = reference;
            invoice.Notes = notes;
            invoice.UpdatedAt = now > previousVersion ? now : previousVersion.AddTicks(1);
            _dbContext.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(), EntityName = "supplier_invoices", EntityId = invoice.Id.ToString("D"), Action = "correct",
                ActorUserName = actor, Reason = reason, BeforeJson = before,
                AfterJson = JsonSerializer.Serialize(new
                {
                    invoice.InvoiceNumber, invoice.TotalAmount, invoice.Reference, invoice.Notes,
                    Lines = invoice.Lines.OrderBy(item => item.LineNumber).Select(item => new { item.Id, item.LineNumber, item.Description, item.Quantity, item.UnitPrice, item.LineTotal }).ToArray(),
                    Allocations = invoice.Allocations.OrderBy(item => item.Id).Select(item => new { item.Id, item.PaymentId, item.Amount, item.Status }).ToArray()
                }),
                OperationTime = invoice.UpdatedAt.Value
            });
            _dbContext.IdempotencyKeys.Add(new IdempotencyKey
            {
                Id = Guid.NewGuid(), OperationScope = scope, IdempotencyKeyValue = key, RequestHash = fingerprint,
                Status = "Completed", ResponsePayload = invoice.Id.ToString("D"), CreatedAt = now
            });
            await _dbContext.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return new SupplierFinancialActionResult { IsSuccess = true, Message = "corrected", Invoice = invoice };
        });
    }

    public static string PaymentVersion(SupplierPayment payment) =>
        (payment.UpdatedAt ?? payment.CreatedAt).ToString("yyyy-MM-ddTHH:mm:ss.fffffff", System.Globalization.CultureInfo.InvariantCulture);

    public async Task<SupplierFinancialActionResult> CorrectPaymentAsync(CorrectSupplierPaymentRequest request)
    {
        const string scope = "supplier-payment-correction";
        var key = request.IdempotencyKey?.Trim() ?? string.Empty;
        var actor = request.ActorUserName?.Trim() ?? string.Empty;
        var reason = request.Reason?.Trim() ?? string.Empty;
        var reference = NormalizeOptional(request.Reference);
        var notes = NormalizeOptional(request.Notes);
        var amount = RoundMoney(request.Amount);
        if (key.Length is 0 or > 128 || actor.Length is 0 or > 128 || reason.Length is 0 or > 512 ||
            reference?.Length > 128 || string.IsNullOrWhiteSpace(request.ExpectedVersion) || amount <= 0m)
        {
            return Failed("invalid-request");
        }

        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            request.SupplierId, request.PaymentId, request.ExpectedVersion, amount, reference, notes, reason, actor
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
                if (!string.Equals(replay.RequestHash, fingerprint, StringComparison.Ordinal)) return Failed("conflict");
                var existing = await _dbContext.SupplierPayments.Include(item => item.Allocations)
                    .FirstOrDefaultAsync(item => item.Id == request.PaymentId && item.SupplierId == request.SupplierId);
                return existing is null ? Failed("not-found") : new SupplierFinancialActionResult { IsSuccess = true, Message = "replay", Payment = existing };
            }

            var payment = await _dbContext.SupplierPayments.Include(item => item.Allocations)
                .FirstOrDefaultAsync(item => item.Id == request.PaymentId && item.SupplierId == request.SupplierId);
            if (payment is null) return Failed("not-found");
            if (payment.Status != "Posted" || PaymentVersion(payment) != request.ExpectedVersion) return Failed("conflict");

            var invoices = await _dbContext.SupplierInvoices.Where(item => item.SupplierId == request.SupplierId && item.Status == "Posted")
                .OrderBy(item => item.OperationDate).ThenBy(item => item.CreatedAt).ThenBy(item => item.Id).ToListAsync();
            var allocations = await _dbContext.SupplierPaymentAllocations.Include(item => item.Invoice)
                .Where(item => item.Invoice.SupplierId == request.SupplierId).ToListAsync();
            var before = JsonSerializer.Serialize(new
            {
                payment.Amount, payment.Reference, payment.Notes,
                Allocations = payment.Allocations.OrderBy(item => item.Id).Select(item => new { item.Id, item.InvoiceId, item.Amount, item.Status }).ToArray()
            });
            var active = payment.Allocations.Where(item => item.Status == "Allocated")
                .OrderByDescending(item => item.Invoice.OperationDate).ThenByDescending(item => item.Invoice.CreatedAt).ThenByDescending(item => item.InvoiceId).ToList();
            var remainingToRelease = RoundMoney(Math.Max(0m, active.Sum(item => item.Amount) - amount));
            foreach (var allocation in active)
            {
                var released = Math.Min(remainingToRelease, allocation.Amount);
                allocation.Amount = RoundMoney(allocation.Amount - released);
                remainingToRelease = RoundMoney(remainingToRelease - released);
                if (allocation.Amount == 0m) allocation.Status = "ReleasedByCorrection";
                if (remainingToRelease == 0m) break;
            }

            var remaining = RoundMoney(amount - payment.Allocations.Where(item => item.Status == "Allocated").Sum(item => item.Amount));
            var now = DateTime.UtcNow;
            foreach (var invoice in invoices)
            {
                if (remaining <= 0m) break;
                var allocated = allocations.Where(item => item.InvoiceId == invoice.Id && item.Status == "Allocated").Sum(item => item.Amount);
                var addition = RoundMoney(Math.Min(remaining, Math.Max(0m, invoice.TotalAmount - allocated)));
                if (addition <= 0m) continue;
                var allocation = payment.Allocations.FirstOrDefault(item => item.InvoiceId == invoice.Id);
                if (allocation is not null && allocation.Status != "Allocated" && allocation.Status != "ReleasedByCorrection") continue;
                if (allocation is null)
                {
                    allocation = new SupplierPaymentAllocation
                    {
                        Id = Guid.NewGuid(), PaymentId = payment.Id, InvoiceId = invoice.Id, Invoice = invoice,
                        AllocationDate = now.Date, CreatedAt = now, CreatedBy = actor, Status = "Allocated"
                    };
                    payment.Allocations.Add(allocation);
                    allocations.Add(allocation);
                }
                allocation.Status = "Allocated";
                allocation.Amount = RoundMoney(allocation.Amount + addition);
                remaining = RoundMoney(remaining - addition);
            }

            payment.Amount = amount;
            payment.Reference = reference;
            payment.Notes = notes;
            var previousVersion = payment.UpdatedAt ?? payment.CreatedAt;
            payment.UpdatedAt = now > previousVersion ? now : previousVersion.AddTicks(1);
            _dbContext.AuditLogs.Add(new AuditLog
            {
                Id = Guid.NewGuid(), EntityName = "supplier_payments", EntityId = payment.Id.ToString("D"), Action = "correct",
                ActorUserName = actor, Reason = reason, BeforeJson = before,
                AfterJson = JsonSerializer.Serialize(new
                {
                    payment.Amount, payment.Reference, payment.Notes,
                    Allocations = payment.Allocations.OrderBy(item => item.Id).Select(item => new { item.Id, item.InvoiceId, item.Amount, item.Status }).ToArray()
                }),
                OperationTime = payment.UpdatedAt.Value
            });
            _dbContext.IdempotencyKeys.Add(new IdempotencyKey
            {
                Id = Guid.NewGuid(), OperationScope = scope, IdempotencyKeyValue = key, RequestHash = fingerprint,
                Status = "Completed", ResponsePayload = payment.Id.ToString("D"), CreatedAt = now
            });
            await _dbContext.SaveChangesAsync();
            if (transaction is not null) await transaction.CommitAsync();
            return new SupplierFinancialActionResult { IsSuccess = true, Message = "corrected", Payment = payment };
        });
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

        var invoiceIds = allInvoices.Select(item => item.Id.ToString("D")).ToList();
        var invoiceCorrections = await _dbContext.AuditLogs.AsNoTracking()
            .Where(item => item.EntityName == "supplier_invoices" && item.Action == "correct" && item.EntityId != null && invoiceIds.Contains(item.EntityId))
            .OrderBy(item => item.OperationTime).ThenBy(item => item.Id).ToListAsync();
        var paymentIds = allPayments.Select(item => item.Id.ToString("D")).ToList();
        var paymentCorrections = await _dbContext.AuditLogs.AsNoTracking()
            .Where(item => item.EntityName == "supplier_payments" && item.Action == "correct" && item.EntityId != null && paymentIds.Contains(item.EntityId))
            .OrderBy(item => item.OperationTime).ThenBy(item => item.Id).ToListAsync();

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

        var totalAllocated = RoundMoney(allocations.Sum(x => (decimal?)x.Amount) ?? 0m);

        var movementLines = new List<SupplierStatementLine>();
        foreach (var invoice in allInvoices)
        {
            var corrections = invoiceCorrections.Where(item => item.EntityId == invoice.Id.ToString("D")).ToList();
            var originalAmount = invoice.TotalAmount;
            var originalNumber = invoice.InvoiceNumber;
            if (corrections.Count > 0)
            {
                using var original = JsonDocument.Parse(corrections[0].BeforeJson!);
                originalAmount = original.RootElement.GetProperty("TotalAmount").GetDecimal();
                originalNumber = original.RootElement.GetProperty("InvoiceNumber").GetString() ?? invoice.InvoiceNumber;
            }
            if (string.Equals(invoice.Status, "Posted", StringComparison.OrdinalIgnoreCase) || invoice.ReversedAt.HasValue)
            {
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "Invoice",
                    EntryId = invoice.Id,
                    OperationDate = invoice.OperationDate,
                    CreatedAt = invoice.CreatedAt,
                    Reference = originalNumber,
                    Amount = originalAmount,
                    Status = invoice.Status,
                    RunningBalance = 0m
                });
            }
            foreach (var correction in corrections)
            {
                using var before = JsonDocument.Parse(correction.BeforeJson!);
                using var after = JsonDocument.Parse(correction.AfterJson!);
                var difference = after.RootElement.GetProperty("TotalAmount").GetDecimal() - before.RootElement.GetProperty("TotalAmount").GetDecimal();
                if (difference == 0m) continue;
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "InvoiceCorrection", EntryId = invoice.Id,
                    OperationDate = correction.OperationTime.Date, CreatedAt = correction.OperationTime,
                    Reference = correction.Reason ?? invoice.InvoiceNumber, Amount = difference,
                    Status = invoice.Status, RunningBalance = 0m
                });
            }
            if (invoice.ReversedAt.HasValue)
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

        foreach (var payment in allPayments)
        {
            var corrections = paymentCorrections.Where(item => item.EntityId == payment.Id.ToString("D")).ToList();
            var originalAmount = payment.Amount;
            var originalReference = payment.Reference;
            if (corrections.Count > 0)
            {
                using var original = JsonDocument.Parse(corrections[0].BeforeJson!);
                originalAmount = original.RootElement.GetProperty("Amount").GetDecimal();
                originalReference = original.RootElement.GetProperty("Reference").GetString();
            }
            if (string.Equals(payment.Status, "Posted", StringComparison.OrdinalIgnoreCase) || payment.ReversedAt.HasValue)
            {
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "Payment",
                    EntryId = payment.Id,
                    OperationDate = payment.OperationDate,
                    CreatedAt = payment.CreatedAt,
                    Reference = originalReference ?? payment.Id.ToString("N"),
                    Amount = -originalAmount,
                    Status = payment.Status,
                    RunningBalance = 0m
                });
            }
            foreach (var correction in corrections)
            {
                using var before = JsonDocument.Parse(correction.BeforeJson!);
                using var after = JsonDocument.Parse(correction.AfterJson!);
                var difference = before.RootElement.GetProperty("Amount").GetDecimal() - after.RootElement.GetProperty("Amount").GetDecimal();
                if (difference == 0m) continue;
                movementLines.Add(new SupplierStatementLine
                {
                    EntryType = "PaymentCorrection", EntryId = payment.Id,
                    OperationDate = correction.OperationTime.Date, CreatedAt = correction.OperationTime,
                    Reference = correction.Reason ?? payment.Id.ToString("N"), Amount = difference,
                    Status = payment.Status, RunningBalance = 0m
                });
            }
            if (payment.ReversedAt.HasValue)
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

        var outstandingDerivedBalance = RoundMoney(movementLines
            .Where(line => !toOperationDate.HasValue || line.OperationDate.Date <= toOperationDate.Value.Date)
            .Sum(line => line.Amount));
        var outstandingBalance = RoundMoney(outstandingDerivedBalance > 0m ? outstandingDerivedBalance : 0m);
        var supplierCredit = RoundMoney(outstandingDerivedBalance < 0m ? -outstandingDerivedBalance : 0m);
        var periodLines = movementLines
            .Where(line => !fromOperationDate.HasValue || line.OperationDate.Date >= fromOperationDate.Value.Date)
            .Where(line => !toOperationDate.HasValue || line.OperationDate.Date <= toOperationDate.Value.Date)
            .ToList();
        var totalInvoiced = RoundMoney(periodLines
            .Where(line => line.EntryType is "Invoice" or "InvoiceReversal" or "InvoiceCorrection")
            .Sum(line => line.Amount));
        var totalPayments = RoundMoney(-periodLines
            .Where(line => line.EntryType is "Payment" or "PaymentReversal" or "PaymentCorrection")
            .Sum(line => line.Amount));
        var derivedBalance = RoundMoney(totalInvoiced - totalPayments);
        decimal runningBalance = 0m;
        var orderedLines = periodLines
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
