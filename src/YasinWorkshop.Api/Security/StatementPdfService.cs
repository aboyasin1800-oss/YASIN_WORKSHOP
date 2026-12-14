using System.Diagnostics;
using System.Text;
using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record StatementPdfFile
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string MimeType { get; init; } = "application/pdf";
}

public sealed class StatementPdfService
{
    private readonly YasinWorkshopDbContext _dbContext;

    public StatementPdfService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<StatementPdfFile?> CreateCustomerStatementAsync(Guid customerId, int year, int month, CancellationToken cancellationToken = default)
    {
        var customer = await _dbContext.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == customerId && !x.IsArchived, cancellationToken);
        if (customer is null || !CustomerStatusPolicy.IsActive(customer.Status))
        {
            return null;
        }

        var statement = await new StatementOperationalService(_dbContext).GetCustomerStatementAsync(customerId, year, month);
        if (statement is null)
        {
            return null;
        }

        var establishment = await GetEstablishmentNameAsync(cancellationToken);
        var period = $"{year:0000}-{month:00}";
        var balanceText = statement.HasFinancialLedger && statement.DerivedBalance.HasValue
            ? $"{statement.DerivedBalance.Value:F2} {YasinWorkshopCurrency.DisplayName}"
            : "الرصيد المالي غير ممثل رسميًا لهذه الفترة";

        var lines = new List<string>
        {
            $"المنشأة: {establishment}",
            $"اسم العميل: {customer.Name}",
            $"الفترة: {period}",
            "الملخص:",
            $"سعر القطعة المعتمد للشهر: {statement.MonthlyRate?.ToString("F2") ?? statement.PieceBatches.FirstOrDefault()?.AppliedUnitPrice.ToString("F2") ?? "-"} {YasinWorkshopCurrency.DisplayName}",
            $"عدد القطع: {statement.PieceCount}",
            $"مجموع قيمة القطع: {statement.PieceBatchTotal:F2} {YasinWorkshopCurrency.DisplayName}",
            $"مجموع الدفعات: {statement.TotalCredits:F2} {YasinWorkshopCurrency.DisplayName}",
            $"المتبقي: {statement.DerivedBalance?.ToString("F2") ?? "غير ممثل رسميًا"} {YasinWorkshopCurrency.DisplayName}",
            "تفاصيل القطع:",
        };

        foreach (var batch in statement.PieceBatches)
        {
            foreach (var piece in batch.Pieces)
            {
                lines.Add($"القطعة: {piece.PieceName} | رقم الصفحة: {piece.PageNumber} | التاريخ: {batch.OperationDate:yyyy-MM-dd}");
            }
        }

        lines.Add("حركات الدفع:");
        foreach (var posting in statement.Lines)
        {
            if (posting.PostingType == "CustomerPayment")
            {
                var details = $"دفعة بتاريخ {posting.OperationDate:yyyy-MM-dd}: {posting.Amount:F2} {YasinWorkshopCurrency.DisplayName}";
                if (!string.IsNullOrWhiteSpace(posting.Reference)) details += $" | المرجع: {posting.Reference}";
                lines.Add(details);
            }
        }

        lines.Add($"الرصيد الختامي: {balanceText}");
        lines.Add($"تاريخ إنشاء الكشف: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");

