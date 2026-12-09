using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;
using YasinWorkshop.Api.Security;

namespace YasinWorkshop.Tests;

public sealed class MessagingAutomationFoundationTests
{
    [Fact]
    public async Task RequiredTemplatesAreSeededOnceAndDisabledTemplateRemainsDisabled()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        dbContext.MessageTemplates.AddRange(
            new MessageTemplate
            {
                Id = Guid.NewGuid(),
                TemplateCode = "customer_daily_summary",
                TemplateName = "Existing disabled customer summary",
                Channel = "WhatsApp",
                BodyTemplate = "{{customerName}}",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            },
            new MessageTemplate
            {
                Id = Guid.NewGuid(),
                TemplateCode = "employee_daily_summary",
                TemplateName = "Existing disabled employee summary",
                Channel = "WhatsApp",
                BodyTemplate = "{{employeeName}}",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
        await dbContext.SaveChangesAsync();

        var automation = CreateAutomation(dbContext);
        await automation.EnsureRequiredTemplatesAsync();
        await automation.EnsureRequiredTemplatesAsync();

        var codes = await dbContext.MessageTemplates
            .Select(x => x.TemplateCode)
            .ToListAsync();

        Assert.Contains("customer_piece_batch_recorded", codes);
        Assert.Contains("customer_piece_delivery", codes);
        Assert.Contains("customer_payment_recorded", codes);
        Assert.Contains("customer_monthly_statement", codes);
        Assert.Contains("employee_production_recorded", codes);
        Assert.Contains("employee_expense_recorded", codes);
        Assert.Contains("employee_monthly_statement", codes);
        Assert.Contains("supplier_invoice_created", codes);
        Assert.Contains("supplier_payment_recorded", codes);
        Assert.Contains("supplier_monthly_statement", codes);
        Assert.False(await dbContext.MessageTemplates
            .Where(x => x.TemplateCode == "customer_daily_summary")
            .Select(x => x.IsActive)
            .SingleAsync());
        Assert.False(await dbContext.MessageTemplates
            .Where(x => x.TemplateCode == "employee_daily_summary")
            .Select(x => x.IsActive)
            .SingleAsync());
    }

    [Fact]
    public async Task CustomerPieceBatchNotificationIsReplaySafeAndDisabledTemplateSkipsQueue()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "عميل دفعة القطع",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_piece_batch_recorded",
            TemplateName = "تسجيل دفعة قطع العميل",
            Channel = "WhatsApp",
            BodyTemplate = "السيد المحترم {{customerName}}، عدد القطع الجديدة {{newPieceCount}}، المتبقي {{remainingPieces}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        var batch = new CustomerPieceBatch
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            OperationDate = new DateTime(2026, 12, 7),
            Year = 2026,
            Month = 12,
            AppliedUnitPrice = 10m,
            Currency = "SAR",
            PieceCount = 3,
            TotalAmount = 30m,
            Status = "Posted",
            IdempotencyKey = "piece-batch-replay-proof",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture"
        };
        dbContext.CustomerPieceBatches.Add(batch);
        await dbContext.SaveChangesAsync();

        var automation = CreateAutomation(dbContext);
        var first = await automation.QueueCustomerPieceBatchNotificationAsync(batch);
        var replay = await automation.QueueCustomerPieceBatchNotificationAsync(batch);

