using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kododo.RunWay.Runner;

internal sealed class MaintenanceTask : BaseTask
{
    private readonly TimeSpan _interval;
    private readonly TimeSpan? _deleteSucceededAfterTimeSpan;
    private readonly ILogger _logger;
    private Dictionary<RecurrenceId, int> _stopped = [];
    
    public MaintenanceTask(TimeSpan interval, TimeSpan? deleteSucceededAfterTimeSpan, IServiceProvider serviceProvider, ILogger logger)
        : base(serviceProvider, logger)
    {
        _interval = interval;
        _deleteSucceededAfterTimeSpan = deleteSucceededAfterTimeSpan;
        _logger = logger;
    }

    protected internal override async Task ExecuteAsync(AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        try
        {
            await FailJobsOfLostRunnersAsync(scope, store, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "An error occurred while executing the maintenance loop of the job runner.");
        }

        try
        {
            await RepairRecurrencesAsync(scope, store, stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
        {
            _logger.LogError(ex, "An error occurred while repairing recurrences in the maintenance loop of the job runner.");
        }

        if (_deleteSucceededAfterTimeSpan.HasValue)
        {
            try
            {
                var filter = new JobsFilter()
                {
                    Statuses = [JobStatus.Succeeded],
                    MaxModifiedAt = DateTimeOffset.UtcNow.Subtract(_deleteSucceededAfterTimeSpan.Value)
                };
                        
                await store.DeleteAsync(filter, stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while deleting old jobs in the maintenance loop of the job runner.");
            }
        }
                
        await Task.Delay(_interval, stoppingToken);
    }

    // A runner is lost once it has expired by the clock of the store: it can then neither be kept alive nor claim a job,
    // so its running jobs can be failed safely here, and may be tried again at once. Its handlers may still be running
    // somewhere, which is why delivery is at least once. The runner is removed only when no job points at it any more;
    // one claimed in the meantime is failed on the next pass.
    private async Task FailJobsOfLostRunnersAsync(AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        var lost = (await store.GetAllRunnersAsync(stoppingToken)).Where(x => x.Status == RunnerStatus.Offline).ToArray();
        foreach (var runner in lost)
        {
            var query = new JobsQuery
            {
                Filter = new JobsFilter
                {
                    AssignedRunnerId = runner.Id
                },
                Pagination = new Pagination(1, 100)
            };

            var jobs = await store.GetManyAsync(query, stoppingToken);
            foreach (var job in jobs.Items)
            {
                try
                {
                    job.Failed("Runner was lost while job was running.");
                    var completedJob = await store.UpdateAsync(job, stoppingToken);
                    await OnCompletedAsync(completedJob, scope, store, stoppingToken);
                }
                catch (Exception ex) when (store.IsConcurrencyException(ex))
                {
                    _logger.LogWarning(ex, "Job {JobId} of lost runner {RunnerId} was changed by another runner at the same time.", job.Id.Value, runner.Id.Value);
                }
            }

            if (jobs.Items.Count < jobs.TotalItems) continue;
            if (await store.RemoveLostRunnerAsync(runner.Id, stoppingToken))
            {
                _logger.LogInformation("Lost runner {RunnerId} ({Name}) was removed.", runner.Id.Value, runner.Name);
            }
        }
    }

    // A recurrence whose next job could not be created after the last one completed would otherwise stop for good.
    // One is repaired only when the previous pass found it stopped at the same version: in between, SetRecurrenceAsync
    // or a runner may be about to give it its next job.
    private async Task RepairRecurrencesAsync(AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        const int pageSize = 100;
        var stopped = new Dictionary<RecurrenceId, int>();
        for (var page = 1; ; page++)
        {
            var recurrences = await store.GetRecurrencesAsync(new Pagination(page, pageSize), stoppingToken);
            foreach (var recurrence in recurrences.Items.Where(r => r.CurrentJob is null || r.CurrentJob.Status.IsCompleted()))
            {
                stopped[recurrence.Id] = recurrence.Version;
                if (!_stopped.TryGetValue(recurrence.Id, out var version) || version != recurrence.Version) continue;

                try
                {
                    await TriggerRecurrenceAsync(recurrence, scope, store, stoppingToken);
                }
                catch (Exception ex) when (store.IsConcurrencyException(ex))
                {
                    // A runner or SetRecurrenceAsync created the next job meanwhile.
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    _logger.LogError(ex, "Recurrence {RecurrenceId} could not be started again.", recurrence.Id.Value);
                }
            }

            if (page * pageSize >= recurrences.TotalItems) break;
        }

        _stopped = stopped;
    }
}