        var fileName = $"customer-statement-{customerId:N}-{year:0000}-{month:00}-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf";
        return CreatePdf(fileName, "كشف العميل", lines);
    }

    public async Task<StatementPdfFile?> CreateEmployeeStatementAsync(Guid employeeId, int year, int month, CancellationToken cancellationToken = default)
    {
        var employee = await _dbContext.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == employeeId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (employee is null)
        {
            return null;
        }

        var statement = await new EmployeeFinancialService(_dbContext).GetStatementAsync(employeeId, year, month);
        if (statement is null)
        {
            return null;
        }

        var establishment = await GetEstablishmentNameAsync(cancellationToken);
        var period = $"{year:0000}-{month:00}";
        var productionQuantity = statement.ProductionEntries.Sum(x => x.Quantity);
        var lines = new List<string>
        {
            $"المنشأة: {establishment}",
            $"اسم الموظف: {employee.Name}",
            $"رمز الموظف: {employee.EmployeeCode}",
            $"الفترة: {period}",
            "الملخص:",
            $"مجموع عدد القطع المنتجة: {productionQuantity:F2}",
            $"مجموع قيمة القطع: {statement.ProductionEarnings:F2} {YasinWorkshopCurrency.DisplayName}",
            $"مجموع المصروف: {statement.ExpenseTotal:F2} {YasinWorkshopCurrency.DisplayName}",
            $"الرصيد النهائي: {statement.DerivedBalance:F2} {YasinWorkshopCurrency.DisplayName}",
            $"الراتب أو التعويض المعتمد: {statement.MonthlySalaryEntitlement:F2} {YasinWorkshopCurrency.DisplayName}",
            $"التسويات: {statement.Settlements:F2} {YasinWorkshopCurrency.DisplayName}",
            $"الديون المنشأة: {statement.DebtCreated:F2} {YasinWorkshopCurrency.DisplayName}",
            $"استرداد الديون: {statement.DebtRecovery:F2} {YasinWorkshopCurrency.DisplayName}",
            $"الديون الجارية: {statement.OutstandingDebt:F2} {YasinWorkshopCurrency.DisplayName}",
            "تفاصيل الإنتاج:",
        };

        foreach (var production in statement.ProductionEntries)
        {
            lines.Add($"إنتاج بتاريخ {production.OperationDate:yyyy-MM-dd}: {production.Quantity:F2} قطعة | قيمة القطع/الإنتاج: {production.CalculatedAmount:F2} {YasinWorkshopCurrency.DisplayName}");
        }

        lines.Add("حركات المصروف:");
        foreach (var expense in statement.ExpenseEntries)
        {
            var expenseDetail = $"مصروف بتاريخ {expense.OperationDate:yyyy-MM-dd}: {expense.Amount:F2} {YasinWorkshopCurrency.DisplayName}";
            if (!string.IsNullOrWhiteSpace(expense.Notes)) expenseDetail += $" | ملاحظات: {expense.Notes}";
            lines.Add(expenseDetail);
        }

        lines.Add($"تاريخ إنشاء الكشف: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");

        var fileName = $"employee-statement-{employeeId:N}-{year:0000}-{month:00}-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf";
        return CreatePdf(fileName, "كشف الموظف", lines);
    }

    public async Task<StatementPdfFile?> CreateSupplierStatementAsync(Guid supplierId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default)
    {
        var supplier = await _dbContext.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == supplierId && !x.IsArchived && x.Status == "Active", cancellationToken);
        if (supplier is null)
        {
            return null;
        }

        var statement = await new SupplierFinancialService(_dbContext).GetSupplierStatementAsync(supplierId, from, to);
        if (statement is null)
        {
            return null;
        }

        var establishment = await GetEstablishmentNameAsync(cancellationToken);
        var period = from.HasValue && to.HasValue
            ? $"{from.Value:yyyy-MM-dd} إلى {to.Value:yyyy-MM-dd}"
            : "كل الفترة المتاحة";
        var lines = new List<string>
        {
            $"المنشأة: {establishment}",
            $"اسم المورد: {statement.SupplierName}",
            $"رمز المورد: {statement.SupplierCode}",
            $"الفترة: {period}",
            "الملخص:",
            $"مجموع الفواتير: {statement.TotalInvoiced:F2} {YasinWorkshopCurrency.DisplayName}",
            $"مجموع المدفوعات: {statement.TotalPayments:F2} {YasinWorkshopCurrency.DisplayName}",
            $"المبلغ المخصص للفواتير: {statement.TotalAllocated:F2} {YasinWorkshopCurrency.DisplayName}",
            $"الرصيد المتبقي: {statement.OutstandingBalance:F2} {YasinWorkshopCurrency.DisplayName}",
            $"الرصيد المسبق: {statement.SupplierCredit:F2} {YasinWorkshopCurrency.DisplayName}",
            $"الرصيد النهائي الرسمي: {statement.DerivedBalance:F2} {YasinWorkshopCurrency.DisplayName}",
        };

        lines.Add("تفاصيل الفواتير:");
        foreach (var invoice in statement.Invoices)
        {
            var invoiceDetail = $"فاتورة {invoice.InvoiceNumber} بتاريخ {invoice.OperationDate:yyyy-MM-dd}: {invoice.TotalAmount:F2} {YasinWorkshopCurrency.DisplayName}";
            if (!string.IsNullOrWhiteSpace(invoice.Reference)) invoiceDetail += $" | المرجع: {invoice.Reference}";
            lines.Add(invoiceDetail);
        }

        lines.Add("تفاصيل المدفوعات:");
        foreach (var payment in statement.Payments)
        {
            var paymentDetail = $"دفعة بتاريخ {payment.OperationDate:yyyy-MM-dd}: {payment.Amount:F2} {YasinWorkshopCurrency.DisplayName}";
            if (!string.IsNullOrWhiteSpace(payment.Reference)) paymentDetail += $" | المرجع: {payment.Reference}";
            lines.Add(paymentDetail);
        }

        lines.Add($"تاريخ إنشاء الكشف: {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");

        var fileName = $"supplier-statement-{supplierId:N}-{DateTime.UtcNow:yyyyMMddHHmmss}.pdf";
        return CreatePdf(fileName, "كشف المورد", lines);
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

    private static StatementPdfFile? CreatePdf(string fileName, string title, IReadOnlyList<string> lines)
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")?.Trim();
        var root = string.IsNullOrWhiteSpace(localAppData)
            ? Path.Combine(Path.GetTempPath(), "YASIN_WORKSHOP", "Statements")
            : Path.Combine(localAppData, "YASIN_WORKSHOP", "Statements");
        Directory.CreateDirectory(root);

        var filePath = Path.Combine(root, fileName);
        var htmlPath = Path.Combine(root, fileName + ".html");
        var content = new StringBuilder();
        content.Append("<!doctype html><html lang='ar' dir='rtl'><head><meta charset='utf-8'>");
        content.Append("<style>@page{size:A4;margin:16mm}body{direction:rtl;text-align:right;font-family:'Segoe UI',Tahoma,Arial,sans-serif;font-size:12pt;color:#111}h1{font-size:20pt;margin:0 0 16pt;border-bottom:1px solid #777;padding-bottom:8pt}.line{margin:5pt 0}.footer{margin-top:16pt;text-align:center;color:#666;font-size:9pt}</style>");
        content.Append("</head><body><h1>");
        content.Append(System.Net.WebUtility.HtmlEncode(title));
        content.Append("</h1>");
        foreach (var line in lines)
        {
            content.Append("<div class='line'>");
            content.Append(System.Net.WebUtility.HtmlEncode(line));
            content.Append("</div>");
        }
        content.Append("<div class='footer'></div></body></html>");
        File.WriteAllText(htmlPath, content.ToString(), Encoding.UTF8);

        var browser = FindBrowserExecutable();
        if (browser is null)
        {
            TryDeleteFile(htmlPath);
            return null;
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = browser,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("--headless=new");
            startInfo.ArgumentList.Add("--disable-gpu");
            startInfo.ArgumentList.Add("--no-sandbox");
            startInfo.ArgumentList.Add("--print-to-pdf=" + filePath);
            startInfo.ArgumentList.Add("--allow-file-access-from-files");
            startInfo.ArgumentList.Add(new Uri(htmlPath).AbsoluteUri);

            using var process = Process.Start(startInfo);
            if (process is null || !process.WaitForExit(30000))
            {
                TryDeleteFile(htmlPath);
                return null;
            }

            if (process.ExitCode != 0 || !File.Exists(filePath) || new FileInfo(filePath).Length <= 0)
            {
                TryDeleteFile(htmlPath);
                TryDeleteFile(filePath);
                return null;
            }

            TryDeleteFile(htmlPath);
            return new StatementPdfFile
            {
                FilePath = filePath,
                FileName = fileName,
                MimeType = "application/pdf"
            };
        }
        catch
        {
            TryDeleteFile(htmlPath);
            TryDeleteFile(filePath);
            return null;
        }
    }

    private static string? FindBrowserExecutable()
    {
        var configured = Environment.GetEnvironmentVariable("YASIN_WORKSHOP_PDF_BROWSER")?.Trim();
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
        {
            return configured;
        }

        var candidates = new[]
        {
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}