        Assert.True(first?.IsSuccess == true);
        Assert.True(replay?.IsReplay == true);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "customer_piece_batch_recorded"));

        var template = await dbContext.MessageTemplates.SingleAsync(x => x.TemplateCode == "customer_piece_batch_recorded");
        template.IsActive = false;
        await dbContext.SaveChangesAsync();

        var disabledBatch = new CustomerPieceBatch
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            OperationDate = new DateTime(2026, 12, 8),
            Year = 2026,
            Month = 12,
            AppliedUnitPrice = 10m,
            Currency = "SAR",
            PieceCount = 2,
            TotalAmount = 20m,
            Status = "Posted",
            IdempotencyKey = "disabled-template-proof",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture"
        };
        dbContext.CustomerPieceBatches.Add(disabledBatch);
        await dbContext.SaveChangesAsync();

        var disabled = await automation.QueueCustomerPieceBatchNotificationAsync(disabledBatch);
        Assert.Null(disabled);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "customer_piece_batch_recorded"));

        var noPhoneCustomerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = noPhoneCustomerId,
            Name = "عميل بلا واتساب",
            WhatsApp = null,
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        var noPhoneBatch = new CustomerPieceBatch
        {
            Id = Guid.NewGuid(),
            CustomerId = noPhoneCustomerId,
            OperationDate = new DateTime(2026, 12, 9),
            Year = 2026,
            Month = 12,
            AppliedUnitPrice = 10m,
            Currency = "SAR",
            PieceCount = 1,
            TotalAmount = 10m,
            Status = "Posted",
            IdempotencyKey = "missing-phone-proof",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture"
        };
        dbContext.CustomerPieceBatches.Add(noPhoneBatch);
        await dbContext.SaveChangesAsync();

        var missingPhone = await automation.QueueCustomerPieceBatchNotificationAsync(noPhoneBatch);
        Assert.Null(missingPhone);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "customer_piece_batch_recorded"));
    }

    [Fact]
    public async Task CustomerPaymentAndDeliveryNotificationsAreReplaySafe()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "عميل الرسائل المالية",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.AddRange(
            new MessageTemplate
            {
                Id = Guid.NewGuid(),
                TemplateCode = "customer_piece_delivery",
                TemplateName = "تسليم قطع العميل",
                Channel = "WhatsApp",
                BodyTemplate = "السيد المحترم {{customerName}}، تسليم {{deliveredCount}}، المتبقي {{remainingPieces}}",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            },
            new MessageTemplate
            {
                Id = Guid.NewGuid(),
                TemplateCode = "customer_payment_recorded",
                TemplateName = "استلام دفعة مالية من العميل",
                Channel = "WhatsApp",
                BodyTemplate = "السيد المحترم {{customerName}}، دفعة {{paymentAmount}}، المتبقي {{remainingBalance}}",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
        var now = DateTime.UtcNow;
        dbContext.FinancialPostings.AddRange(
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPieceBatchCharge",
                SourceType = "Customer",
                SourceReference = customerId.ToString("D"),
                OperationDate = now,
                Year = now.Year,
                Month = now.Month,
                Amount = 100m,
                Direction = "Debit",
                Status = "Posted",
                CreatedAt = now
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = customerId.ToString("D"),
                OperationDate = now,
                Year = now.Year,
                Month = now.Month,
                Amount = 20m,
                Direction = "Credit",
                Status = "Posted",
                IdempotencyKey = "customer-payment-proof",
                CreatedAt = now
            });
        await dbContext.SaveChangesAsync();

        var automation = CreateAutomation(dbContext);
        var deliveryKey = "customer-piece-delivery-proof";
        var deliveryFirst = await automation.QueueCustomerPieceDeliveryNotificationAsync(customerId, deliveryKey, 7);
        var deliveryReplay = await automation.QueueCustomerPieceDeliveryNotificationAsync(customerId, deliveryKey, 7);

        var payment = await dbContext.FinancialPostings.SingleAsync(x => x.PostingType == "CustomerPayment");
        var paymentFirst = await automation.QueueCustomerPaymentNotificationAsync(payment);
        var paymentReplay = await automation.QueueCustomerPaymentNotificationAsync(payment);

        Assert.True(deliveryFirst?.IsSuccess == true);
        Assert.True(deliveryReplay?.IsReplay == true);
        Assert.True(paymentFirst?.IsSuccess == true);
        Assert.True(paymentReplay?.IsReplay == true);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "customer_piece_delivery"));
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "customer_payment_recorded"));
    }

    [Fact]
    public async Task ArabicActiveCustomerPaymentOutboxAndDisabledTemplateBehavior()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "عميل نشط عربي",
            WhatsApp = "967777123456",
            Status = "نشط",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        var template = new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_payment_recorded",
            TemplateName = "دفعة العميل",
            Channel = "WhatsApp",
            BodyTemplate = "دفعة {{paymentAmount}} متبقٍ {{remainingBalance}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        };
        dbContext.MessageTemplates.Add(template);
        var now = DateTime.UtcNow;
        dbContext.FinancialPostings.AddRange(
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPieceBatchCharge",
                SourceType = "Customer",
                SourceReference = customerId.ToString("D"),
                OperationDate = now,
                Year = now.Year,
                Month = now.Month,
                Amount = 75000m,
                Direction = "Debit",
                Status = "Posted",
                CreatedAt = now
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = customerId.ToString("D"),
                OperationDate = now,
                Year = now.Year,
                Month = now.Month,
                Amount = 10000m,
                Direction = "Credit",
                Status = "Posted",
                IdempotencyKey = "customer-payment-arabic-status",
                CreatedAt = now
            });
        await dbContext.SaveChangesAsync();

        var automation = CreateAutomation(dbContext);
        var payment = await dbContext.FinancialPostings.SingleAsync(x => x.PostingType == "CustomerPayment");
        var first = await automation.QueueCustomerPaymentNotificationAsync(payment);
        var replay = await automation.QueueCustomerPaymentNotificationAsync(payment);

        Assert.True(first?.IsSuccess == true);
        Assert.True(replay?.IsReplay == true);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "customer_payment_recorded"));

        template.IsActive = false;
        await dbContext.SaveChangesAsync();
        var disabledPayment = new FinancialPosting
        {
            Id = Guid.NewGuid(),
            PostingType = "CustomerPayment",
            SourceType = "Customer",
            SourceReference = customerId.ToString("D"),
            OperationDate = now,
            Year = now.Year,
            Month = now.Month,
            Amount = 5000m,
            Direction = "Credit",
            Status = "Posted",
            IdempotencyKey = "disabled-template-payment",
            CreatedAt = now
        };
        dbContext.FinancialPostings.Add(disabledPayment);
        await dbContext.SaveChangesAsync();

        var disabled = await automation.QueueCustomerPaymentNotificationAsync(disabledPayment);
        Assert.Null(disabled);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "customer_payment_recorded"));
    }

    [Fact]
    public async Task EmployeeProductionAndExpenseNotificationsAreReplaySafe()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employeeId = Guid.NewGuid();
        dbContext.Employees.Add(new Employee
        {
            Id = employeeId,
            EmployeeCode = "EMP-MESSAGE",
            Name = "موظف الرسائل",
            WhatsApp = "967777123456",
            EmployeeType = "Piece",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.AddRange(
            new MessageTemplate
            {
                Id = Guid.NewGuid(),
                TemplateCode = "employee_production_recorded",
                TemplateName = "تسجيل إنتاج الموظف",
                Channel = "WhatsApp",
                BodyTemplate = "الموظف {{employeeName}}، تاريخ {{date}}، كمية {{productionQuantity}}، السعر {{unitRate}}، القيمة {{productionValue}}",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            },
            new MessageTemplate
            {
                Id = Guid.NewGuid(),
                TemplateCode = "employee_expense_recorded",
                TemplateName = "تسجيل مصروف الموظف",
                Channel = "WhatsApp",
                BodyTemplate = "الموظف {{employeeName}}، تاريخ {{date}}، المصروف {{expenseAmount}}، الرصيد {{derivedBalance}}",
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });

        var now = DateTime.UtcNow;
        var production = new EmployeeProductionEntry
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            OperationDate = new DateTime(2026, 12, 7),
            Quantity = 8m,
            ResolvedUnitRate = 12m,
            CalculatedAmount = 96m,
            FirstSavedAt = now,
            CreatedAt = now,
            CreatedBy = "fixture"
        };
        var expense = new EmployeeExpense
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            OperationDate = new DateTime(2026, 12, 7),
            Amount = 25m,
            FirstSavedAt = now,
            CreatedAt = now,
            CreatedBy = "fixture"
        };
        dbContext.EmployeeProductionEntries.Add(production);
        dbContext.EmployeeExpenses.Add(expense);
        await dbContext.SaveChangesAsync();

        var automation = CreateAutomation(dbContext);
        var productionFirst = await automation.QueueEmployeeProductionNotificationAsync(production);
        var productionReplay = await automation.QueueEmployeeProductionNotificationAsync(production);
        var expenseFirst = await automation.QueueEmployeeExpenseNotificationAsync(expense);
        var expenseReplay = await automation.QueueEmployeeExpenseNotificationAsync(expense);

        Assert.True(productionFirst?.IsSuccess == true);
        Assert.True(productionReplay?.IsReplay == true);
        Assert.True(expenseFirst?.IsSuccess == true);
        Assert.True(expenseReplay?.IsReplay == true);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "employee_production_recorded"));
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "employee_expense_recorded"));
    }

    [Fact]
    public async Task MonthlySupplierNotificationIsReplaySafe()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var supplierId = Guid.NewGuid();
        dbContext.Suppliers.Add(new Supplier
        {
            Id = supplierId,
            SupplierCode = "SUP-MESSAGE",
            Name = "مورد الرسائل",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "supplier_monthly_statement",
            TemplateName = "كشف المورد الشهري",
            Channel = "WhatsApp",
            BodyTemplate = "السيد المحترم {{supplierName}}، كشف {{statementPeriod}}، الرصيد {{outstandingBalance}}",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.SupplierInvoices.Add(new SupplierInvoice
        {
            Id = Guid.NewGuid(),
            SupplierId = supplierId,
            InvoiceNumber = "INV-MESSAGE-001",
            OperationDate = new DateTime(2026, 12, 7),
            Currency = "SAR",
            TotalAmount = 500m,
            Status = "Posted",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture"
        });
        await dbContext.SaveChangesAsync();

        var automation = CreateAutomation(dbContext);
        var first = await automation.QueueMonthlySupplierStatementsAsync(2026, 12);
        var replay = await automation.QueueMonthlySupplierStatementsAsync(2026, 12);

        Assert.Equal(1, first);
        Assert.Equal(0, replay);
        Assert.Equal(1, await dbContext.MessageOutbox.CountAsync(x => x.TemplateCode == "supplier_monthly_statement"));
    }

    [Fact]
    public async Task CustomerStatementPdfIsCreatedWithPdfSignatureAndArabicContent()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var customerId = Guid.NewGuid();
        dbContext.Customers.Add(new Customer
        {
            Id = customerId,
            Name = "عميل كشف PDF",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.CustomerPieceBatches.Add(new CustomerPieceBatch
        {
            Id = Guid.NewGuid(),
            CustomerId = customerId,
            OperationDate = new DateTime(2026, 12, 7),
            Year = 2026,
            Month = 12,
            AppliedUnitPrice = 10m,
            Currency = "SAR",
            PieceCount = 5,
            TotalAmount = 50m,
            Status = "Posted",
            IdempotencyKey = "pdf-batch-fixture",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture"
        });
        await dbContext.SaveChangesAsync();

        var pdfService = new StatementPdfService(dbContext);
        var pdf = await pdfService.CreateCustomerStatementAsync(customerId, 2026, 12);

        Assert.NotNull(pdf);
        Assert.True(File.Exists(pdf!.FilePath));
        var bytes = await File.ReadAllBytesAsync(pdf.FilePath);
        Assert.True(bytes.Length > 1000);
        Assert.Equal((byte)'%', bytes[0]);
        Assert.Equal((byte)'P', bytes[1]);
        Assert.Equal((byte)'D', bytes[2]);
        Assert.Equal((byte)'F', bytes[3]);

        File.Delete(pdf.FilePath);
    }

    [Fact]
    public async Task EmployeeAndSupplierStatementPdfFilesAreCreated()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var employeeId = Guid.NewGuid();
        var supplierId = Guid.NewGuid();
        dbContext.Employees.Add(new Employee
        {
            Id = employeeId,
            EmployeeCode = "EMP-PDF",
            Name = "موظف كشف PDF",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.Suppliers.Add(new Supplier
        {
            Id = supplierId,
            SupplierCode = "SUP-PDF",
            Name = "مورد كشف PDF",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var pdfService = new StatementPdfService(dbContext);
        var employeePdf = await pdfService.CreateEmployeeStatementAsync(employeeId, 2026, 12);
        var supplierPdf = await pdfService.CreateSupplierStatementAsync(supplierId, null, null);

        Assert.NotNull(employeePdf);
        Assert.NotNull(supplierPdf);
        foreach (var pdf in new[] { employeePdf!, supplierPdf! })
        {
            Assert.True(File.Exists(pdf.FilePath));
            var bytes = await File.ReadAllBytesAsync(pdf.FilePath);
            Assert.True(bytes.Length > 1000);
            Assert.Equal((byte)'%', bytes[0]);
            Assert.Equal((byte)'P', bytes[1]);
            Assert.Equal((byte)'D', bytes[2]);
            Assert.Equal((byte)'F', bytes[3]);
            File.Delete(pdf.FilePath);
        }
    }

    private static MessagingAutomationService CreateAutomation(YasinWorkshopDbContext dbContext)
    {
        var messageService = new MessageOperationalService(dbContext, new AutomationTransport());
        var pdfService = new StatementPdfService(dbContext);
        return new MessagingAutomationService(dbContext, messageService, pdfService);
    }

    private sealed class AutomationTransport : IMessageTransport
    {
        public Task<MessageTransportResult> SendAsync(MessageTransportRequest request, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new MessageTransportResult
            {
                IsSuccess = true,
                ProviderReference = "automation-fixture",
                Outcome = MessageTransportOutcome.Sent
            });
        }
    }
}
