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

        var afterPaymentReversal = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(100m, afterPaymentReversal!.DerivedBalance);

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

        var finalStatement = await service.GetSupplierStatementAsync(supplier.Id);
        Assert.Equal(0m, finalStatement!.DerivedBalance);
        Assert.Equal(0m, finalStatement.OutstandingBalance);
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
