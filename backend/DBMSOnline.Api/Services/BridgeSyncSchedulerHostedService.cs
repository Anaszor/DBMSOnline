using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using DBMSOnline.Application.Interfaces;

namespace DBMSOnline.Api.Services;

public class BridgeSyncSchedulerHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BridgeSyncSchedulerHostedService> _logger;

    public BridgeSyncSchedulerHostedService(
        IServiceScopeFactory scopeFactory,
        ILogger<BridgeSyncSchedulerHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Brief startup delay so metadata DB initialization finishes cleanly
        try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
        catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var integrationService = scope.ServiceProvider.GetRequiredService<IBridgeIntegrationAppService>();
                int ran = await integrationService.ProcessDueSchedulesAsync(stoppingToken);
                if (ran > 0)
                {
                    _logger.LogInformation("BridgeSyncScheduler executed {Count} scheduled bridge sync job(s).", ran);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "BridgeSyncScheduler tick encountered an error.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                    break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
