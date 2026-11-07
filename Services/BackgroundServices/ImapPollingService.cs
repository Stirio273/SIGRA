using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Hosting;

namespace SIGRA.Services;

public class ImapPollingService : BackgroundService
{
    private readonly ImapSyncService _imapSyncService;
    private readonly ILogger<ImapPollingService> _logger;
    private readonly IConfiguration _config;

    public ImapPollingService(
        ImapSyncService imapSyncService,
        IConfiguration config,
        ILogger<ImapPollingService> logger)
    {
        _imapSyncService = imapSyncService;
        _config = config;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var intervalMinutes = GetIntervalMinutes();

        _logger.LogInformation("IMAP polling service started. Interval: {Interval} minutes.", intervalMinutes);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _imapSyncService.SyncMessagesAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error during IMAP polling");
            }

            var lastSyncUtc = DateTime.UtcNow;

            try
            {
                await WaitForNextSyncAsync(lastSyncUtc, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                _logger.LogInformation("Service arrêté");
                break;
            }
        }
    }

    // Re-reads the interval on each configuration reload so a change to appsettings.json
    // applies to the wait already in progress, measured from the last sync.
    private async Task WaitForNextSyncAsync(DateTime lastSyncUtc, CancellationToken stoppingToken)
    {
        while (true)
        {
            var intervalMinutes = GetIntervalMinutes();
            var remaining = lastSyncUtc.AddMinutes(intervalMinutes) - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return;

            using var reloadCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            using var registration = _config.GetReloadToken()
                .RegisterChangeCallback(_ => reloadCts.Cancel(), null);

            try
            {
                await Task.Delay(remaining, reloadCts.Token);
                return;
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                var newInterval = GetIntervalMinutes();
                if (newInterval != intervalMinutes)
                    _logger.LogInformation("IMAP polling interval changed from {OldInterval} to {NewInterval} minutes.",
                        intervalMinutes, newInterval);
            }
        }
    }

    private int GetIntervalMinutes()
    {
        var intervalMinutes = _config.GetValue<int?>("Imap:PollingIntervalMinutes") ?? 5;
        if (intervalMinutes > 0)
            return intervalMinutes;

        _logger.LogWarning("Invalid Imap:PollingIntervalMinutes value {Interval}; falling back to 5 minutes.", intervalMinutes);
        return 5;
    }
}
