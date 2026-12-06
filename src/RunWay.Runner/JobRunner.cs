using System.Runtime.CompilerServices;
using Kododo.RunWay.Core.Store;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Kododo.RunWay.Runner;

internal sealed class JobRunner(IOptions<JobRunnerOptions> options, ILogger<JobRunner> logger, IServiceProvider serviceProvider) : BackgroundService
{
    private readonly JobRunnerOptions _options = options.Value;
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    internal TimeSpan RegistrationRetryDelay { get; init; } = TimeSpan.FromSeconds(5);
    
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var registration = await InitializeAsync(stoppingToken);
        if (registration == null) return;
        
        var tasks = Enumerable.Range(0, _options.ThreadsCount)
            .Select(_ => Task.Run(() => new JobsRunnerTask(_semaphore, _options.Interval, registration, serviceProvider, logger).Run(stoppingToken), stoppingToken))
            .ToList();
        
        tasks.Add(Task.Run(() => new HeartBeatTask(registration, _options.HeartbeatInterval, serviceProvider, logger).Run(stoppingToken), stoppingToken));
        tasks.Add(Task.Run(() => new MaintenanceTask(_options.MaintenanceInterval, _options.DeleteSucceededAfterTimeSpan, serviceProvider, logger).Run(stoppingToken), stoppingToken));
        
        await WaitForTasksAsync(Task.WhenAll(tasks), registration, stoppingToken);
        await CleanupAsync(registration);
    }

    // A handler that ignores its token would keep the shutdown waiting for good, and the host gives up on the runner
    // after its shutdown timeout, before the runner is removed. So the runner waits for its threads at most for the
    // heartbeat timeout, and no longer than until the host's shutdown timeout runs out, and is removed anyway; the
    // job of such a handler is failed by maintenance on another runner and tried again.
    private async Task WaitForTasksAsync(Task tasks, RunnerRegistration registration, CancellationToken stoppingToken)
    {
        await tasks.WaitAsync(stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (tasks.IsCompleted) return;

        var limit = ShutdownWaitLimit ?? _options.HeartbeatTimeout;
        var hostGivesUp = _hostStopToken?.Value ?? CancellationToken.None;
        await tasks.WaitAsync(limit, hostGivesUp).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (tasks.IsCompleted) return;

        logger.LogWarning(
            "Runner {RunnerId} stops while handlers of its jobs {JobIds} still run: they ignore the cancellation of their token and did not stop in time. The runner is removed without them; their jobs are failed by maintenance and tried again.",
            registration.Current.Id.Value, string.Join(", ", registration.RunningJobIds.Select(x => x.Value)));
    }

    /// <summary>The longest wait for the threads when the host stops; the heartbeat timeout by default.</summary>
    internal TimeSpan? ShutdownWaitLimit { get; init; }

    // Cancelled by the host when its shutdown timeout runs out.
    private volatile StrongBox<CancellationToken>? _hostStopToken;

    // The base stops waiting for the runner when the host's token is cancelled; the runner removes itself just then,
    // so it is waited for a little longer.
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _hostStopToken = new StrongBox<CancellationToken>(cancellationToken);
        try
        {
            await base.StopAsync(cancellationToken);
        }
        finally
        {
            if (ExecuteTask is { IsCompleted: false } running)
                await running.WaitAsync(CleanupTimeout).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }

    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(5);

    public override void Dispose()
    {
        base.Dispose();
        _semaphore.Dispose();
    }

    // The database may not be up yet when the application starts; an error here would stop the whole host, so the
    // registration is tried again until it succeeds or the host stops. Returns null when the host stops first.
    internal async Task<RunnerRegistration?> InitializeAsync(CancellationToken stoppingToken)
    {
        var runWayOptions = serviceProvider.GetRequiredService<RunWayOptions>();
        var jobTypes = JobHandlers.ClaimedTypes(_options.HandlerTypes)
            .Select(t => runWayOptions.JobDataSerializer.SerializeType(t))
            .Distinct()
            .ToArray();

        var registration = new RunnerRegistration(_options.Name, jobTypes, _options.HeartbeatTimeout);
        while (true)
        {
            try
            {
                await using var scope = serviceProvider.CreateAsyncScope();
                var store = scope.ServiceProvider.GetRequiredService<IStore>();
                await registration.RegisterAsync(store, stoppingToken);
                return registration;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Runner {Name} could not be registered; trying again in {Delay}.", _options.Name, RegistrationRetryDelay);
            }

            try
            {
                await Task.Delay(RegistrationRetryDelay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }
    }
    
    private async Task CleanupAsync(RunnerRegistration registration)
    {
        await using var scope = serviceProvider.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IStore>();
        using var timeout = new CancellationTokenSource(CleanupTimeout);
        await store.RemoveRunnerAsync(registration.Current.Id, timeout.Token);
    }
}