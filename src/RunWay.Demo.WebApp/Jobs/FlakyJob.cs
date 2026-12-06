using Kododo.RunWay.Core.Handlers;

namespace Kododo.RunWay.Demo.WebApp.Jobs;

internal class FlakyJob
{
    public required string Endpoint { get; set; }

    // Percent of tries that fail, 0 to 100.
    public int FailurePercent { get; set; } = 50;
}

internal class FlakyJobHandler : IJobHandler<FlakyJob>
{
    public async Task HandleAsync(FlakyJob data, CancellationToken stoppingToken)
    {
        Console.WriteLine($"[FlakyJob] Calling {data.Endpoint}...");
        await Task.Delay(TimeSpan.FromSeconds(Random.Shared.Next(1, 6)), stoppingToken);
        if (Random.Shared.Next(100) < data.FailurePercent)
            throw new HttpRequestException($"{data.Endpoint} answered 503 Service Unavailable");
        Console.WriteLine($"[FlakyJob] {data.Endpoint} answered.");
    }
}
