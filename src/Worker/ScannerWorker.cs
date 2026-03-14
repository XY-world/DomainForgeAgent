using Cronos;
using DomainForgeAgent.Core.Services;
using Microsoft.Extensions.Options;
using DomainForgeAgent.Core.Configuration;

namespace DomainForgeAgent.Worker;

public class ScannerWorker : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ForgeSettings _settings;
    private readonly ILogger<ScannerWorker> _logger;
    private readonly CronExpression _cronExpression;

    public ScannerWorker(
        IServiceProvider serviceProvider,
        IOptions<ForgeSettings> settings,
        ILogger<ScannerWorker> logger)
    {
        _serviceProvider = serviceProvider;
        _settings = settings.Value;
        _logger = logger;
        _cronExpression = CronExpression.Parse(_settings.ScanCron);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Scanner Worker started. Cron: {Cron}", _settings.ScanCron);

        // Run initial scan
        await RunScanAsync();

        while (!stoppingToken.IsCancellationRequested)
        {
            var nextOccurrence = _cronExpression.GetNextOccurrence(DateTimeOffset.UtcNow, TimeZoneInfo.Utc);
            if (nextOccurrence == null)
            {
                _logger.LogWarning("Could not determine next occurrence");
                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
                continue;
            }

            var delay = nextOccurrence.Value - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero)
            {
                _logger.LogDebug("Next scan at {NextRun}", nextOccurrence);
                await Task.Delay(delay, stoppingToken);
            }

            if (!stoppingToken.IsCancellationRequested)
            {
                await RunScanAsync();
            }
        }
    }

    private async Task RunScanAsync()
    {
        _logger.LogInformation("Running scheduled scan...");

        using var scope = _serviceProvider.CreateScope();
        var scanner = scope.ServiceProvider.GetRequiredService<IDevOpsScanner>();
        var worker = scope.ServiceProvider.GetRequiredService<IForgeWorker>();

        try
        {
            await scanner.ScanAsync();
            await worker.ProcessNextTaskAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scan failed");
        }
    }
}
