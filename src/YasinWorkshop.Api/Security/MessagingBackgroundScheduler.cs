using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace YasinWorkshop.Api.Security;

public sealed class MessagingBackgroundScheduler : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;

    public MessagingBackgroundScheduler(IServiceScopeFactory scopeFactory, IConfiguration configuration)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_configuration.GetValue<bool>("Messaging:Scheduler:Enabled"))
        {
            return;
        }

        var aden = GetAdenTimeZone();
        await RunStartupAndCatchUpAsync(aden, stoppingToken);

        string lastMonthlyKey = string.Empty;

        while (!stoppingToken.IsCancellationRequested)
        {
            var nowLocal = TimeZoneInfo.ConvertTime(DateTime.UtcNow, aden);
            var today = DateOnly.FromDateTime(nowLocal);

            if (nowLocal.TimeOfDay >= TimeSpan.FromMinutes(1439)
                && today.Day == DateTime.DaysInMonth(today.Year, today.Month))
            {
                var monthlyKey = $"{today.Year:0000}-{today.Month:00}";
                if (monthlyKey != lastMonthlyKey)
                {
                    using var scope = _scopeFactory.CreateScope();
                    var automation = scope.ServiceProvider.GetRequiredService<MessagingAutomationService>();
                    await automation.QueueMonthlyCustomerStatementsAsync(today.Year, today.Month, stoppingToken);
                    await automation.QueueMonthlyEmployeeStatementsAsync(today.Year, today.Month, stoppingToken);
                    await automation.QueueMonthlySupplierStatementsAsync(today.Year, today.Month, stoppingToken);
                    lastMonthlyKey = monthlyKey;
                }
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunStartupAndCatchUpAsync(TimeZoneInfo aden, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var automation = scope.ServiceProvider.GetRequiredService<MessagingAutomationService>();
        await automation.EnsureRequiredTemplatesAsync(cancellationToken);

        var nowLocal = TimeZoneInfo.ConvertTime(DateTime.UtcNow, aden);
        var today = DateOnly.FromDateTime(nowLocal);

        var firstOfMonth = new DateOnly(today.Year, today.Month, 1);
        var previousMonthDate = firstOfMonth.AddMonths(-1);
        await automation.QueueMonthlyCustomerStatementsAsync(previousMonthDate.Year, previousMonthDate.Month, cancellationToken);
        await automation.QueueMonthlyEmployeeStatementsAsync(previousMonthDate.Year, previousMonthDate.Month, cancellationToken);
        await automation.QueueMonthlySupplierStatementsAsync(previousMonthDate.Year, previousMonthDate.Month, cancellationToken);

        if (nowLocal.TimeOfDay >= TimeSpan.FromMinutes(1439)
            && today.Day == DateTime.DaysInMonth(today.Year, today.Month))
        {
            await automation.QueueMonthlyCustomerStatementsAsync(today.Year, today.Month, cancellationToken);
            await automation.QueueMonthlyEmployeeStatementsAsync(today.Year, today.Month, cancellationToken);
            await automation.QueueMonthlySupplierStatementsAsync(today.Year, today.Month, cancellationToken);
        }
    }

    private static TimeZoneInfo GetAdenTimeZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Aden");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Arabian Standard Time");
        }
    }
}
