using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Store;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kododo.RunWay.Runner;

internal abstract class BaseTask(IServiceProvider serviceProvider, ILogger logger)
{
    private static readonly TimeSpan ErrorDelay = TimeSpan.FromSeconds(5);

    protected IServiceProvider ServiceProvider => serviceProvider;

    public async Task Run(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            IStore? store = null;
            // The scope too: a store that cannot be created now, e.g. while the database is down, must not end the
            // loop for good.
            try
            {
                await using var scope = serviceProvider.CreateAsyncScope();
                store = scope.ServiceProvider.GetRequiredService<IStore>();
                await ExecuteAsync(scope, store, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception ex) when (store != null && store.IsConcurrencyException(ex))
            {
                logger.LogWarning(ex, "A job or recurrence was changed by another runner at the same time; this change was dropped.");
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "An error occurred while executing the job runner.");
                try
                {
                    await Task.Delay(ErrorDelay, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
    }

    protected static async Task OnCompletedAsync(Job job, AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        if (job.RecurrenceId != null && job.Status.IsCompleted())
        {
            await TriggerRecurrenceAsync(job, job.RecurrenceId.Value, scope, store, stoppingToken);
        }
    }
    
    private static async Task TriggerRecurrenceAsync(Job job, RecurrenceId recurrenceId, AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        var recurrence = await store.FindRecurrenceAsync(recurrenceId, stoppingToken);
        if (recurrence != null && recurrence.CurrentJob?.Id == job.Id)
        {
            await TriggerRecurrenceAsync(recurrence, scope, store, stoppingToken);
        }
    }
    
    protected static async Task TriggerRecurrenceAsync(Recurrence recurrence, AsyncServiceScope scope, IStore store,
        CancellationToken stoppingToken)
    {
        var recurrenceCalculator = scope.ServiceProvider.GetRequiredService<IRecurrenceCalculator>();
        var nextOccurrence = recurrenceCalculator.CalculateNextOccurrence(recurrence.Rule, DateTimeOffset.UtcNow);
            
        await using var transaction = await store.BeginTransactionAsync(stoppingToken);

        var job = Job.CreateNew(recurrence, nextOccurrence);
        job = await store.CreateWithoutTransactionAsync(job, stoppingToken);
        recurrence.AssignJob(job);
        await store.UpdateRecurrenceWithoutTransactionAsync(recurrence, stoppingToken);
            
        await transaction.CommitAsync(stoppingToken);
    }

    protected internal abstract Task ExecuteAsync(AsyncServiceScope scope, IStore store, CancellationToken stoppingToken);
}