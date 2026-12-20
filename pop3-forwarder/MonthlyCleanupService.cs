using Cronos;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace pop3_forwarder;

public class MonthlyCleanupService : BackgroundService
{
    // 1st of every month at 03:00 local time
    private static readonly CronExpression Schedule = CronExpression.Parse("0 3 1 * *");

    private readonly SpamRepository _repo;
    private readonly ILogger<MonthlyCleanupService> _logger;

    public MonthlyCleanupService(SpamRepository repo, ILogger<MonthlyCleanupService> logger)
    {
        _repo = repo;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Monthly cleanup service starting");

        while (!stoppingToken.IsCancellationRequested)
        {
            var next = Schedule.GetNextOccurrence(DateTimeOffset.Now, TimeZoneInfo.Local);
            if (next is null) break;

            var delay = next.Value - DateTimeOffset.Now;
            _logger.LogDebug("Next monthly cleanup scheduled for {Next}", next.Value.ToString("O"));

            await Task.Delay(delay, stoppingToken);
            if (stoppingToken.IsCancellationRequested) break;

            await RunCleanupAsync();
        }

        _logger.LogInformation("Monthly cleanup service stopping");
    }

    private async Task RunCleanupAsync()
    {
        try
        {
            var cutoff = DateTime.UtcNow.AddDays(-30);
            var deleted = await _repo.DeleteOlderThanAsync(cutoff);
            _logger.LogInformation("Monthly cleanup: deleted {Count} spam records older than {Cutoff:yyyy-MM-dd}", deleted, cutoff);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to run monthly spam cleanup");
        }
    }
}
