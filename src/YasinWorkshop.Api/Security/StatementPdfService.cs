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

        var period = $"{year:0000}-{month:00}";

        var fileName = CreateSafePdfFileName(customer.Name);
        var html = BuildCustomerStatementHtml(customer.Name, period, statement);
        return CreatePdf(fileName, html);
    }

    public async Task<StatementPdfFile?> CreateEmployeeStatementAsync(Guid employeeId, int year, int month, CancellationToken cancellationToken = default)
    {
        var employee = await _dbContext.Employees
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == employeeId && !x.IsArchived, cancellationToken);
        if (employee is null)
        {
            return null;
        }

        var statement = await new EmployeeFinancialService(_dbContext).GetStatementAsync(employeeId, year, month);
        if (statement is null)
        {
            return null;
        }

        var period = $"{year:0000}-{month:00}";
        var fileName = CreateSafePdfFileName(employee.Name);
        var html = BuildEmployeeStatementHtml(employee.Name, employee.EmployeeCode, period, statement);
        return CreatePdf(fileName, html);
    }

    public async Task<StatementPdfFile?> CreateSupplierStatementAsync(Guid supplierId, DateTime? from, DateTime? to, CancellationToken cancellationToken = default)
    {
        var supplier = await _dbContext.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == supplierId && !x.IsArchived, cancellationToken);
        if (supplier is null)
        {
            return null;
        }

        var statement = await new SupplierFinancialService(_dbContext).GetSupplierStatementAsync(supplierId, from, to);
        if (statement is null)
        {
            return null;
        }

        var period = from.HasValue && to.HasValue
            ? $"{from.Value:yyyy-MM-dd} إلى {to.Value:yyyy-MM-dd}"
            : "كل الفترة المتاحة";
        var fileName = CreateSafePdfFileName(statement.SupplierName);
        var html = BuildSupplierStatementHtml(statement.SupplierName, statement.SupplierCode, period, statement);
        return CreatePdf(fileName, html);
    }

    private static string BuildCustomerStatementHtml(string customerName, string period, CustomerStatementSummary statement)
    {
        var content = BuildDocumentStart("كشف العميل",
            ("اسم العميل", customerName),
            ("الفترة", period));

        content.Append("<section class='summary-section'><h2>الملخص المالي</h2>");
        var unitRate = statement.MonthlyRate ?? statement.PieceBatches.FirstOrDefault()?.AppliedUnitPrice;
        var correctionDebits = statement.Lines.Where(line => string.Equals(line.PostingType, "CustomerPaymentCorrection", StringComparison.OrdinalIgnoreCase) && string.Equals(line.Direction, "Debit", StringComparison.OrdinalIgnoreCase)).Sum(line => line.Amount);
        AppendSummaryTable(content,
            ("عدد القطع", statement.PieceCount.ToString()),
            ("سعر القطعة", unitRate.HasValue ? FormatMoney(unitRate.Value) : "—"),
            ("إجمالي قيمة القطع", FormatMoney(statement.PieceBatchTotal)),
            ("إجمالي الدفعات المالية", FormatMoney(statement.TotalCredits - correctionDebits)),
            ("المتبقي", statement.DerivedBalance.HasValue ? FormatMoney(statement.DerivedBalance.Value) : "غير ممثل رسميًا"));
        content.Append("</section>");

        content.Append("<section><h2>جدول القطع</h2><table class='customer-pieces-table'><colgroup>");
        content.Append("<col style='width:6%'><col style='width:43%'><col style='width:16%'><col style='width:20%'><col style='width:15%'>");
        content.Append("</colgroup><thead><tr><th>م</th><th>اسم القطعة</th><th>رقم الصفحة</th><th>التاريخ</th><th>الحالة</th></tr></thead><tbody>");

        var serial = 1;
        var hasPieces = false;
        foreach (var batch in statement.PieceBatches)
        {
            foreach (var piece in batch.Pieces)
            {
                hasPieces = true;
                content.Append("<tr>");
                content.Append($"<td class='serial'>{serial++}</td>");
                content.Append($"<td>{HtmlEncode(piece.PieceName)}</td>");
                content.Append($"<td>{HtmlEncode(piece.PageNumber)}</td>");
                content.Append($"<td>{batch.OperationDate:yyyy-MM-dd}</td>");
                content.Append($"<td>{(piece.IsDelivered ? "مسلم" : "غير مسلم")}</td>");
                content.Append("</tr>");
            }
        }

        if (!hasPieces)
        {
            content.Append("<tr><td colspan='5' class='empty-row'>لا توجد قطع مسجلة لهذه الفترة.</td></tr>");
        }
        content.Append("</tbody></table></section>");

        content.Append("<section><h2>حركات الدفع</h2><table class='customer-payments-table'><colgroup>");
        content.Append("<col style='width:6%'><col style='width:16%'><col style='width:22%'><col style='width:17%'><col style='width:17%'><col style='width:22%'>");
        content.Append("</colgroup><thead><tr><th>م</th><th>التاريخ</th><th>المرجع</th><th>وسيلة الدفع</th><th>المبلغ</th><th>الملاحظات</th></tr></thead><tbody>");

        var paymentSerial = 1;
        var hasPayments = false;
        foreach (var posting in statement.Lines.Where(x => string.Equals(x.PostingType, "CustomerPayment", StringComparison.OrdinalIgnoreCase) || string.Equals(x.PostingType, "CustomerPaymentCorrection", StringComparison.OrdinalIgnoreCase)).OrderBy(x => x.OperationDate))
        {
            hasPayments = true;
            var isCorrection = string.Equals(posting.PostingType, "CustomerPaymentCorrection", StringComparison.OrdinalIgnoreCase);
            var displayedAmount = isCorrection && string.Equals(posting.Direction, "Debit", StringComparison.OrdinalIgnoreCase) ? -posting.Amount : posting.Amount;
            content.Append("<tr>");
            content.Append($"<td class='serial'>{paymentSerial++}</td>");
            content.Append($"<td>{posting.OperationDate:yyyy-MM-dd}</td>");
            content.Append($"<td>{HtmlEncode(posting.Reference)}</td>");
            content.Append($"<td>{HtmlEncode(posting.PaymentMethod)}</td>");
            content.Append($"<td>{FormatMoney(displayedAmount)}</td>");
            content.Append($"<td>{(isCorrection ? "تصحيح دفعة: " : string.Empty)}{HtmlEncode(posting.Notes)}</td>");
            content.Append("</tr>");
        }

        if (!hasPayments)
        {
            content.Append("<tr><td colspan='6' class='empty-row'>لا توجد دفعات مالية مسجلة لهذه الفترة.</td></tr>");
        }
        content.Append("</tbody></table></section>");

        AppendDocumentEnd(content);
        return content.ToString();
    }

    private static string BuildEmployeeStatementHtml(string employeeName, string employeeCode, string period, EmployeeStatementSummary statement)
    {
        var content = BuildDocumentStart("كشف الموظف",
            ("اسم الموظف", employeeName),
            ("رمز الموظف", employeeCode),
            ("الفترة", period));

        content.Append("<section class='summary-section'><h2>الملخص المالي</h2>");
        var unitRate = statement.ProductionEntries
            .Where(x => x.ResolvedUnitRate != 0m)
            .Select(x => x.ResolvedUnitRate)
            .FirstOrDefault();
        AppendSummaryTable(content,
            ("عدد قطع الشهر", statement.ProductionQuantity.ToString("0.##")),
            ("إنتاج الشهر", FormatMoney(statement.ProductionEarnings)),
            ("مصروفات الشهر", FormatMoney(statement.ExpenseTotal)),
            ("صافي الشهر", FormatMoney(statement.MonthlyNet)),
            ("قيمة/سعر القطعة", unitRate != 0m ? FormatMoney(unitRate) : "—"),
            ("الرصيد التراكمي حتى نهاية الشهر", FormatMoney(statement.DerivedBalance)));
        content.Append("</section>");

        content.Append("<section><h2>جدول العمليات</h2><table class='employee-operations-table'><colgroup>");
        content.Append("<col style='width:13%'><col style='width:21%'><col style='width:15%'><col style='width:21%'><col style='width:12%'><col style='width:18%'>");
        content.Append("</colgroup><thead><tr><th>المصروف</th><th>ملاحظات المصروف</th><th>الإنتاج</th><th>ملاحظات الإنتاج</th><th>اليوم</th><th>التاريخ</th></tr></thead><tbody>");

        var operationDates = statement.ProductionEntries
            .Select(x => x.OperationDate.Date)
            .Concat(statement.ExpenseEntries.Select(x => x.OperationDate.Date))
            .Distinct()
            .OrderBy(x => x)
            .ToList();

        if (operationDates.Count == 0)
        {
            content.Append("<tr><td colspan='6' class='empty-row'>لا توجد عمليات مسجلة لهذه الفترة.</td></tr>");
        }
        else
        {
            foreach (var date in operationDates)
            {
                var expenses = statement.ExpenseEntries.Where(x => x.OperationDate.Date == date).ToList();
                var productions = statement.ProductionEntries.Where(x => x.OperationDate.Date == date).ToList();

                content.Append("<tr>");
                content.Append("<td>");
                if (expenses.Count == 0)
                {
                    content.Append("—");
                }
                else
                {
                    content.Append(string.Join("<br>", expenses.Select(x => HtmlEncode(FormatMoney(x.Amount)))));
                }
                content.Append("</td>");

                content.Append("<td>");
                content.Append(expenses.Count == 0
                    ? "—"
                    : string.Join("<br>", expenses.Select(x => HtmlEncode(string.IsNullOrWhiteSpace(x.Notes) ? "—" : x.Notes))));
                content.Append("</td>");

                content.Append("<td>");
                if (productions.Count == 0)
                {
                    content.Append("—");
                }
                else
                {
                    content.Append(string.Join("<br>", productions.Select(x => HtmlEncode($"{x.Quantity:F2} قطعة — {FormatMoney(x.CalculatedAmount)}"))));
                }
                content.Append("</td>");

                content.Append("<td>");
                content.Append(productions.Count == 0
                    ? "—"
                    : string.Join("<br>", productions.Select(x => HtmlEncode(string.IsNullOrWhiteSpace(x.Notes) ? "—" : x.Notes))));
                content.Append("</td>");

                content.Append($"<td>{HtmlEncode(GetArabicDayName(date.DayOfWeek))}</td>");
                content.Append($"<td>{date:yyyy-MM-dd}</td>");
                content.Append("</tr>");
            }
        }

        content.Append("</tbody></table></section>");
        AppendDocumentEnd(content);
        return content.ToString();
    }

    private static string BuildSupplierStatementHtml(string supplierName, string supplierCode, string period, SupplierStatementSummary statement)
    {
        var content = BuildDocumentStart("كشف المورد",
            ("اسم المورد", supplierName),
            ("رمز المورد", supplierCode),
            ("الفترة", period));

        content.Append("<section class='summary-section'><h2>الملخص المالي</h2>");
        AppendSummaryTable(content,
            ("إجمالي قيمة الفواتير", FormatMoney(statement.TotalInvoiced)),
            ("إجمالي الدفعات", FormatMoney(statement.TotalPayments)),
            ("الرصيد المستحق", FormatMoney(statement.OutstandingBalance)),
            ("الرصيد المسبق", statement.SupplierCredit > 0m ? FormatMoney(statement.SupplierCredit) : "—"));
        content.Append("</section>");

        content.Append("<section><h2>جدول العمليات</h2><table class='supplier-operations-table'><colgroup>");
        content.Append("<col style='width:6%'><col style='width:26%'><col style='width:16%'><col style='width:16%'><col style='width:16%'><col style='width:20%'>");
        content.Append("</colgroup><thead><tr><th>م</th><th>رقم/مرجع الفاتورة أو العملية</th><th>قيمة الفاتورة</th><th>الدفعة</th><th>التاريخ</th><th>الرصيد/البيان</th></tr></thead><tbody>");

        if (statement.Lines.Count == 0)
        {
            content.Append("<tr><td colspan='6' class='empty-row'>لا توجد عمليات مسجلة لهذه الفترة.</td></tr>");
        }
        else
        {
            var serial = 1;
            foreach (var line in statement.Lines)
            {
                var isInvoice = line.EntryType.Contains("Invoice", StringComparison.OrdinalIgnoreCase);
                var isPayment = line.EntryType.Contains("Payment", StringComparison.OrdinalIgnoreCase);

                content.Append("<tr>");
                content.Append($"<td class='serial'>{serial++}</td>");
                content.Append($"<td>{HtmlEncode(string.IsNullOrWhiteSpace(line.Reference) ? "—" : line.Reference)}</td>");
                content.Append($"<td>{(isInvoice ? FormatMoney(line.Amount) : "—")}</td>");
                content.Append($"<td>{(isPayment ? FormatMoney(-line.Amount) : "—")}</td>");
                content.Append($"<td>{line.OperationDate:yyyy-MM-dd}</td>");
                content.Append($"<td>{HtmlEncode(GetSupplierLineLabel(line.EntryType))} — {FormatMoney(line.RunningBalance)}</td>");
                content.Append("</tr>");
            }
        }

        content.Append("</tbody></table></section>");
        AppendDocumentEnd(content);
        return content.ToString();
    }

    private static StringBuilder BuildDocumentStart(string title, params (string Label, string Value)[] metadata)
    {
        var content = new StringBuilder();
        content.Append("<!doctype html><html lang='ar' dir='rtl'><head><meta charset='utf-8'>");
        content.Append("<style>");
        content.Append("@page{size:A4 portrait;margin:10mm}");
        content.Append("*{box-sizing:border-box}");
        content.Append("html,body{direction:rtl;unicode-bidi:plaintext;text-align:right;font-family:'Segoe UI',Tahoma,Arial,sans-serif;font-size:11pt;color:#111;margin:0;padding:0}");
        content.Append(".statement{width:100%;direction:rtl}");
        content.Append(".header{margin-bottom:8pt;border-bottom:2px solid #7a8491;padding-bottom:7pt}");
        content.Append(".header h1{font-size:20pt;margin:3pt 0 8pt;text-align:center;color:#1d2a38}");
        content.Append(".brand-header{display:flex;direction:rtl;justify-content:flex-end;align-items:center;min-height:24pt}");
        content.Append(".brand-name{direction:rtl;text-align:right;font-size:15pt;font-weight:800;color:#1d2a38}");
        content.Append(".meta-grid{display:flex;direction:rtl;width:100%;gap:6pt}");
        content.Append(".meta-item{flex:1;border:1px solid #ccd4dc;background:#f7f9fb;padding:6pt;text-align:center}");
        content.Append(".meta-item strong{display:block;font-size:9pt;color:#5d6975;margin-bottom:2pt}");
        content.Append("h2{font-size:12pt;margin:9pt 0 5pt;color:#263443;border-right:4px solid #5a7087;padding-right:7pt;text-align:right}");
        content.Append(".summary-section{break-inside:avoid;break-after:avoid}");
        content.Append("table{width:100%;direction:rtl;border-collapse:collapse;table-layout:fixed;font-size:9pt}");
        content.Append("thead{display:table-header-group}");
        content.Append("tr{break-inside:avoid}");
        content.Append("th,td{border:1px solid #9ca7b3;padding:5pt 6pt;vertical-align:middle;text-align:right;overflow-wrap:anywhere;word-break:break-word}");
        content.Append("th{background:#dde5ec;color:#172331;font-weight:700;text-align:center}");
        content.Append(".summary-table th{font-size:8.5pt;text-align:center;background:#eef2f5;height:30pt}");
        content.Append(".summary-table td{font-size:10.5pt;font-weight:700;text-align:center;height:38pt;background:#fff}");
        content.Append(".customer-pieces-table,.customer-payments-table,.employee-operations-table,.supplier-operations-table{margin-bottom:8pt}");
        content.Append(".serial{text-align:center;width:6%}");
        content.Append(".empty-row{text-align:center!important;color:#64717d;font-style:italic;padding:12pt}");
        content.Append(".footer{margin-top:10pt;text-align:center;color:#737f8a;font-size:8pt}");
        content.Append("</style></head><body><main class='statement'>");

        content.Append("<header class='header'><div class='brand-header'>");
        content.Append("<div class='brand-name'>معامل ياسين للخياطة</div>");
        content.Append("</div><h1>");
        content.Append(HtmlEncode(title));
        content.Append("</h1><div class='meta-grid'>");
        foreach (var item in metadata)
        {
            content.Append("<div class='meta-item'><strong>");
            content.Append(HtmlEncode(item.Label));
            content.Append("</strong>");
            content.Append(HtmlEncode(item.Value));
            content.Append("</div>");
        }
        content.Append("</div></header>");
        return content;
    }

    private static void AppendSummaryTable(StringBuilder content, params (string Label, string Value)[] columns)
    {
        content.Append("<table class='summary-table'><thead><tr>");
        foreach (var column in columns)
        {
            content.Append("<th>");
            content.Append(HtmlEncode(column.Label));
            content.Append("</th>");
        }
        content.Append("</tr></thead><tbody><tr>");
        foreach (var column in columns)
        {
            content.Append("<td>");
            content.Append(HtmlEncode(column.Value));
            content.Append("</td>");
        }
        content.Append("</tr></tbody></table>");
    }

    private static void AppendDocumentEnd(StringBuilder content)
    {
        content.Append("<div class='footer'>تاريخ إنشاء الكشف: ");
        content.Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss"));
        content.Append(" UTC</div></main></body></html>");
    }

    private static string FormatMoney(decimal value)
    {
        return $"{value:F2} {YasinWorkshopCurrency.DisplayName}";
    }

    private static string HtmlEncode(string? value)
    {
        return System.Net.WebUtility.HtmlEncode(value ?? string.Empty);
    }

    private static string GetArabicDayName(DayOfWeek dayOfWeek)
    {
        return dayOfWeek switch
        {
            DayOfWeek.Saturday => "السبت",
            DayOfWeek.Sunday => "الأحد",
            DayOfWeek.Monday => "الاثنين",
            DayOfWeek.Tuesday => "الثلاثاء",
            DayOfWeek.Wednesday => "الأربعاء",
            DayOfWeek.Thursday => "الخميس",
            DayOfWeek.Friday => "الجمعة",
            _ => "—"
        };
    }

    private static string GetSupplierLineLabel(string entryType)
    {
        if (entryType.Contains("InvoiceReversal", StringComparison.OrdinalIgnoreCase)) return "عكس فاتورة";
        if (entryType.Contains("InvoiceCorrection", StringComparison.OrdinalIgnoreCase)) return "تصحيح فاتورة";
        if (entryType.Contains("Invoice", StringComparison.OrdinalIgnoreCase)) return "فاتورة";
        if (entryType.Contains("PaymentReversal", StringComparison.OrdinalIgnoreCase)) return "عكس دفعة";
        if (entryType.Contains("PaymentCorrection", StringComparison.OrdinalIgnoreCase)) return "تصحيح دفعة";
        if (entryType.Contains("Payment", StringComparison.OrdinalIgnoreCase)) return "دفعة";
        return string.IsNullOrWhiteSpace(entryType) ? "—" : entryType;
    }

    private static string CreateSafePdfFileName(string? ownerName)
    {
        var name = (ownerName ?? string.Empty).Trim();
        if (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4].Trim();
        }

        var invalidCharacters = Path.GetInvalidFileNameChars();
        var safeName = new StringBuilder(name.Length);
        var previousWasSeparator = false;
        foreach (var character in name)
        {
            if (invalidCharacters.Contains(character) || char.IsControl(character))
            {
                if (!previousWasSeparator)
                {
                    safeName.Append(' ');
                    previousWasSeparator = true;
                }
                continue;
            }

            if (char.IsWhiteSpace(character))
            {
                if (!previousWasSeparator)
                {
                    safeName.Append(' ');
                    previousWasSeparator = true;
                }
            }
            else
            {
                safeName.Append(character);
                previousWasSeparator = false;
            }
        }

        var cleaned = safeName.ToString().Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            cleaned = "كشف";
        }

        var reservedName = cleaned.ToUpperInvariant();
        var reservedBaseNames = new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
        if (reservedBaseNames.Contains(reservedName, StringComparer.OrdinalIgnoreCase))
        {
            cleaned = $"كشف {cleaned}";
        }

        if (cleaned.Length > 180)
        {
            cleaned = cleaned[..180].TrimEnd('.', ' ');
        }

        return $"{cleaned}.pdf";
    }

    private static StatementPdfFile? CreatePdf(string fileName, string htmlDocument)
    {
        var root = StatementPdfRuntime.ResolveStatementsDirectory();
        Directory.CreateDirectory(root);

        var filePath = Path.Combine(root, fileName);
        var htmlPath = Path.Combine(root, fileName + ".html");
        File.WriteAllText(htmlPath, htmlDocument, Encoding.UTF8);

        var browser = StatementPdfRuntime.ResolveBrowserExecutable();
        if (browser is null)
        {
            TryDeleteFile(htmlPath);
            if (OperatingSystem.IsLinux())
            {
                throw new InvalidOperationException(
                    "YASIN_WORKSHOP_PDF_BROWSER is required for statement PDF generation on Linux.");
            }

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
            startInfo.ArgumentList.Add("--print-to-pdf-no-header");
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
