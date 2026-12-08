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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var pollingSeconds = _configuration.GetValue<int>("Messaging:Outbox:PollingSeconds");
        if (pollingSeconds < 1)
        {
            pollingSeconds = 5;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var messageService = scope.ServiceProvider.GetRequiredService<MessageOperationalService>();
                await messageService.ProcessPendingMessagesAsync(stoppingToken);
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
                await Task.Delay(TimeSpan.FromSeconds(pollingSeconds), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
