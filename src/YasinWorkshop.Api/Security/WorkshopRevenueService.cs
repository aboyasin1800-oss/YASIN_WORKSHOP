using Microsoft.EntityFrameworkCore;
using YasinWorkshop.Api.Data;

namespace YasinWorkshop.Api.Security;

public sealed record WorkshopRevenueMonthSummary
{
    public int Year { get; init; }
    public int Month { get; init; }
    public int TotalPieces { get; init; }
    public decimal PieceValue { get; init; }
    public decimal Paid { get; init; }
    public decimal Remaining { get; init; }
    public bool HasMultipleRates { get; init; }
    public decimal? SingleRate { get; init; }
}

public sealed record WorkshopRevenueSummary
{
    public int TotalPieces { get; init; }
    public int DeliveredPieces { get; init; }
    public int RemainingUndeliveredPieces { get; init; }
    public decimal TotalPieceValue { get; init; }
    public decimal TotalPaid { get; init; }
    public decimal TotalRemaining { get; init; }
    public IReadOnlyList<WorkshopRevenueMonthSummary> Monthly { get; init; } = Array.Empty<WorkshopRevenueMonthSummary>();
}

public sealed class WorkshopRevenueService
{
    private readonly YasinWorkshopDbContext _dbContext;

    public WorkshopRevenueService(YasinWorkshopDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<WorkshopRevenueSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var pieces = await _dbContext.CustomerPieces
            .AsNoTracking()
            .Where(x => x.Status == "Posted")
            .ToListAsync(cancellationToken);

        var payments = await _dbContext.FinancialPostings
            .AsNoTracking()
            .Where(x => (x.PostingType == "CustomerPayment" || x.PostingType == "CustomerPaymentCorrection") && x.Status == "Posted")
            .ToListAsync(cancellationToken);

        var totalPieces = pieces.Count;
        var deliveredPieces = pieces.Count(x => x.IsDelivered);
        var remainingUndeliveredPieces = pieces.Count(x => !x.IsDelivered);
        var totalPieceValue = Round(pieces.Sum(x => x.AppliedUnitPrice));
        var totalPaid = Round(payments.Sum(PaymentAmount));

        var pieceMonths = pieces
            .GroupBy(x => new { x.OperationDate.Year, x.OperationDate.Month })
            .Select(group =>
            {
                var year = group.Key.Year;
                var month = group.Key.Month;
                var pieceValue = Round(group.Sum(x => x.AppliedUnitPrice));
                var paid = Round(payments
                    .Where(x => x.Year == year && x.Month == month)
                    .Sum(PaymentAmount));
                var prices = group.Select(x => x.AppliedUnitPrice).Distinct().OrderBy(x => x).ToList();

                return new WorkshopRevenueMonthSummary
                {
                    Year = year,
                    Month = month,
                    TotalPieces = group.Count(),
                    PieceValue = pieceValue,
                    Paid = paid,
                    Remaining = Round(pieceValue - paid),
                    HasMultipleRates = prices.Count > 1,
                    SingleRate = prices.Count == 1 ? prices[0] : null
                };
            })
            .ToList();

        var paymentMonths = payments
            .Select(x => new { x.Year, x.Month })
            .Distinct()
            .Where(x => pieceMonths.All(month => month.Year != x.Year || month.Month != x.Month));

        foreach (var paymentMonth in paymentMonths)
        {
            var paid = Round(payments
                .Where(x => x.Year == paymentMonth.Year && x.Month == paymentMonth.Month)
                .Sum(PaymentAmount));
            pieceMonths.Add(new WorkshopRevenueMonthSummary
            {
                Year = paymentMonth.Year,
                Month = paymentMonth.Month,
                TotalPieces = 0,
                PieceValue = 0m,
                Paid = paid,
                Remaining = Round(0m - paid),
                HasMultipleRates = false,
                SingleRate = null
            });
        }

        return new WorkshopRevenueSummary
        {
            TotalPieces = totalPieces,
            DeliveredPieces = deliveredPieces,
            RemainingUndeliveredPieces = remainingUndeliveredPieces,
            TotalPieceValue = totalPieceValue,
            TotalPaid = totalPaid,
            TotalRemaining = Round(totalPieceValue - totalPaid),
            Monthly = pieceMonths
                .OrderByDescending(x => x.Year)
                .ThenByDescending(x => x.Month)
                .ToList()
        };
    }

    private static decimal PaymentAmount(FinancialPosting posting) =>
        posting.PostingType == "CustomerPaymentCorrection" && string.Equals(posting.Direction, "Debit", StringComparison.OrdinalIgnoreCase)
            ? -posting.Amount : posting.Amount;

    private static decimal Round(decimal value)
    {
        return decimal.Round(value, 4, MidpointRounding.AwayFromZero);
    }
}
