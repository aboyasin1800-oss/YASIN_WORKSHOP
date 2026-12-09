using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace YasinWorkshop.Api.Security;

public sealed class MessagingOutboxWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IConfiguration _configuration;
    private readonly ILogger<MessagingOutboxWorker> _logger;

    public MessagingOutboxWorker(
        IServiceScopeFactory scopeFactory,
        IConfiguration configuration,
        ILogger<MessagingOutboxWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _configuration = configuration;
        _logger = logger;
    }

    public static int NextEmptyBackoffSeconds(int current, int initial, int max)
    {
        var normalizedInitial = Math.Clamp(initial, 1, 3600);
        var normalizedMax = Math.Clamp(max, normalizedInitial, 3600);
        var normalizedCurrent = Math.Clamp(current, normalizedInitial, normalizedMax);
        if (normalizedCurrent >= normalizedMax)
        {
            return normalizedMax;
        }
        return Math.Min(normalizedMax, normalizedCurrent * 2);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var initialEmptyBackoff = _configuration.GetValue<int>("Messaging:Outbox:EmptyQueueInitialDelaySeconds");
        if (initialEmptyBackoff < 1)
        {
            initialEmptyBackoff = _configuration.GetValue<int>("Messaging:Outbox:PollingSeconds");
        }
        if (initialEmptyBackoff < 1)
        {
            initialEmptyBackoff = 1;
        }

        var maxEmptyBackoff = _configuration.GetValue<int>("Messaging:Outbox:EmptyQueueMaxDelaySeconds");
        if (maxEmptyBackoff < initialEmptyBackoff)
        {
            maxEmptyBackoff = 10;
        }

        var emptyBackoff = initialEmptyBackoff;
        var lastLoggedBackoff = 0;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var messageService = scope.ServiceProvider.GetRequiredService<MessageOperationalService>();
                var processed = await messageService.ProcessPendingMessagesAsync(stoppingToken);
                if (processed.Count > 0)
                {
                    emptyBackoff = initialEmptyBackoff;
                    lastLoggedBackoff = 0;
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "Messaging outbox worker polling cycle failed.");
            }

            try
            {
                if (emptyBackoff != lastLoggedBackoff)
                {
                    _logger.LogDebug("OUTBOX_EMPTY_BACKOFF BackoffSeconds={BackoffSeconds}", emptyBackoff);
                    lastLoggedBackoff = emptyBackoff;
                }

                await Task.Delay(TimeSpan.FromSeconds(emptyBackoff), stoppingToken);
                emptyBackoff = NextEmptyBackoffSeconds(emptyBackoff, initialEmptyBackoff, maxEmptyBackoff);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
