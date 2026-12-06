using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Store;
namespace Kododo.RunWay.Schedule;

public interface IRecurringJobBuilder<T> : IJobBuilder<T>
{
    // The settings return the recurring builder, so a chain can end with SetRecurrenceAsync.
    new IRecurringJobBuilder<T> AsTransactional(bool transactional);
    new IRecurringJobBuilder<T> WithPriority(int priority);
    new IRecurringJobBuilder<T> WithRetryDelaysInSeconds(params int[] retryDelaysInSeconds);
    /// <inheritdoc cref="IJobBuilder{T}.WithTimeout"/>
    new IRecurringJobBuilder<T> WithTimeout(TimeSpan timeout);

    Task SetRecurrenceAsync(string key, string cronExpression, CancellationToken stoppingToken);
}

internal sealed class RecurringJobBuilder<T> : JobBuilder<T>, IRecurringJobBuilder<T>
{
    private readonly T _data;
    private readonly IStore _store;
    private readonly IRecurrenceCalculator _recurrenceCalculator;
    private readonly RunWayOptions _options;
    private bool _triedCreate;

    public RecurringJobBuilder(T data, IStore store, IRecurrenceCalculator recurrenceCalculator, RunWayOptions options) : base(options)
    {
        _data = data;
        _store = store;
        _recurrenceCalculator = recurrenceCalculator;
        _options = options;
    }

    public new IRecurringJobBuilder<T> AsTransactional(bool transactional) { base.AsTransactional(transactional); return this; }

    public new IRecurringJobBuilder<T> WithPriority(int priority) { base.WithPriority(priority); return this; }

    public new IRecurringJobBuilder<T> WithRetryDelaysInSeconds(params int[] retryDelaysInSeconds)
    {
        base.WithRetryDelaysInSeconds(retryDelaysInSeconds);
        return this;
    }

    public new IRecurringJobBuilder<T> WithTimeout(TimeSpan timeout) { base.WithTimeout(timeout); return this; }

    public async Task SetRecurrenceAsync(string key, string cronExpression, CancellationToken stoppingToken)
    {
        ValidateExpression(cronExpression);

        const int attempts = 3;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await SetOnceAsync(key, cronExpression, stoppingToken);
                return;
            }
            catch (Exception ex) when (Transactional && attempt < attempts && ex is not OperationCanceledException)
            {
                // Another instance set the same recurrence at the same time: a newer version, or the same key inserted
                // first. Our own transaction is rolled back, so it can start again from what is stored now. In the
                // caller's transaction it cannot, since a failed statement can abort the whole transaction.
                if (!_store.IsConcurrencyException(ex) && !(_triedCreate && await _store.FindRecurrenceAsync(new RecurrenceId(key), stoppingToken) != null))
                    throw;
            }
        }
    }

    // Checked before anything is stored: a running job or AsTransactional(false) would otherwise keep a recurrence
    // that can never get its next job.
    private void ValidateExpression(string cronExpression)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cronExpression);
        try
        {
            _recurrenceCalculator.CalculateNextOccurrence(cronExpression, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (ex is not ArgumentException)
        {
            throw new ArgumentException($"'{cronExpression}' is not a valid cron expression: {ex.Message}", nameof(cronExpression), ex);
        }
    }

    private async Task SetOnceAsync(string key, string cronExpression, CancellationToken stoppingToken)
    {
        var recurrenceId = new RecurrenceId(key);
        var jobData = _options.JobDataSerializer.Serialize(_data);
        var jobOptions = JobOptionsBuilder.Build();
        var recurrence = Recurrence.CreateNew(recurrenceId, cronExpression, jobData, jobOptions);
        var existingRecurrence = await _store.FindRecurrenceAsync(recurrenceId, stoppingToken);

        // A recurrence without a waiting or running job has stopped; setting it again starts it.
        if (existingRecurrence != null && existingRecurrence.Equals(recurrence)
            && existingRecurrence.CurrentJob is { } current && !current.Status.IsCompleted())
            return;

        await using var transaction = Transactional ? await _store.BeginTransactionAsync(stoppingToken) : null;
        if (existingRecurrence == null)
        {
            _triedCreate = true;
            await CreateAsync(recurrence, stoppingToken);
        }
        else
            await UpdateAsync(recurrence, existingRecurrence, stoppingToken);

        if (transaction != null) await transaction.CommitAsync(stoppingToken);
    }

    private async Task UpdateAsync(Recurrence recurrence, Recurrence existingRecurrence, CancellationToken stoppingToken)
    {
        var cronChanged = !existingRecurrence.Rule.Equals(recurrence.Rule);
        existingRecurrence.Update(recurrence.Rule, recurrence.Data, recurrence.Options);
        var currentJob = existingRecurrence.CurrentJob;

        if (currentJob is { IsWaiting: true })
        {
            // Reconfigure the waiting job instead of creating a second one, so nothing runs twice or with old settings.
            var scheduledAt = cronChanged
                ? _recurrenceCalculator.CalculateNextOccurrence(recurrence.Rule, DateTimeOffset.UtcNow)
                : currentJob.ScheduledAt;
            currentJob.Reconfigure(recurrence.Data, recurrence.Options, scheduledAt);
            try
            {
                await _store.UpdateWithoutTransactionAsync(currentJob, stoppingToken);
            }
            catch (Exception ex) when (_store.IsConcurrencyException(ex))
            {
                // A runner started the job meanwhile: it runs with the old settings, the next one gets the new ones.
            }
        }
        else if (currentJob is null || currentJob.Status.IsCompleted())
        {
            var nextOccurrence = _recurrenceCalculator.CalculateNextOccurrence(recurrence.Rule, DateTimeOffset.UtcNow);
            var job = await _store.CreateWithoutTransactionAsync(Job.CreateNew(existingRecurrence, nextOccurrence), stoppingToken);
            existingRecurrence.AssignJob(job);
        }
        // A running job keeps its settings; the next one is created from the updated recurrence when it completes.

        await _store.UpdateRecurrenceWithoutTransactionAsync(existingRecurrence, stoppingToken);
    }

    private async Task CreateAsync(Recurrence recurrence, CancellationToken stoppingToken)
    {
        await _store.CreateRecurrenceWithoutTransactionAsync(recurrence, stoppingToken);
        var nextOccurrence = _recurrenceCalculator.CalculateNextOccurrence(recurrence.Rule, DateTimeOffset.UtcNow);
        var job = Job.CreateNew(recurrence, nextOccurrence);
        job = await _store.CreateWithoutTransactionAsync(job, stoppingToken);
        recurrence.AssignJob(job);
        await _store.UpdateRecurrenceWithoutTransactionAsync(recurrence, stoppingToken);
    }
}