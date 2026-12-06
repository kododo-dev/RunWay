using Kododo.RunWay.Core.Handlers;
using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Jobs.Audit;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kododo.RunWay.Runner;

internal sealed class JobsRunnerTask : BaseTask
{
    private readonly SemaphoreSlim _semaphore;
    private readonly TimeSpan _interval;
    private readonly RunnerRegistration _registration;
    private readonly ILogger _logger;
    private static readonly TimeSpan[] SaveRetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)];
    // The longest a CancellationTokenSource can wait before it cancels, about 49.7 days.
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // The registration is read for every claim: the runner gets a new id when it is registered again.
    public JobsRunnerTask(SemaphoreSlim semaphore, TimeSpan interval, RunnerRegistration registration, IServiceProvider serviceProvider, ILogger logger)
        : base(serviceProvider, logger)
    {
        _semaphore = semaphore;
        _interval = interval;
        _registration = registration;
        _logger = logger;
    }

    protected internal override async Task ExecuteAsync(AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        // No registration while the runner registers again after it expired.
        var lease = _registration.TryEnter();
        if (lease == null)
        {
            await Task.Delay(_interval, stoppingToken);
            return;
        }

        Job? job = null;
        bool lostRace;
        try
        {
            (job, lostRace) = await ClaimAsync(lease.Runner, store, stoppingToken);
            if (job != null)
            {
                lease.Track(job.Id);
                var (released, failure) = await RunAsync(job, scope, lease.Token, stoppingToken);
                // A job stopped by the shutdown of its runner, or because the runner expired, did not fail: it goes
                // back to the queue without using a try.
                if (released) job.Released();
                else if (failure == null) job.Succeeded();
                else job.Failed(failure);

                await SaveResultAsync(job, lease.Runner, scope, store, stoppingToken);
            }
        }
        finally
        {
            lease.Exit(job?.Id);
        }

        if (job == null && !lostRace) await Task.Delay(_interval, stoppingToken);
    }

    // A job whose result is not saved stays running for good while its runner is alive, so a passing database error
    // gets a few more tries. Each in a new scope: the failed one may have left its connection or context unusable.
    // The saving itself is not cancelled on shutdown, or the result would never be saved; only the waits between the
    // tries are cut short then. A result is dropped when the job was changed meanwhile: then it was failed by
    // maintenance after this runner expired, and its next try may already run.
    private async Task SaveResultAsync(Job job, RunnerInfo runner, AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        await using var stores = new RetryScope(ServiceProvider, scope, store);
        Job? saved;
        try
        {
            saved = await WithRetriesAsync(stores, s => s.UpdateAsync(job, CancellationToken.None), job, stoppingToken);
        }
        catch (Exception ex) when (stores.Store.IsConcurrencyException(ex))
        {
            // An earlier try may have been saved after all, with only its answer lost. The lookup gets the same
            // tries, or a passing error here would lose the result and the next job of its recurrence.
            var found = stores.Retried
                ? await WithRetriesAsync(stores, s => FindSavedResultAsync(job, s), job, stoppingToken)
                : SavedResult.NotFound;
            saved = found.Current;
            if (found.ChangedLater) LogChangedLater(job, runner);
            else if (saved == null) LogDropped(job, runner, ex);
        }

        if (saved != null) await OnCompletedAsync(saved, stores.Scope, stores.Store, CancellationToken.None);
    }

    // Concurrency errors are not tried again: the job was changed by someone else.
    private async Task<T> WithRetriesAsync<T>(RetryScope stores, Func<IStore, Task<T>> action, Job job, CancellationToken stoppingToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await action(stores.Store);
            }
            catch (Exception ex) when (attempt < SaveRetryDelays.Length && !stores.Store.IsConcurrencyException(ex))
            {
                _logger.LogWarning(ex, "The result of job {JobId} could not be saved; trying again.", job.Id.Value);
                try
                {
                    await Task.Delay(SaveRetryDelays[attempt], stoppingToken);
                }
                catch (OperationCanceledException)
                {
                }
                await stores.RenewAsync();
            }
        }
    }

    private static async Task<SavedResult> FindSavedResultAsync(Job result, IStore store)
    {
        var current = await store.FindAsync(result.Id, CancellationToken.None);
        if (current == null || current.Version <= result.Version) return SavedResult.NotFound;

        JobDetails details;
        try
        {
            details = await store.GetDetailsAsync(result.Id, CancellationToken.None);
        }
        catch (KeyNotFoundException)
        {
            return SavedResult.NotFound;
        }

        if (IsSavedResult(current, details.Audit, result)) return new SavedResult(current, false);
        // Saved, and changed again after that, e.g. by maintenance or by hand: the result is not lost, but what
        // followed it is not known here.
        return current.Version > result.Version + 1 && HasRecordOf(details.Audit, result)
            ? new SavedResult(null, true)
            : SavedResult.NotFound;
    }

    private readonly record struct SavedResult(Job? Current, bool ChangedLater)
    {
        public static SavedResult NotFound => default;
    }

    // The job as this runner saved it: one version on, with the same result, and with the audit record of this very
    // result. The state alone is not enough: maintenance fails a job of a lost runner to the same state as a failure
    // of its handler, and the failure of the handler would then be lost.
    internal static bool IsSavedResult(Job current, IEnumerable<JobAuditRecord> audit, Job result) =>
        current.Version == result.Version + 1
        && current.Status == result.Status
        && current.RetriesCount == result.RetriesCount
        && current.RunnerId == result.RunnerId
        && HasRecordOf(audit, result);

    // The audit record of this very result.
    internal static bool HasRecordOf(IEnumerable<JobAuditRecord> audit, Job result)
    {
        var record = result.PendingEvents.LastOrDefault();
        return record != null
            // Stores may keep the time less precisely than .NET.
            && audit.Any(a => a.Type == record.Type && a.Details == record.Details && (a.Time - record.Time).Duration() < TimeSpan.FromMilliseconds(1));
    }

    private void LogChangedLater(Job result, RunnerInfo runner) =>
        _logger.LogWarning(
            "The result of job {JobId} was saved, but its answer was lost and the job was changed after that, e.g. failed by maintenance after runner {RunnerId} expired, so its recurrence is not moved on from here. Result: {Status}.",
            result.Id.Value, runner.Id.Value, result.Status);

    // The scope of the store, made anew after an error: the failed one may have left its connection or context
    // unusable.
    private sealed class RetryScope(IServiceProvider serviceProvider, AsyncServiceScope scope, IStore store) : IAsyncDisposable
    {
        private AsyncServiceScope? _own;

        public AsyncServiceScope Scope { get; private set; } = scope;
        public IStore Store { get; private set; } = store;
        public bool Retried => _own != null;

        public async Task RenewAsync()
        {
            if (_own is { } previous) await previous.DisposeAsync();
            _own = null;
            var next = serviceProvider.CreateAsyncScope();
            _own = next;
            Scope = next;
            Store = next.ServiceProvider.GetRequiredService<IStore>();
        }

        public ValueTask DisposeAsync() => _own is { } own ? own.DisposeAsync() : ValueTask.CompletedTask;
    }

    private void LogDropped(Job result, RunnerInfo runner, Exception ex)
    {
        var failure = result.PendingEvents.LastOrDefault(e => e.Type == JobAuditRecordType.Failed)?.Details;
        _logger.LogWarning(ex,
            "The result of job {JobId} was dropped: the job was changed meanwhile, e.g. failed by maintenance after runner {RunnerId} expired, and its next try may already run. Result: {Status}. Failure: {Failure}",
            result.Id.Value, runner.Id.Value, result.Status, failure ?? "none");
    }

    // The job is claimed before its data is read, so a job that cannot run fails like any other instead of being
    // picked again and again.
    private async Task<(Job? Job, bool LostRace)> ClaimAsync(RunnerInfo runnerInfo, IStore store, CancellationToken stoppingToken)
    {
        var query = new JobQuery
        {
            Filter = new JobsFilter
            {
                Statuses = [JobStatus.Scheduled],
                MaxScheduledAt = DateTimeOffset.UtcNow,
                SuitableForRunnerId = runnerInfo.Id,
                // A job failed by maintenance while its handler here ignores its token may be due again: one process
                // does not run the same job twice at once.
                ExcludedIds = _registration.OrphanedJobIds
            },
            Sorting =
            [
                new JobsSorting(JobSortingField.Priority, false),
                new JobsSorting(JobSortingField.ScheduledAt)
            ]
        };

        // The threads of one runner claim one at a time, so they do not all go for the same job.
        await _semaphore.WaitAsync(stoppingToken);
        try
        {
            var job = await store.GetOneOrDefaultAsync(query, stoppingToken);
            if (job == null) return (null, false);

            job.Started(runnerInfo);
            return (await store.UpdateAsync(job, stoppingToken), false);
        }
        catch (Exception ex) when (store.IsConcurrencyException(ex))
        {
            return (null, true);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    // The timeout is cooperative: it cancels the handler's token. A handler that does not stop is waited for, not
    // abandoned, since its job would otherwise be tried again while the first try still runs. The token is also
    // cancelled when the runner shuts down or its registration expires.
    private static async Task<(bool Released, string? Failure)> RunAsync(Job job, AsyncServiceScope scope, CancellationToken leaseToken, CancellationToken stoppingToken)
    {
        object data;
        IJobHandler handler;
        try
        {
            var serializer = scope.ServiceProvider.GetRequiredService<RunWayOptions>().JobDataSerializer;
            data = serializer.Deserialize(job.Data);
            handler = JobHandlers.Resolve(scope.ServiceProvider, data.GetType());
        }
        catch (Exception ex)
        {
            return (false, $"The job's data could not be read as {job.Data.Type}, or it has no handler: {ex}");
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, leaseToken);
        try
        {
            if (HasLimit(job.Options.Timeout)) cts.CancelAfter(job.Options.Timeout);
            await handler.HandleAsync(data, cts.Token);
            return (false, null);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested || leaseToken.IsCancellationRequested)
        {
            return (true, null);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            return (false, $"Job timed out after {job.Options.Timeout}.");
        }
        catch (Exception ex)
        {
            return (false, ex.ToString());
        }
    }

    // Zero, negative or infinite timeouts, and those longer than a timer can wait, mean no limit.
    internal static bool HasLimit(TimeSpan timeout) => timeout > TimeSpan.Zero && timeout <= MaxTimeout;
}