using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class SupplierFinancialFoundationTests
{
    [Fact]
    public async Task CreateInvoice_MultipleLines_VerifiesHeaderTotalAndOperationDate()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-FIN-1001", "Al Hamad Trading");
        var service = new SupplierFinancialService(dbContext);

        var operationDate = new DateTime(2026, 10, 2);
        var before = DateTime.UtcNow;
        var created = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-1001",
            OperationDate = operationDate,
            Currency = "SAR",
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Cotton fabric", Quantity = 10m, UnitPrice = 12.5000m },
                new() { Description = "Thread set", Quantity = 4m, UnitPrice = 5.2500m }
            },
            CreatedBy = "supplier-test",
            IdempotencyKey = "supplier-invoice-fin-1001"
        });

        Assert.True(created.IsSuccess);
        Assert.NotNull(created.Invoice);
        Assert.Equal(146.0000m, created.Invoice!.TotalAmount);
        Assert.Equal(2, await dbContext.SupplierInvoiceLines.CountAsync(x => x.InvoiceId == created.Invoice.Id));
        Assert.Equal(operationDate, created.Invoice.OperationDate);
        Assert.True(created.Invoice.CreatedAt >= before);

        var statement = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.NotNull(statement);
        Assert.Equal(146.0000m, statement!.DerivedBalance);
        Assert.Equal(146.0000m, statement.OutstandingBalance);
    }

    [Fact]
    public async Task CreateInvoice_InvalidAmountAndEmptyLines_AreRejected()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-FIN-1002", "Same Name");
        var service = new SupplierFinancialService(dbContext);

        var invalidLine = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-1002",
            OperationDate = new DateTime(2026, 10, 3),
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Invalid", Quantity = 0m, UnitPrice = 10m }
            },
            IdempotencyKey = "supplier-invoice-invalid-line"
        });

        var emptyLines = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-1003",
            OperationDate = new DateTime(2026, 10, 3),
            Lines = new List<SupplierInvoiceLineRequest>(),
            IdempotencyKey = "supplier-invoice-empty-lines"
        });

        Assert.False(invalidLine.IsSuccess);
        Assert.False(emptyLines.IsSuccess);
        Assert.Equal(0, await dbContext.SupplierInvoices.CountAsync());
    }

    [Fact]
    public async Task CreatePayment_AllocatesOldestInvoicesAndDerivesBalance()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-FIN-1003", "Al Hamad Trading");
        var service = new SupplierFinancialService(dbContext);

        await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-OLDEST",
            OperationDate = new DateTime(2026, 9, 1),
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Old invoice", Quantity = 1m, UnitPrice = 100m }
            },
            IdempotencyKey = "supplier-invoice-oldest"
        });

        await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-NEWEST",
            OperationDate = new DateTime(2026, 9, 2),
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "New invoice", Quantity = 1m, UnitPrice = 200m }
            },
            IdempotencyKey = "supplier-invoice-newest"
        });

        var payment = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id,
            OperationDate = new DateTime(2026, 9, 10),
            Amount = 150m,
            Currency = "SAR",
            Reference = "PAY-150",
            IdempotencyKey = "supplier-payment-150"
        });

        Assert.True(payment.IsSuccess);
        Assert.NotNull(payment.Payment);
        Assert.Equal(150m, payment.Payment!.Amount);

        var allocations = await dbContext.SupplierPaymentAllocations
            .AsNoTracking()
            .Where(x => x.PaymentId == payment.Payment.Id && x.Status == "Allocated")
            .OrderBy(x => x.Amount)
            .ToListAsync();

        Assert.Equal(2, allocations.Count);
        Assert.Contains(allocations, x => x.Amount == 100m);
        Assert.Contains(allocations, x => x.Amount == 50m);

        var statement = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.NotNull(statement);
        Assert.Equal(300m, statement!.TotalInvoiced);
        Assert.Equal(150m, statement.TotalPayments);
        Assert.Equal(150m, statement.TotalAllocated);
        Assert.Equal(150m, statement.DerivedBalance);
        Assert.Equal(150m, statement.OutstandingBalance);
    }

    [Fact]
    public async Task SupplierPayment_Example20000OutstandingThen50000PaymentProduces30000Advance()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-FIN-ADVANCE", "Advance Supplier");
        var service = new SupplierFinancialService(dbContext);

        var invoice = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-ADVANCE-20000",
            OperationDate = new DateTime(2026, 12, 14),
            Currency = "YER",
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Supplier obligation", Quantity = 1m, UnitPrice = 20000m }
            },
            IdempotencyKey = "supplier-invoice-advance-20000"
        });

        Assert.True(invoice.IsSuccess);
        var beforePayment = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(20000m, beforePayment!.OutstandingBalance);

        var payment = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id,
            OperationDate = new DateTime(2026, 12, 14),
            Amount = 50000m,
            Currency = "YER",
            IdempotencyKey = "supplier-payment-advance-50000"
        });

        Assert.True(payment.IsSuccess);
        var afterPayment = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(0m, afterPayment!.OutstandingBalance);
        Assert.Equal(30000m, afterPayment.SupplierCredit);
        Assert.Equal(-30000m, afterPayment.DerivedBalance);
        Assert.Equal(YasinWorkshopCurrency.Code, payment.Payment!.Currency);
        Assert.Equal(YasinWorkshopCurrency.Code, afterPayment.Currency);
    }

    [Fact]
    public async Task InvoiceAndPaymentReplay_DoNotCreateDuplicates()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-FIN-1004", "Replay Supplier");
        var service = new SupplierFinancialService(dbContext);

        var invoiceRequest = new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-REPLAY",
            OperationDate = new DateTime(2026, 10, 4),
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Replay line", Quantity = 2m, UnitPrice = 25m }
            },
            IdempotencyKey = "supplier-invoice-replay-key"
        };

        var firstInvoice = await service.CreateInvoiceAsync(invoiceRequest);
        var replayInvoice = await service.CreateInvoiceAsync(invoiceRequest);

        Assert.True(firstInvoice.IsSuccess);
        Assert.True(replayInvoice.IsSuccess);
        Assert.Equal("replay", replayInvoice.Message, ignoreCase: true);
        Assert.Equal(firstInvoice.Invoice!.Id, replayInvoice.Invoice!.Id);
        Assert.Equal(1, await dbContext.SupplierInvoices.CountAsync());

        var paymentRequest = new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id,
            OperationDate = new DateTime(2026, 10, 5),
            Amount = 20m,
            IdempotencyKey = "supplier-payment-replay-key"
        };

        var firstPayment = await service.CreatePaymentAsync(paymentRequest);
        var replayPayment = await service.CreatePaymentAsync(paymentRequest);

        Assert.True(firstPayment.IsSuccess);
        Assert.True(replayPayment.IsSuccess);
        Assert.Equal("replay", replayPayment.Message, ignoreCase: true);
        Assert.Equal(firstPayment.Payment!.Id, replayPayment.Payment!.Id);
        Assert.Equal(1, await dbContext.SupplierPayments.CountAsync());
    }

    [Fact]
    public async Task CorrectInvoice_PreservesHistoryAndReleasesExcessAllocation()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-INVOICE-CORRECT", "Invoice correction supplier");
        var service = new SupplierFinancialService(dbContext);
        var invoice = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id, InvoiceNumber = "INV-ORIGINAL", OperationDate = new DateTime(2026, 1, 1),
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "First line", Quantity = 1m, UnitPrice = 50m },
                new() { Description = "Second line", Quantity = 1m, UnitPrice = 50m }
            },
            IdempotencyKey = "invoice-before-correction"
        });
        var payment = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id, Amount = 80m, OperationDate = new DateTime(2026, 1, 2), IdempotencyKey = "invoice-payment-before-correction"
        });
        var invoiceId = invoice.Invoice!.Id;
        var originalLineId = invoice.Invoice.Lines.OrderBy(item => item.LineNumber).First().Id;
        var allocation = await dbContext.SupplierPaymentAllocations.SingleAsync(item => item.InvoiceId == invoiceId);
        var allocationId = allocation.Id;
        var request = new CorrectSupplierInvoiceRequest
        {
            SupplierId = supplier.Id, InvoiceId = invoiceId, ExpectedVersion = SupplierFinancialService.InvoiceVersion(invoice.Invoice),
            InvoiceNumber = "INV-CORRECTED", Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Corrected line", Quantity = 1m, UnitPrice = 50m }
            },
            Reason = "wrong line", ActorUserName = "manager", IdempotencyKey = "invoice-correction"
        };
        var corrected = await service.CorrectInvoiceAsync(request);
        var replay = await service.CorrectInvoiceAsync(request);
        var changed = await service.CorrectInvoiceAsync(request with { InvoiceNumber = "OTHER" });
        var stale = await service.CorrectInvoiceAsync(request with { IdempotencyKey = "invoice-correction-stale" });
        Assert.True(corrected.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal("replay", replay.Message);
        Assert.Equal("conflict", changed.Message);
        Assert.Equal("conflict", stale.Message);
        Assert.Equal(invoiceId, corrected.Invoice!.Id);
        Assert.Equal(originalLineId, corrected.Invoice.Lines.Single().Id);
        Assert.Equal(1, await dbContext.SupplierInvoices.CountAsync());
        Assert.Equal(1, await dbContext.SupplierPayments.CountAsync(item => item.Id == payment.Payment!.Id));
        var correctedAllocation = await dbContext.SupplierPaymentAllocations.SingleAsync(item => item.InvoiceId == invoiceId);
        Assert.Equal(allocationId, correctedAllocation.Id);
        Assert.Equal(50m, correctedAllocation.Amount);
        var audit = await dbContext.AuditLogs.SingleAsync(item => item.EntityName == "supplier_invoices" && item.Action == "correct");
        Assert.Contains("Second line", audit.BeforeJson);
        Assert.Contains("Corrected line", audit.AfterJson);
        Assert.Equal("manager", audit.ActorUserName);
        Assert.Equal("wrong line", audit.Reason);
        var statement = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(-30m, statement!.DerivedBalance);
        Assert.Equal(30m, statement.SupplierCredit);
        Assert.Equal(-30m, statement.Lines.Last().RunningBalance);
        Assert.Contains(statement.Lines, line => line.EntryType == "Invoice" && line.EntryId == invoiceId && line.Amount == 100m);
        Assert.Contains(statement.Lines, line => line.EntryType == "InvoiceCorrection" && line.EntryId == invoiceId && line.Amount == -50m);
        var increased = await service.CorrectInvoiceAsync(request with
        {
            ExpectedVersion = SupplierFinancialService.InvoiceVersion(replay.Invoice!),
            Lines = new List<SupplierInvoiceLineRequest> { new() { Description = "Corrected again", Quantity = 1m, UnitPrice = 90m } },
            IdempotencyKey = "invoice-correction-increase"
        });
        Assert.True(increased.IsSuccess);
        var increasedAllocation = await dbContext.SupplierPaymentAllocations.SingleAsync(item => item.InvoiceId == invoiceId);
        Assert.Equal(allocationId, increasedAllocation.Id);
        Assert.Equal(80m, increasedAllocation.Amount);
    }

    [Fact]
    public async Task CorrectInvoice_AllocatesPreviouslyUnrelatedSupplierCredit()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-INVOICE-CREDIT", "Credit supplier");
        var service = new SupplierFinancialService(dbContext);
        var payment = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id, Amount = 80m, OperationDate = new DateTime(2026, 1, 1), IdempotencyKey = "credit-before-invoice"
        });
        var invoice = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id, InvoiceNumber = "INV-CREDIT", OperationDate = new DateTime(2026, 1, 2),
            Lines = new List<SupplierInvoiceLineRequest> { new() { Description = "Item", Quantity = 1m, UnitPrice = 50m } },
            IdempotencyKey = "invoice-after-credit"
        });
        var corrected = await service.CorrectInvoiceAsync(new CorrectSupplierInvoiceRequest
        {
            SupplierId = supplier.Id, InvoiceId = invoice.Invoice!.Id,
            ExpectedVersion = SupplierFinancialService.InvoiceVersion(invoice.Invoice), InvoiceNumber = "INV-CREDIT",
            Lines = new List<SupplierInvoiceLineRequest> { new() { Description = "Item", Quantity = 1m, UnitPrice = 90m } },
            Reason = "wrong total", ActorUserName = "manager", IdempotencyKey = "increase-credit-invoice"
        });
        Assert.True(corrected.IsSuccess);
        var allocation = await dbContext.SupplierPaymentAllocations.SingleAsync();
        Assert.Equal(payment.Payment!.Id, allocation.PaymentId);
        Assert.Equal(invoice.Invoice.Id, allocation.InvoiceId);
        Assert.Equal(80m, allocation.Amount);
    }

    [Fact]
    public async Task CorrectPayment_PreservesAllocationHistoryAndReplaysOnce()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-CORRECT-01", "Correction supplier");
        var service = new SupplierFinancialService(dbContext);
        var invoice = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id, InvoiceNumber = "CORRECT-INV-01", OperationDate = new DateTime(2026, 1, 1),
            Lines = new List<SupplierInvoiceLineRequest> { new() { Description = "Material", Quantity = 1m, UnitPrice = 100m } },
            IdempotencyKey = "correct-invoice-01"
        });
        var payment = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id, Amount = 60m, OperationDate = new DateTime(2026, 1, 2), IdempotencyKey = "correct-payment-01"
        });
        var paymentId = payment.Payment!.Id;
        var allocation = await dbContext.SupplierPaymentAllocations.SingleAsync(item => item.PaymentId == paymentId);
        var allocationId = allocation.Id;
        var request = new CorrectSupplierPaymentRequest
        {
            SupplierId = supplier.Id, PaymentId = paymentId, ExpectedVersion = SupplierFinancialService.PaymentVersion(payment.Payment),
            Amount = 30m, Reference = "corrected", Reason = "wrong amount", ActorUserName = "manager", IdempotencyKey = "supplier-correction-01"
        };

        var corrected = await service.CorrectPaymentAsync(request);
        var replay = await service.CorrectPaymentAsync(request);
        var changedReplay = await service.CorrectPaymentAsync(request with { Amount = 20m });
        var stale = await service.CorrectPaymentAsync(request with { IdempotencyKey = "supplier-correction-stale" });

        Assert.True(invoice.IsSuccess);
        Assert.True(corrected.IsSuccess);
        Assert.True(replay.IsSuccess);
        Assert.Equal("replay", replay.Message);
        Assert.Equal("conflict", changedReplay.Message);
        Assert.Equal("conflict", stale.Message);
        Assert.Equal(1, await dbContext.SupplierPayments.CountAsync());
        var updatedAllocation = await dbContext.SupplierPaymentAllocations.SingleAsync(item => item.PaymentId == paymentId);
        Assert.Equal(allocationId, updatedAllocation.Id);
        Assert.Equal(30m, updatedAllocation.Amount);
        var audit = await dbContext.AuditLogs.SingleAsync(item => item.EntityName == "supplier_payments" && item.Action == "correct");
        Assert.Contains("\"Amount\":60", audit.BeforeJson);
        Assert.Contains("\"Amount\":30", audit.AfterJson);
        Assert.Equal("manager", audit.ActorUserName);
        Assert.Equal("wrong amount", audit.Reason);
        var statement = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(70m, statement!.DerivedBalance);
        Assert.Equal(70m, statement.Lines.Last().RunningBalance);
        Assert.Contains(statement.Lines, line => line.EntryType == "Payment" && line.EntryId == paymentId && line.Amount == -60m);
        Assert.Contains(statement.Lines, line => line.EntryType == "PaymentCorrection" && line.EntryId == paymentId && line.Amount == 30m);
        var pdfHtml = (string)typeof(StatementPdfService)
            .GetMethod("BuildSupplierStatementHtml", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
            .Invoke(null, new object[] { statement.SupplierName, statement.SupplierCode, "period", statement })!;
        Assert.Contains(System.Net.WebUtility.HtmlEncode("تصحيح دفعة"), pdfHtml);
        Assert.Contains("-30.00 ", pdfHtml);
        var increased = await service.CorrectPaymentAsync(request with
        {
            ExpectedVersion = SupplierFinancialService.PaymentVersion(replay.Payment!),
            Amount = 80m, IdempotencyKey = "supplier-correction-02"
        });
        Assert.True(increased.IsSuccess);
        var increasedAllocation = await dbContext.SupplierPaymentAllocations.SingleAsync(item => item.PaymentId == paymentId);
        Assert.Equal(allocationId, increasedAllocation.Id);
        Assert.Equal(80m, increasedAllocation.Amount);
        var increasedStatement = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(20m, increasedStatement!.DerivedBalance);
        Assert.Equal(20m, increasedStatement.Lines.Last().RunningBalance);
        Assert.Equal(2, increasedStatement.Lines.Count(line => line.EntryType == "PaymentCorrection"));
        var beforeCorrection = await service.GetSupplierStatementAsync(supplier.Id, null, DateTime.UtcNow.Date.AddDays(-1));
        Assert.Equal(40m, beforeCorrection!.DerivedBalance);
        Assert.Equal(40m, beforeCorrection.OutstandingBalance);
        Assert.False((await service.CorrectPaymentAsync(request with { Amount = 0m, IdempotencyKey = "supplier-correction-zero" })).IsSuccess);
        Assert.False((await service.CorrectPaymentAsync(request with { Reason = "", IdempotencyKey = "supplier-correction-no-reason" })).IsSuccess);
    }

    [Fact]
    public async Task ReverseInvoiceAndPayment_PreserveOriginalHistory()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-FIN-1005", "Correction Supplier");
        var service = new SupplierFinancialService(dbContext);

        var invoice = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-CORRECT",
            OperationDate = new DateTime(2026, 10, 6),
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Correction line", Quantity = 1m, UnitPrice = 100m }
            },
            IdempotencyKey = "supplier-invoice-correction"
        });

        var payment = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id,
            OperationDate = new DateTime(2026, 10, 7),
            Amount = 40m,
            IdempotencyKey = "supplier-payment-correction"
        });

        var reversedPayment = await service.ReversePaymentAsync(new ReverseSupplierPaymentRequest
        {
            SupplierId = supplier.Id,
            PaymentId = payment.Payment!.Id,
            Reason = "Posted twice by operator.",
            ReversalReference = "PAY-CORR-1",
            IdempotencyKey = "supplier-payment-reversal-correction"
        });

        Assert.True(reversedPayment.IsSuccess);
        Assert.Equal("Reversed", reversedPayment.Payment!.Status);
        Assert.Equal(1, await dbContext.SupplierPayments.CountAsync(x => x.Id == payment.Payment.Id));
        reversedPayment.Payment.ReversedAt = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);
        await dbContext.SaveChangesAsync();

        var afterPaymentReversal = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(100m, afterPaymentReversal!.DerivedBalance);
        Assert.Equal(afterPaymentReversal.DerivedBalance, afterPaymentReversal.Lines.Last().RunningBalance);
        var beforeReversal = await service.GetSupplierStatementAsync(supplier.Id, null, new DateTime(2026, 10, 31));
        Assert.Equal(60m, beforeReversal!.DerivedBalance);
        Assert.Equal(60m, beforeReversal.Lines.Last().RunningBalance);
        Assert.Equal(60m, beforeReversal.OutstandingBalance);

        var reversedInvoice = await service.ReverseInvoiceAsync(new ReverseSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceId = invoice.Invoice!.Id,
            Reason = "Incorrect purchase invoice.",
            ReversalReference = "INV-CORR-1",
            IdempotencyKey = "supplier-invoice-reversal-correction"
        });

        Assert.True(reversedInvoice.IsSuccess);
        Assert.Equal("Reversed", reversedInvoice.Invoice!.Status);
        Assert.Equal(1, await dbContext.SupplierInvoices.CountAsync(x => x.Id == invoice.Invoice.Id));
        reversedInvoice.Invoice.ReversedAt = new DateTime(2026, 11, 1, 13, 0, 0, DateTimeKind.Utc);
        await dbContext.SaveChangesAsync();

        var finalStatement = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(0m, finalStatement!.DerivedBalance);
        Assert.Equal(0m, finalStatement.OutstandingBalance);
        Assert.Equal(finalStatement.DerivedBalance, finalStatement.Lines.Last().RunningBalance);
        Assert.Contains(finalStatement.Lines, line => line.EntryType == "Invoice" && line.EntryId == invoice.Invoice.Id);
        Assert.Contains(finalStatement.Lines, line => line.EntryType == "Payment" && line.EntryId == payment.Payment.Id);
        var reversalPeriod = await service.GetSupplierStatementAsync(supplier.Id, new DateTime(2026, 11, 1), new DateTime(2026, 11, 1));
        Assert.Equal(-60m, reversalPeriod!.DerivedBalance);
        Assert.Equal(-60m, reversalPeriod.Lines.Last().RunningBalance);
        Assert.Equal(0m, reversalPeriod.OutstandingBalance);
    }

    [Fact]
    public async Task InactiveSupplierCannotCreateInvoiceOrPayment()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-FIN-1006", "Stopped Supplier", "Stopped");
        var service = new SupplierFinancialService(dbContext);

        var invoice = await service.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-INACTIVE",
            OperationDate = new DateTime(2026, 10, 8),
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Should not post", Quantity = 1m, UnitPrice = 10m }
            },
            IdempotencyKey = "supplier-invoice-inactive"
        });

        var payment = await service.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id,
            OperationDate = new DateTime(2026, 10, 8),
            Amount = 10m,
            IdempotencyKey = "supplier-payment-inactive"
        });

        Assert.False(invoice.IsSuccess);
        Assert.False(payment.IsSuccess);
        Assert.Contains("Inactive", invoice.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Inactive", payment.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SupplierStatement_FiltersInvoicesByOperationDatePeriod()
    {
        await using var dbContext = CreateDbContext();
        var supplier = await CreateSupplierAsync(dbContext, "SUP-STMT-1001", "Period Supplier");

        dbContext.SupplierInvoices.AddRange(
            new SupplierInvoice
            {
                Id = Guid.NewGuid(),
                SupplierId = supplier.Id,
                InvoiceNumber = "PINV-SEPTEMBER",
                OperationDate = new DateTime(2026, 9, 10),
                Currency = "SAR",
                TotalAmount = 100m,
                Status = "Posted",
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "ops-1"
            },
            new SupplierInvoice
            {
                Id = Guid.NewGuid(),
                SupplierId = supplier.Id,
                InvoiceNumber = "PINV-OCTOBER",
                OperationDate = new DateTime(2026, 10, 10),
                Currency = "SAR",
                TotalAmount = 200m,
                Status = "Posted",
                CreatedAt = DateTime.UtcNow,
                CreatedBy = "ops-1"
            });
        await dbContext.SaveChangesAsync();

        var service = new SupplierFinancialService(dbContext);
        var statement = await service.GetSupplierStatementAsync(
            supplier.Id,
            new DateTime(2026, 9, 1),
            new DateTime(2026, 9, 30));

        Assert.NotNull(statement);
        Assert.Equal(100m, statement!.TotalInvoiced);
        Assert.Equal(100m, statement.DerivedBalance);
        Assert.Equal(100m, statement.OutstandingBalance);
        Assert.Single(statement.Invoices);
        Assert.Equal(new DateTime(2026, 9, 1), statement.FromOperationDate);
        Assert.Equal(new DateTime(2026, 9, 30), statement.ToOperationDate);
    }

    [Fact]
    public async Task SupplierReadWritePermissions_AreDistinctAndEnforcedByRoleMembership()
    {
        await using var dbContext = CreateDbContext();

        var readPermission = new Permission
        {
            Id = Guid.NewGuid(),
            Code = "supplier_invoices.read",
            Description = "Read supplier invoices",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        var role = new Role
        {
            Id = Guid.NewGuid(),
            Name = "Supplier Reader",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        var user = new User
        {
            Id = Guid.NewGuid(),
            UserName = "supplier-reader",
            DisplayName = "Supplier Reader",
            PasswordHash = "hash",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };

        dbContext.Permissions.Add(readPermission);
        dbContext.Roles.Add(role);
        dbContext.Users.Add(user);
        dbContext.UserRoles.Add(new UserRole
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            RoleId = role.Id,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.RolePermissions.Add(new RolePermission
        {
            Id = Guid.NewGuid(),
            RoleId = role.Id,
            PermissionId = readPermission.Id,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var security = new UserSecurityService(dbContext);
        Assert.True(await security.HasPermissionAsync(user.Id, "supplier_invoices.read"));
        Assert.False(await security.HasPermissionAsync(user.Id, "supplier_invoices.create"));
        Assert.False(await security.HasPermissionAsync(user.Id, "supplier_payments.create"));
    }

    private static YasinWorkshopDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new YasinWorkshopDbContext(options);
    }

    private static async Task<Supplier> CreateSupplierAsync(
        YasinWorkshopDbContext dbContext,
        string code,
        string name,
        string status = "Active")
    {
        var service = new SupplierOperationalService(dbContext);
        var created = await service.CreateSupplierAsync(new CreateSupplierRequest
        {
            SupplierCode = code,
            Name = name,
            SupplierType = "General",
            Status = status,
            IsArchived = false
        });

        Assert.True(created.IsSuccess);
        return created.Supplier!;
    }
}
