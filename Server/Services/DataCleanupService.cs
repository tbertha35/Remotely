namespace Remotely.Server.Services;

public class DataCleanupService : BackgroundService, IDisposable
{
    private readonly ILogger<DataCleanupService> _logger;
    private readonly IServiceScopeFactory _scopeFactory;

    public DataCleanupService(
        IServiceScopeFactory scopeFactory,
        ILogger<DataCleanupService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();

        await PerformCleanup();

        using var timer = new PeriodicTimer(TimeSpan.FromDays(1));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                _ = await timer.WaitForNextTickAsync(stoppingToken);
                await PerformCleanup();
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Application is shutting down.  Stopping data cleanup service.");
            }

        }
    }

    private async Task PerformCleanup()
    {
        try
        {
            await RemoveExpiredDbRecords();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error during data cleanup.");
        }
    }

    private async Task RemoveExpiredDbRecords()
    {
        using var scope = _scopeFactory.CreateScope();
        var dataService = scope.ServiceProvider.GetRequiredService<IDataService>();
        await dataService.CleanupOldRecords();
    }
}
