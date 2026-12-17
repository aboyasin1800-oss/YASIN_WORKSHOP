using System.Text.Json;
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

        var outboxEntry = await dbContext.MessageOutbox.SingleAsync(x => x.TemplateCode == "customer_payment_recorded");
        using var payload = JsonDocument.Parse(outboxEntry.MessagePayload);
        Assert.Equal("65000.00", payload.RootElement.GetProperty("remainingBalance").GetString());
        Assert.Equal("الرصيد المتبقي عليكم: 65,000 ريال", payload.RootElement.GetProperty("customerBalanceText").GetString());
        Assert.Equal("دفعة {{paymentAmount}} متبقٍ {{remainingBalance}}", template.BodyTemplate);
        Assert.Equal("WhatsApp", outboxEntry.Provider);
        Assert.Equal("WhatsApp", outboxEntry.Channel);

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
    public async Task CustomerPaymentBalanceTextHandlesZeroAndNegativeBalances()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var zeroCustomerId = Guid.NewGuid();
        var negativeCustomerId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        dbContext.Customers.AddRange(
            new Customer
            {
                Id = zeroCustomerId,
                Name = "عميل رصيده صفر",
                WhatsApp = "967777111111",
                Status = "نشط",
                IsArchived = false,
                CreatedAt = now
            },
            new Customer
            {
                Id = negativeCustomerId,
                Name = "عميل رصيده سالب",
                WhatsApp = "967777222222",
                Status = "نشط",
                IsArchived = false,
                CreatedAt = now
            });
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "customer_payment_recorded",
            TemplateName = "دفعة العميل",
            Channel = "WhatsApp",
            BodyTemplate = "دفعة {{paymentAmount}} متبقٍ {{remainingBalance}}",
            IsActive = true,
            CreatedAt = now
        });
        dbContext.FinancialPostings.AddRange(
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPieceBatchCharge",
                SourceType = "Customer",
                SourceReference = zeroCustomerId.ToString("D"),
                OperationDate = now,
                Year = now.Year,
                Month = now.Month,
                Amount = 5000m,
                Direction = "Debit",
                Status = "Posted",
                CreatedAt = now
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = zeroCustomerId.ToString("D"),
                OperationDate = now,
                Year = now.Year,
                Month = now.Month,
                Amount = 5000m,
                Direction = "Credit",
                Status = "Posted",
                IdempotencyKey = "zero-balance-payment",
                CreatedAt = now
            },
            new FinancialPosting
            {
                Id = Guid.NewGuid(),
                PostingType = "CustomerPayment",
                SourceType = "Customer",
                SourceReference = negativeCustomerId.ToString("D"),
                OperationDate = now,
                Year = now.Year,
                Month = now.Month,
                Amount = 5000m,
                Direction = "Credit",
                Status = "Posted",
                IdempotencyKey = "negative-balance-payment",
                CreatedAt = now
            });
        await dbContext.SaveChangesAsync();

        var automation = CreateAutomation(dbContext);
        var zeroPayment = await dbContext.FinancialPostings.SingleAsync(x => x.IdempotencyKey == "zero-balance-payment");
        var negativePayment = await dbContext.FinancialPostings.SingleAsync(x => x.IdempotencyKey == "negative-balance-payment");

        var zeroQueue = await automation.QueueCustomerPaymentNotificationAsync(zeroPayment);
        var negativeQueue = await automation.QueueCustomerPaymentNotificationAsync(negativePayment);

        Assert.True(zeroQueue?.IsSuccess == true);
        Assert.True(negativeQueue?.IsSuccess == true);

        var zeroEntry = await dbContext.MessageOutbox.SingleAsync(x => x.RecipientReference == zeroCustomerId.ToString("D"));
        var negativeEntry = await dbContext.MessageOutbox.SingleAsync(x => x.RecipientReference == negativeCustomerId.ToString("D"));

        using var zeroPayload = JsonDocument.Parse(zeroEntry.MessagePayload);
        Assert.Equal("0.00", zeroPayload.RootElement.GetProperty("remainingBalance").GetString());
        Assert.Equal("رصيد حسابكم: صفر ريال", zeroPayload.RootElement.GetProperty("customerBalanceText").GetString());

        using var negativePayload = JsonDocument.Parse(negativeEntry.MessagePayload);
        Assert.Equal("-5000.00", negativePayload.RootElement.GetProperty("remainingBalance").GetString());
        Assert.Equal("الرصيد لكم علينا: 5,000 ريال", negativePayload.RootElement.GetProperty("customerBalanceText").GetString());

        var template = await dbContext.MessageTemplates.SingleAsync(x => x.TemplateCode == "customer_payment_recorded");
        Assert.Equal("دفعة {{paymentAmount}} متبقٍ {{remainingBalance}}", template.BodyTemplate);
        Assert.Equal("WhatsApp", template.Channel);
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
    public async Task SupplierPaymentRenderShowsZeroOutstandingAnd30000AdvanceInYemeniRial()
    {
        var options = new DbContextOptionsBuilder<YasinWorkshopDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        await using var dbContext = new YasinWorkshopDbContext(options);
        var supplier = new Supplier
        {
            Id = Guid.NewGuid(),
            SupplierCode = "SUP-RENDER",
            Name = "مورد الاختبار",
            WhatsApp = "967777123456",
            Status = "Active",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        };
        dbContext.Suppliers.Add(supplier);
        dbContext.MessageTemplates.Add(new MessageTemplate
        {
            Id = Guid.NewGuid(),
            TemplateCode = "supplier_payment_recorded",
            TemplateName = "تسجيل دفعة المورد",
            Channel = "WhatsApp",
            BodyTemplate = "السلام عليكم\nالسيد المحترم {{supplierName}}\nالرصيد المتبقي الرسمي: {{outstandingBalance}} {{currency}}.",
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var supplierService = new SupplierFinancialService(dbContext);
        var invoice = await supplierService.CreateInvoiceAsync(new CreateSupplierInvoiceRequest
        {
            SupplierId = supplier.Id,
            InvoiceNumber = "PINV-RENDER-20000",
            OperationDate = new DateTime(2026, 12, 14),
            Currency = YasinWorkshopCurrency.Code,
            Lines = new List<SupplierInvoiceLineRequest>
            {
                new() { Description = "Supplier obligation", Quantity = 1m, UnitPrice = 20000m }
            },
            IdempotencyKey = "supplier-invoice-render-20000"
        });
        Assert.True(invoice.IsSuccess);

        var payment = await supplierService.CreatePaymentAsync(new CreateSupplierPaymentRequest
        {
            SupplierId = supplier.Id,
            OperationDate = new DateTime(2026, 12, 14),
            Amount = 50000m,
            Currency = YasinWorkshopCurrency.Code,
            IdempotencyKey = "supplier-payment-render-50000"
        });
        Assert.True(payment.IsSuccess);

        var automation = CreateAutomation(dbContext);
        var result = await automation.QueueSupplierPaymentNotificationAsync(payment.Payment!);

        Assert.NotNull(result);
        Assert.True(result!.IsSuccess);
        var renderedContent = result.OutboxEntry?.RenderedContent ?? string.Empty;
        Assert.Contains("المستحق الحالي: 0.00", renderedContent);
        Assert.Contains("الرصيد المسبق: 30000.00", renderedContent);
        Assert.Contains(YasinWorkshopCurrency.DisplayName, renderedContent);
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
        var batchId = Guid.NewGuid();
        dbContext.CustomerPieceBatches.Add(new CustomerPieceBatch
        {
            Id = batchId,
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
        dbContext.CustomerPieces.Add(new CustomerPiece
        {
            Id = Guid.NewGuid(),
            BatchId = batchId,
            CustomerId = customerId,
            OperationDate = new DateTime(2026, 12, 7),
            PieceName = "قطعة خشب تجريبية",
            PageNumber = "P-1",
            AppliedUnitPrice = 10m,
            Currency = YasinWorkshopCurrency.Code,
            Status = "Posted",
            CreatedAt = DateTime.UtcNow
        });
        dbContext.FinancialPostings.Add(new FinancialPosting
        {
            Id = Guid.NewGuid(),
            PostingType = "CustomerPayment",
            SourceType = "Customer",
            SourceReference = customerId.ToString("D"),
            OperationDate = new DateTime(2026, 12, 8),
            Year = 2026,
            Month = 12,
            Amount = 20m,
            Direction = "Credit",
            Status = "Posted",
            Reference = "PDF-PAY-REF",
            CreatedAt = DateTime.UtcNow
        });
        await dbContext.SaveChangesAsync();

        var sourceStatement = await new StatementOperationalService(dbContext).GetCustomerStatementAsync(customerId, 2026, 12);
        Assert.NotNull(sourceStatement);
        Assert.Contains(sourceStatement!.PieceBatches.SelectMany(x => x.Pieces), x => x.PieceName == "قطعة خشب تجريبية");

        var pdfService = new StatementPdfService(dbContext);
        var pdf = await pdfService.CreateCustomerStatementAsync(customerId, 2026, 12);

        Assert.NotNull(pdf);
        Assert.Equal("عميل كشف PDF.pdf", pdf!.FileName);
        Assert.True(File.Exists(pdf.FilePath));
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
            Status = "نشط",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.EmployeeProductionEntries.Add(new EmployeeProductionEntry
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            OperationDate = new DateTime(2026, 12, 7),
            Quantity = 12m,
            ResolvedUnitRate = 5m,
            CalculatedAmount = 60m,
            FirstSavedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture"
        });
        dbContext.EmployeeExpenses.Add(new EmployeeExpense
        {
            Id = Guid.NewGuid(),
            EmployeeId = employeeId,
            OperationDate = new DateTime(2026, 12, 8),
            Amount = 15m,
            FirstSavedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture",
            Notes = "مصروف تجريبي"
        });
        dbContext.Suppliers.Add(new Supplier
        {
            Id = supplierId,
            SupplierCode = "SUP-PDF",
            Name = "مورد كشف PDF",
            WhatsApp = "967777123456",
            Status = "نشط",
            IsArchived = false,
            CreatedAt = DateTime.UtcNow
        });
        dbContext.SupplierInvoices.Add(new SupplierInvoice
        {
            Id = Guid.NewGuid(),
            SupplierId = supplierId,
            InvoiceNumber = "INV-PDF-001",
            Reference = "REF-PDF-INVOICE",
            OperationDate = new DateTime(2026, 12, 7),
            Currency = YasinWorkshopCurrency.Code,
            TotalAmount = 200m,
            Status = "Posted",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture"
        });
        dbContext.SupplierPayments.Add(new SupplierPayment
        {
            Id = Guid.NewGuid(),
            SupplierId = supplierId,
            OperationDate = new DateTime(2026, 12, 8),
            Currency = YasinWorkshopCurrency.Code,
            Amount = 50m,
            Status = "Posted",
            CreatedAt = DateTime.UtcNow,
            CreatedBy = "fixture",
            Reference = "REF-PDF-PAYMENT"
        });
        await dbContext.SaveChangesAsync();

        var employeeStatement = await new EmployeeFinancialService(dbContext).GetStatementAsync(employeeId, 2026, 12);
        Assert.NotNull(employeeStatement);
        Assert.Contains(employeeStatement!.ProductionEntries, x => x.Quantity == 12m);
        Assert.Contains(employeeStatement.ExpenseEntries, x => x.Amount == 15m);

        var supplierStatement = await new SupplierFinancialService(dbContext).GetSupplierStatementAsync(supplierId);
        Assert.NotNull(supplierStatement);
        Assert.Contains(supplierStatement!.Invoices, x => x.Reference == "REF-PDF-INVOICE");
        Assert.Contains(supplierStatement.Payments, x => x.Reference == "REF-PDF-PAYMENT");

        var pdfService = new StatementPdfService(dbContext);
        var employeePdf = await pdfService.CreateEmployeeStatementAsync(employeeId, 2026, 12);
        var supplierPdf = await pdfService.CreateSupplierStatementAsync(supplierId, null, null);

        Assert.NotNull(employeePdf);
        Assert.NotNull(supplierPdf);
        Assert.Equal("موظف كشف PDF.pdf", employeePdf!.FileName);
        Assert.Equal("مورد كشف PDF.pdf", supplierPdf!.FileName);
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
