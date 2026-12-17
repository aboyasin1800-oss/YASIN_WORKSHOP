using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed class MessagingAutomationService
{
    private readonly YasinWorkshopDbContext _dbContext;
    private readonly MessageOperationalService _messageService;
    private readonly StatementPdfService _pdfService;

    public MessagingAutomationService(
        YasinWorkshopDbContext dbContext,
        MessageOperationalService messageService,
        StatementPdfService pdfService)
    {
        _dbContext = dbContext;
        _messageService = messageService;
        _pdfService = pdfService;
    }

    public async Task EnsureRequiredTemplatesAsync(CancellationToken cancellationToken = default)
    {
        var deprecatedDailyTemplates = await _dbContext.MessageTemplates
            .Where(x => x.TemplateCode == "customer_daily_summary" || x.TemplateCode == "employee_daily_summary")
            .ToListAsync(cancellationToken);
        foreach (var template in deprecatedDailyTemplates)
        {
            template.IsActive = false;
            template.UpdatedAt = DateTime.UtcNow;
        }

        var required = new Dictionary<string, (string Name, string Subject, string Body)>
        {
            ["customer_piece_batch_recorded"] = (
                "تسجيل دفعة قطع العميل",
                "تسجيل دفعة قطع العميل",
                "السلام عليكم ورحمة الله وبركاته\n\nالسيد المحترم {{customerName}}\n\nتم تسجيل دفعة أكوات جديدة لكم بعدد {{newPieceCount}} قطعة.\n\nإجمالي عدد الأكوات المتبقية لدينا لكم حاليًا: {{remainingPieces}} قطعة."),
            ["customer_piece_delivery"] = (
                "تسليم قطع العميل",
                "تسليم قطع العميل",
                "السلام عليكم ورحمة الله وبركاته\n\nالسيد المحترم {{customerName}}\n\nتم تسليم عدد {{deliveredCount}} قطعة من أكواتكم.\n\nالمتبقي لدينا لكم بعد التسليم: {{remainingPieces}} قطعة."),
            ["customer_payment_recorded"] = (
                "استلام دفعة مالية من العميل",
                "استلام دفعة مالية من العميل",
                "السلام عليكم ورحمة الله وبركاته\n\nالسيد المحترم {{customerName}}\n\nتم إضافة دفعة إلى حسابكم بمبلغ {{paymentAmount}}.\n\nالمبلغ المتبقي عليكم بعد هذه الدفعة: {{remainingBalance}}."),
            ["customer_monthly_statement"] = (
                "كشف حساب العميل الشهري",
                "كشف حساب العميل الشهري",
                "السلام عليكم ورحمة الله وبركاته\n\nالسيد المحترم {{customerName}}\n\nكشف حسابكم لشهر {{month}} سنة {{year}} مرفق. الرصيد الرسمي المتبقي: {{derivedBalance}} {{currency}}."),
            ["employee_production_recorded"] = (
                "تسجيل إنتاج الموظف",
                "تسجيل إنتاج الموظف",
                "السلام عليكم ورحمة الله وبركاته\n\nالموظف: {{employeeName}}\nتاريخ العملية: {{date}}\nكمية الإنتاج المسجلة: {{productionQuantity}}\nالسعر الرسمي المطبق: {{unitRate}} {{currency}}\nقيمة الإنتاج المسجل: {{productionValue}} {{currency}}."),
            ["employee_expense_recorded"] = (
                "تسجيل مصروف الموظف",
                "تسجيل مصروف الموظف",
                "السلام عليكم ورحمة الله وبركاته\n\nالموظف: {{employeeName}}\nتم تسجيل مصروف أو سحب بمبلغ {{expenseAmount}} {{currency}} بتاريخ {{date}}.\nالرصيد أو الاستحقاق بعد العملية: {{derivedBalance}} {{currency}}."),
            ["employee_monthly_statement"] = (
                "كشف الموظف الشهري",
                "كشف الموظف الشهري",
                "السلام عليكم ورحمة الله وبركاته\n\nالموظف: {{employeeName}}\nكشف الموظف للفترة {{statementPeriod}} مرفق. الرصيد أو الاستحقاق الرسمي: {{derivedBalance}} {{currency}}."),
            ["supplier_invoice_created"] = (
                "تسجيل فاتورة المورد",
                "تسجيل فاتورة المورد",
                "السلام عليكم ورحمة الله وبركاته\n\nالسيد المحترم {{supplierName}}\nتم تسجيل فاتورة برقم {{invoiceNumber}} بتاريخ {{date}} بإجمالي {{invoiceTotal}} {{currency}}.\nالرصيد الرسمي المتبقي: {{outstandingBalance}} {{currency}}."),
            ["supplier_payment_recorded"] = (
                "تسجيل دفعة المورد",
                "تسجيل دفعة المورد",
                "السلام عليكم ورحمة الله وبركاته\n\nالسيد المحترم {{supplierName}}\nتم تسجيل دفعة بمبلغ {{paymentAmount}} {{currency}} بتاريخ {{date}}.\nالمستحق الحالي: {{outstandingBalance}} {{currency}}\nالرصيد المسبق: {{supplierCredit}} {{currency}}."),
            ["supplier_monthly_statement"] = (
                "كشف المورد الشهري",
                "كشف المورد الشهري",
                "السلام عليكم ورحمة الله وبركاته\n\nالسيد المحترم {{supplierName}}\nكشف المورد للفترة {{statementPeriod}} مرفق. الرصيد الرسمي المتبقي: {{outstandingBalance}} {{currency}}.")
        };

        var existingCodes = await _dbContext.MessageTemplates
            .AsNoTracking()
            .Select(x => x.TemplateCode)
            .ToListAsync(cancellationToken);

        foreach (var (code, content) in required)
        {
            if (existingCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            _dbContext.MessageTemplates.Add(new MessageTemplate
            {
                Id = Guid.NewGuid(),
                TemplateCode = code,
                TemplateName = content.Name,
                Subject = content.Subject,
                Channel = "WhatsApp",
                BodyTemplate = content.Body,
                IsActive = true,
                CreatedAt = DateTime.UtcNow
            });
        }

        await _dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> QueueMonthlyCustomerStatementsAsync(int year, int month, CancellationToken cancellationToken = default)
    {
        var queued = 0;
        var monthStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var monthEnd = monthStart.AddMonths(1);
        var establishment = await GetEstablishmentNameAsync(cancellationToken);

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "customer_monthly_statement" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return 0;
        }

        var customers = await _dbContext.Customers
            .AsNoTracking()
            .Where(x => !x.IsArchived && x.Status == "Active" && x.WhatsApp != null)
            .ToListAsync(cancellationToken);

        foreach (var customer in customers)
        {
            var hasBatches = await _dbContext.CustomerPieceBatches
                .AsNoTracking()
                .AnyAsync(x => x.CustomerId == customer.Id && x.Status == "Posted" && x.OperationDate >= monthStart && x.OperationDate < monthEnd, cancellationToken);
            var hasPostings = await _dbContext.FinancialPostings
                .AsNoTracking()
                .AnyAsync(x => x.SourceType == "Customer" && x.SourceReference == customer.Id.ToString("D") && x.Status == "Posted" && x.OperationDate >= monthStart && x.OperationDate < monthEnd, cancellationToken);
            if (!hasBatches && !hasPostings)
            {
                continue;
            }

            var statement = await new StatementOperationalService(_dbContext).GetCustomerStatementAsync(customer.Id, year, month);
            if (statement is null)
            {
                continue;
            }

            var pdf = await _pdfService.CreateCustomerStatementAsync(customer.Id, year, month, cancellationToken);
            if (pdf is null)
            {
                continue;
            }

            var idempotencyKey = $"monthly-customer-{customer.Id:D}-{year:0000}{month:00}-customer_monthly_statement";
            var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["recipientName"] = customer.Name,
                ["customerName"] = customer.Name,
                ["year"] = year,
                ["month"] = month,
                ["statementPeriod"] = $"{year:0000}-{month:00}",
                ["derivedBalance"] = statement.DerivedBalance.HasValue ? $"{statement.DerivedBalance.Value:F2}" : "غير ممثل رسميًا",
                ["currency"] = YasinWorkshopCurrency.ToDisplay(statement.Currency),
                ["establishmentName"] = establishment,
                ["_attachmentReference"] = pdf.FilePath,
                ["_attachmentFileName"] = pdf.FileName,
                ["_attachmentMimeType"] = pdf.MimeType
            });

            var queuedResult = await _messageService.QueueMessageAsync(new EnqueueMessageRequest
            {
                IdempotencyKey = idempotencyKey,
                MessageKey = idempotencyKey,
                TemplateCode = "customer_monthly_statement",
                Provider = "WhatsApp",
                Channel = "WhatsApp",
                RecipientType = "Customer",
                RecipientReference = customer.Id.ToString("D"),
                MessageType = "MonthlyStatement",
                Payload = payload,
                CorrelationId = idempotencyKey,
                AttachmentReference = pdf.FilePath,
                AttachmentFileName = pdf.FileName,
                AttachmentMimeType = pdf.MimeType
            }, cancellationToken);
            if (queuedResult.IsSuccess && !queuedResult.IsReplay)
            {
                queued++;
            }
        }

        return queued;
    }

    public async Task<int> QueueMonthlyEmployeeStatementsAsync(int year, int month, CancellationToken cancellationToken = default)
    {
        var queued = 0;
        var monthStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var monthEnd = monthStart.AddMonths(1);
        var establishment = await GetEstablishmentNameAsync(cancellationToken);

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "employee_monthly_statement" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return 0;
        }

        var employees = await _dbContext.Employees
            .AsNoTracking()
            .Where(x => !x.IsArchived && x.Status == "Active" && x.WhatsApp != null)
            .ToListAsync(cancellationToken);

        foreach (var employee in employees)
        {
            var hasProduction = await _dbContext.EmployeeProductionEntries
                .AsNoTracking()
                .AnyAsync(x => x.EmployeeId == employee.Id && x.OperationDate >= monthStart && x.OperationDate < monthEnd, cancellationToken);
            var hasExpense = await _dbContext.EmployeeExpenses
                .AsNoTracking()
                .AnyAsync(x => x.EmployeeId == employee.Id && x.OperationDate >= monthStart && x.OperationDate < monthEnd, cancellationToken);
            var hasDebt = await _dbContext.EmployeeDebts
                .AsNoTracking()
                .AnyAsync(x => x.EmployeeId == employee.Id && x.CreatedAt >= monthStart && x.CreatedAt < monthEnd, cancellationToken);
            var hasRecovery = await _dbContext.EmployeeDebtRecoveries
                .AsNoTracking()
                .AnyAsync(x => x.EmployeeId == employee.Id && x.CreatedAt >= monthStart && x.CreatedAt < monthEnd, cancellationToken);
            if (!hasProduction && !hasExpense && !hasDebt && !hasRecovery)
            {
                continue;
            }

            var statement = await new EmployeeFinancialService(_dbContext).GetStatementAsync(employee.Id, year, month);
            if (statement is null)
            {
                continue;
            }

            var pdf = await _pdfService.CreateEmployeeStatementAsync(employee.Id, year, month, cancellationToken);
            if (pdf is null)
            {
                continue;
            }

            var idempotencyKey = $"monthly-employee-{employee.Id:D}-{year:0000}{month:00}-employee_monthly_statement";
            var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["recipientName"] = employee.Name,
                ["employeeName"] = employee.Name,
                ["employeeCode"] = employee.EmployeeCode,
                ["year"] = year,
                ["month"] = month,
                ["statementPeriod"] = $"{year:0000}-{month:00}",
                ["derivedBalance"] = $"{statement.DerivedBalance:F2}",
                ["outstandingBalance"] = $"{statement.OutstandingDebt:F2}",
                ["currency"] = YasinWorkshopCurrency.DisplayName,
                ["establishmentName"] = establishment,
                ["_attachmentReference"] = pdf.FilePath,
                ["_attachmentFileName"] = pdf.FileName,
                ["_attachmentMimeType"] = pdf.MimeType
            });

            var queuedResult = await _messageService.QueueMessageAsync(new EnqueueMessageRequest
            {
                IdempotencyKey = idempotencyKey,
                MessageKey = idempotencyKey,
                TemplateCode = "employee_monthly_statement",
                Provider = "WhatsApp",
                Channel = "WhatsApp",
                RecipientType = "Employee",
                RecipientReference = employee.Id.ToString("D"),
                MessageType = "MonthlyStatement",
                Payload = payload,
                CorrelationId = idempotencyKey,
                AttachmentReference = pdf.FilePath,
                AttachmentFileName = pdf.FileName,
                AttachmentMimeType = pdf.MimeType
            }, cancellationToken);

            if (queuedResult.IsSuccess && !queuedResult.IsReplay)
            {
                queued++;
            }
        }

        return queued;
    }

    public async Task<MessageQueueResult?> QueueCustomerPieceBatchNotificationAsync(CustomerPieceBatch batch, CancellationToken cancellationToken = default)
    {
        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == batch.CustomerId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (customer is null || string.IsNullOrWhiteSpace(customer.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "customer_piece_batch_recorded" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var remainingPieces = await _dbContext.CustomerPieces
            .CountAsync(x => x.CustomerId == customer.Id && !x.IsDelivered, cancellationToken);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = customer.Name,
            ["customerName"] = customer.Name,
            ["newPieceCount"] = batch.PieceCount,
            ["remainingPieces"] = remainingPieces,
            ["currency"] = YasinWorkshopCurrency.ToDisplay(batch.Currency)
        });

        var idempotencyKey = $"customer-piece-batch-{batch.Id:D}-customer_piece_batch_recorded";
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "customer_piece_batch_recorded",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Customer",
            RecipientReference = customer.Id.ToString("D"),
            MessageType = "CustomerPieceBatch",
            Payload = payload,
            CorrelationId = idempotencyKey
        }, cancellationToken);
    }

    public async Task<MessageQueueResult?> QueueCustomerPieceDeliveryNotificationAsync(
        Guid customerId,
        string operationIdempotencyKey,
        int deliveredCount,
        CancellationToken cancellationToken = default)
    {
        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == customerId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (customer is null || string.IsNullOrWhiteSpace(customer.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "customer_piece_delivery" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var remainingPieces = await _dbContext.CustomerPieces
            .CountAsync(x => x.CustomerId == customer.Id && !x.IsDelivered, cancellationToken);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = customer.Name,
            ["customerName"] = customer.Name,
            ["deliveredCount"] = deliveredCount,
            ["remainingPieces"] = remainingPieces
        });

        var idempotencyKey = operationIdempotencyKey.Trim();
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "customer_piece_delivery",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Customer",
            RecipientReference = customer.Id.ToString("D"),
            MessageType = "CustomerPieceDelivery",
            Payload = payload,
            CorrelationId = idempotencyKey
        }, cancellationToken);
    }

    private static string BuildCustomerBalanceText(decimal remainingBalance)
    {
        if (remainingBalance == 0m)
        {
            return "رصيد حسابكم: صفر ريال";
        }

        var absoluteBalance = decimal.Round(Math.Abs(remainingBalance), 2, MidpointRounding.AwayFromZero);
        var formattedBalance = absoluteBalance == decimal.Truncate(absoluteBalance)
            ? absoluteBalance.ToString("N0", CultureInfo.InvariantCulture)
            : absoluteBalance.ToString("N2", CultureInfo.InvariantCulture);

        return remainingBalance > 0m
            ? $"الرصيد المتبقي عليكم: {formattedBalance} ريال"
            : $"الرصيد لكم علينا: {formattedBalance} ريال";
    }

    public async Task<MessageQueueResult?> QueueCustomerPaymentNotificationAsync(FinancialPosting payment, CancellationToken cancellationToken = default)
    {
        if (!Guid.TryParse(payment.SourceReference, out var customerId))
        {
            return null;
        }

        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == customerId && !x.IsArchived, cancellationToken);
        if (customer is null || !CustomerStatusPolicy.IsActive(customer.Status) || string.IsNullOrWhiteSpace(customer.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "customer_payment_recorded" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var postings = await _dbContext.FinancialPostings
            .AsNoTracking()
            .Where(x => x.SourceType == "Customer" && x.SourceReference == customerId.ToString("D") && x.Status == "Posted")
            .ToListAsync(cancellationToken);
        var debits = postings.Where(x => x.Direction == "Debit").Sum(x => x.Amount);
        var credits = postings.Where(x => x.Direction == "Credit").Sum(x => x.Amount);
        var remainingBalance = decimal.Round(debits - credits, 4, MidpointRounding.AwayFromZero);
        var customerBalanceText = BuildCustomerBalanceText(remainingBalance);
        var monthlyPrice = await _dbContext.CustomerMonthlyPrices
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.CustomerId == customerId &&
                x.Year == payment.OperationDate.Year &&
                x.Month == payment.OperationDate.Month,
                cancellationToken);
        var batch = await _dbContext.CustomerPieceBatches
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.CustomerId == customerId &&
                x.Year == payment.OperationDate.Year &&
                x.Month == payment.OperationDate.Month,
                cancellationToken);
        var currency = !string.IsNullOrWhiteSpace(monthlyPrice?.Currency)
            ? monthlyPrice.Currency.Trim()
            : !string.IsNullOrWhiteSpace(batch?.Currency)
                ? batch.Currency.Trim()
                : "غير محدد";

        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = customer.Name,
            ["customerName"] = customer.Name,
            ["paymentAmount"] = $"{payment.Amount:F2}",
            ["remainingBalance"] = $"{remainingBalance:F2}",
            ["customerBalanceText"] = customerBalanceText,
            ["currency"] = YasinWorkshopCurrency.ToDisplay(currency)
        });

        var idempotencyKey = $"customer-payment-{payment.Id:D}-customer_payment_recorded";
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "customer_payment_recorded",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Customer",
            RecipientReference = customer.Id.ToString("D"),
            MessageType = "CustomerPayment",
            Payload = payload,
            CorrelationId = idempotencyKey
        }, cancellationToken);
    }

    public async Task<MessageQueueResult?> QueueEmployeeProductionNotificationAsync(EmployeeProductionEntry production, CancellationToken cancellationToken = default)
    {
        var employee = await _dbContext.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == production.EmployeeId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (employee is null || string.IsNullOrWhiteSpace(employee.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "employee_production_recorded" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = employee.Name,
            ["employeeName"] = employee.Name,
            ["employeeCode"] = employee.EmployeeCode,
            ["date"] = production.OperationDate.ToString("yyyy-MM-dd"),
            ["productionQuantity"] = $"{production.Quantity:F2}",
            ["unitRate"] = $"{production.ResolvedUnitRate:F2}",
            ["productionValue"] = $"{production.CalculatedAmount:F2}",
            ["currency"] = YasinWorkshopCurrency.DisplayName
        });

        var idempotencyKey = $"employee-production-{production.Id:D}-employee_production_recorded";
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "employee_production_recorded",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Employee",
            RecipientReference = employee.Id.ToString("D"),
            MessageType = "EmployeeProduction",
            Payload = payload,
            CorrelationId = idempotencyKey
        }, cancellationToken);
    }

    public async Task<MessageQueueResult?> QueueEmployeeExpenseNotificationAsync(EmployeeExpense expense, CancellationToken cancellationToken = default)
    {
        var employee = await _dbContext.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == expense.EmployeeId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (employee is null || string.IsNullOrWhiteSpace(employee.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "employee_expense_recorded" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var statement = await new EmployeeFinancialService(_dbContext).GetStatementAsync(expense.EmployeeId, expense.OperationDate.Year, expense.OperationDate.Month);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = employee.Name,
            ["employeeName"] = employee.Name,
            ["employeeCode"] = employee.EmployeeCode,
            ["date"] = expense.OperationDate.ToString("yyyy-MM-dd"),
            ["expenseAmount"] = $"{expense.Amount:F2}",
            ["derivedBalance"] = $"{statement?.DerivedBalance ?? 0m:F2}",
            ["outstandingBalance"] = $"{statement?.OutstandingDebt ?? 0m:F2}",
            ["currency"] = YasinWorkshopCurrency.DisplayName
        });

        var idempotencyKey = $"employee-expense-{expense.Id:D}-employee_expense_recorded";
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "employee_expense_recorded",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Employee",
            RecipientReference = employee.Id.ToString("D"),
            MessageType = "EmployeeExpense",
            Payload = payload,
            CorrelationId = idempotencyKey
        }, cancellationToken);
    }

    public async Task<MessageQueueResult?> QueueSupplierInvoiceNotificationAsync(SupplierInvoice invoice, CancellationToken cancellationToken = default)
    {
        var supplier = await _dbContext.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == invoice.SupplierId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (supplier is null || string.IsNullOrWhiteSpace(supplier.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "supplier_invoice_created" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var itemCount = await _dbContext.SupplierInvoiceLines.CountAsync(x => x.InvoiceId == invoice.Id, cancellationToken);
        var statement = await new SupplierFinancialService(_dbContext).GetSupplierStatementAsync(supplier.Id);
        var establishment = await GetEstablishmentNameAsync(cancellationToken);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = supplier.Name,
            ["supplierName"] = supplier.Name,
            ["date"] = invoice.OperationDate.ToString("yyyy-MM-dd"),
            ["invoiceNumber"] = invoice.InvoiceNumber,
            ["invoiceItemCount"] = itemCount,
            ["invoiceTotal"] = $"{invoice.TotalAmount:F2}",
            ["currency"] = YasinWorkshopCurrency.ToDisplay(invoice.Currency),
            ["outstandingBalance"] = $"{statement?.OutstandingBalance ?? 0m:F2}",
            ["establishmentName"] = establishment
        });

        var idempotencyKey = $"supplier-invoice-{invoice.Id:D}-supplier_invoice_created";
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "supplier_invoice_created",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Supplier",
            RecipientReference = supplier.Id.ToString("D"),
            MessageType = "SupplierInvoice",
            Payload = payload,
            CorrelationId = idempotencyKey
        }, cancellationToken);
    }

    public async Task<MessageQueueResult?> QueueSupplierPaymentNotificationAsync(SupplierPayment payment, CancellationToken cancellationToken = default)
    {
        var supplier = await _dbContext.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == payment.SupplierId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (supplier is null || string.IsNullOrWhiteSpace(supplier.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "supplier_payment_recorded" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var allocations = await _dbContext.SupplierPaymentAllocations
            .AsNoTracking()
            .Where(x => x.PaymentId == payment.Id && x.Status == "Allocated")
            .ToListAsync(cancellationToken);
        var invoiceNumbers = new List<string>();
        foreach (var allocation in allocations)
        {
            var invoiceNumber = await _dbContext.SupplierInvoices
                .AsNoTracking()
                .Where(x => x.Id == allocation.InvoiceId)
                .Select(x => x.InvoiceNumber)
                .FirstOrDefaultAsync(cancellationToken);
            if (!string.IsNullOrWhiteSpace(invoiceNumber))
            {
                invoiceNumbers.Add(invoiceNumber);
            }
        }

        var statement = await new SupplierFinancialService(_dbContext).GetSupplierStatementAsync(supplier.Id);
        var establishment = await GetEstablishmentNameAsync(cancellationToken);
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = supplier.Name,
            ["supplierName"] = supplier.Name,
            ["date"] = payment.OperationDate.ToString("yyyy-MM-dd"),
            ["paymentAmount"] = $"{payment.Amount:F2}",
            ["paymentReference"] = string.IsNullOrWhiteSpace(payment.Reference) ? "غير موفّر" : payment.Reference,
            ["allocatedInvoices"] = invoiceNumbers.Count == 0 ? "لا توجد تخصيصات مدخلة رسميًا" : string.Join("، ", invoiceNumbers.Distinct()),
            ["currency"] = YasinWorkshopCurrency.ToDisplay(payment.Currency),
            ["outstandingBalance"] = $"{statement?.OutstandingBalance ?? 0m:F2}",
            ["supplierCredit"] = $"{statement?.SupplierCredit ?? 0m:F2}",
            ["establishmentName"] = establishment
        });

        var idempotencyKey = $"supplier-payment-{payment.Id:D}-supplier_payment_recorded";
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "supplier_payment_recorded",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Supplier",
            RecipientReference = supplier.Id.ToString("D"),
            MessageType = "SupplierPayment",
            Payload = payload,
            CorrelationId = idempotencyKey
        }, cancellationToken);
    }

    public async Task<int> QueueMonthlySupplierStatementsAsync(int year, int month, CancellationToken cancellationToken = default)
    {
        var queued = 0;
        var monthStart = new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var monthEnd = monthStart.AddMonths(1);

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "supplier_monthly_statement" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return 0;
        }

        var suppliers = await _dbContext.Suppliers
            .AsNoTracking()
            .Where(x => !x.IsArchived && x.Status == "Active" && x.WhatsApp != null)
            .ToListAsync(cancellationToken);

        foreach (var supplier in suppliers)
        {
            var hasInvoice = await _dbContext.SupplierInvoices
                .AsNoTracking()
                .AnyAsync(x => x.SupplierId == supplier.Id && x.OperationDate >= monthStart && x.OperationDate < monthEnd, cancellationToken);
            var hasPayment = await _dbContext.SupplierPayments
                .AsNoTracking()
                .AnyAsync(x => x.SupplierId == supplier.Id && x.OperationDate >= monthStart && x.OperationDate < monthEnd, cancellationToken);
            if (!hasInvoice && !hasPayment)
            {
                continue;
            }

            var pdf = await _pdfService.CreateSupplierStatementAsync(supplier.Id, monthStart, monthEnd.AddTicks(-1), cancellationToken);
            if (pdf is null)
            {
                continue;
            }

            var statement = await new SupplierFinancialService(_dbContext).GetSupplierStatementAsync(supplier.Id, monthStart, monthEnd);
            var establishment = await GetEstablishmentNameAsync(cancellationToken);
            var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["recipientName"] = supplier.Name,
                ["supplierName"] = supplier.Name,
                ["year"] = year,
                ["month"] = month,
                ["statementPeriod"] = $"{year:0000}-{month:00}",
                ["outstandingBalance"] = $"{statement?.OutstandingBalance ?? 0m:F2}",
                ["currency"] = YasinWorkshopCurrency.ToDisplay(statement?.Currency),
                ["establishmentName"] = establishment,
                ["_attachmentReference"] = pdf.FilePath,
                ["_attachmentFileName"] = pdf.FileName,
                ["_attachmentMimeType"] = pdf.MimeType
            });

            var idempotencyKey = $"monthly-supplier-{supplier.Id:D}-{year:0000}{month:00}-supplier_monthly_statement";
            var queuedResult = await _messageService.QueueMessageAsync(new EnqueueMessageRequest
            {
                IdempotencyKey = idempotencyKey,
                MessageKey = idempotencyKey,
                TemplateCode = "supplier_monthly_statement",
                Provider = "WhatsApp",
                Channel = "WhatsApp",
                RecipientType = "Supplier",
                RecipientReference = supplier.Id.ToString("D"),
                MessageType = "MonthlyStatement",
                Payload = payload,
                CorrelationId = idempotencyKey,
                AttachmentReference = pdf.FilePath,
                AttachmentFileName = pdf.FileName,
                AttachmentMimeType = pdf.MimeType
            }, cancellationToken);

            if (queuedResult.IsSuccess && !queuedResult.IsReplay)
            {
                queued++;
            }
        }

        return queued;
    }

    public async Task<MessageQueueResult?> QueueManualSupplierStatementAsync(Guid supplierId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default)
    {
        var supplier = await _dbContext.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == supplierId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (supplier is null || string.IsNullOrWhiteSpace(supplier.WhatsApp))
        {
            return null;
        }

        var templateActive = await _dbContext.MessageTemplates
            .AsNoTracking()
            .AnyAsync(x => x.TemplateCode == "supplier_monthly_statement" && x.IsActive, cancellationToken);
        if (!templateActive)
        {
            return null;
        }

        var pdf = await _pdfService.CreateSupplierStatementAsync(supplierId, from, to, cancellationToken);
        if (pdf is null)
        {
            return null;
        }

        var statement = await new SupplierFinancialService(_dbContext).GetSupplierStatementAsync(supplierId, from, to);
        var establishment = await GetEstablishmentNameAsync(cancellationToken);
        var period = from.HasValue && to.HasValue
            ? $"{from.Value:yyyy-MM-dd} إلى {to.Value:yyyy-MM-dd}"
            : "كل الفترة المتاحة";
        var payload = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["recipientName"] = supplier.Name,
            ["supplierName"] = supplier.Name,
            ["statementPeriod"] = period,
            ["outstandingBalance"] = $"{statement?.OutstandingBalance ?? 0m:F2}",
            ["currency"] = YasinWorkshopCurrency.ToDisplay(statement?.Currency),
            ["establishmentName"] = establishment,
            ["_attachmentReference"] = pdf.FilePath,
            ["_attachmentFileName"] = pdf.FileName,
            ["_attachmentMimeType"] = pdf.MimeType
        });

        var idempotencyKey = $"supplier-statement-{supplierId:D}-{from?.ToString("yyyyMMdd") ?? "start"}-{to?.ToString("yyyyMMdd") ?? "end"}-supplier_monthly_statement";
        return await _messageService.QueueMessageAsync(new EnqueueMessageRequest
        {
            IdempotencyKey = idempotencyKey,
            MessageKey = idempotencyKey,
            TemplateCode = "supplier_monthly_statement",
            Provider = "WhatsApp",
            Channel = "WhatsApp",
            RecipientType = "Supplier",
            RecipientReference = supplierId.ToString("D"),
            MessageType = "SupplierStatement",
            Payload = payload,
            CorrelationId = idempotencyKey,
            AttachmentReference = pdf.FilePath,
            AttachmentFileName = pdf.FileName,
            AttachmentMimeType = pdf.MimeType
        }, cancellationToken);
    }

    private async Task<string> GetEstablishmentNameAsync(CancellationToken cancellationToken)
    {
        var setting = await _dbContext.AppSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Key == "CompanyName" ||
                x.Key == "EstablishmentName" ||
                x.Key == "FacilityName",
                cancellationToken);
        return string.IsNullOrWhiteSpace(setting?.Value) ? "YASIN_WORKSHOP" : setting.Value.Trim();
    }
}
