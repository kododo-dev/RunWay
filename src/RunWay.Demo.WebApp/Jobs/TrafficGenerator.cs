using Kododo.RunWay.Schedule;

namespace Kododo.RunWay.Demo.WebApp.Jobs;

// Every few seconds schedules a random job, some failing, retried or planned up to 45 minutes ahead.
internal class TrafficGenerator(IServiceScopeFactory scopes, ILogger<TrafficGenerator> logger) : BackgroundService
{
    private static readonly string[] Caches = ["cache-invalidation", "thumbnails", "search-index", "sitemap", "price-list"];
    private static readonly string[] Reports = ["Daily Orders", "Monthly Sales Summary", "Stock Levels", "Churn by Region"];
    private static readonly string[] Endpoints = ["payments.example.com", "shipping.example.com", "crm.example.com"];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The runner and the database start first.
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await ScheduleOneAsync(scope.ServiceProvider.GetRequiredService<IScheduler>(), stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not schedule a demo job.");
            }
            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(2000, 6000)), stoppingToken);
        }
    }

    private static async Task ScheduleOneAsync(IScheduler runway, CancellationToken ct)
    {
        var pick = Random.Shared.Next(100);
        switch (pick)
        {
            case < 35:
                await runway.Job(new QuickJob { TaskName = Any(Caches) }).ScheduleAsync(ct);
                break;
            case < 50:
                await runway.Job(new ReportJob { ReportName = Any(Reports), Rows = Random.Shared.Next(1_000, 50_000) })
                    .WithPriority(Random.Shared.Next(0, 3)).ScheduleAsync(ct);
                break;
            case < 58:
                await runway.Job(new DataSyncJob { Source = "orders-db", Destination = "analytics-db", RecordCount = Random.Shared.Next(5_000, 80_000) })
                    .ScheduleAsync(ct);
                break;
            case < 62:
                await runway.Job(new ExportJob { Format = Random.Shared.Next(2) == 0 ? "CSV" : "XLSX", TotalRecords = Random.Shared.Next(50_000, 300_000) })
                    .ScheduleAsync(ct);
                break;
            case < 77:
                await runway.Job(new FlakyJob { Endpoint = Any(Endpoints), FailurePercent = 50 })
                    .WithRetryDelaysInSeconds(5, 15, 30).ScheduleAsync(ct);
                break;
            case < 83:
                await runway.Job(new FailingJob { Reason = "the import file is missing" })
                    .WithRetryDelaysInSeconds(10).ScheduleAsync(ct);
                break;
            default:
                // Planned for later: half within two minutes, the rest spread over the next 45 minutes.
                var delay = Random.Shared.Next(2) == 0 ? Random.Shared.Next(30, 120) : Random.Shared.Next(120, 2700);
                await runway.Job(new QuickJob { TaskName = $"{Any(Caches)} (planned)" })
                    .ScheduleAsync(DateTimeOffset.UtcNow.AddSeconds(delay), ct);
                break;
        }
    }

    private static string Any(string[] values) => values[Random.Shared.Next(values.Length)];
}
