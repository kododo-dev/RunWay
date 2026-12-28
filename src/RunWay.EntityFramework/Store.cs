using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Jobs.Audit;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Kododo.RunWay.EntityFramework.Entities;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace Kododo.RunWay.EntityFramework;

internal sealed class Store(JobsDbContext db) : IStore
{
    public async Task<Job?> FindAsync(JobId jobId, CancellationToken stoppingToken)
    {
        if (!long.TryParse(jobId.Value, out var id)) return null;
        var dbJob = await db.Jobs
            .Include(x => x.Recurrence)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, stoppingToken);
        
        return dbJob == null ? null : ToJob(dbJob);
    }
    
    // The times of runners are taken from the clock of the database (DateTime.UtcNow inside a query is translated to
    // it), so that runners on machines whose clocks disagree still agree on which of them has expired.
    public Task<RunnerId> RegisterRunnerAsync(string name, IReadOnlyCollection<string> types, TimeSpan timeout, CancellationToken stoppingToken) =>
        UntrackedAsync(() => AddRunnerAsync(name, types, timeout, stoppingToken));

    private async Task<RunnerId> AddRunnerAsync(string name, IReadOnlyCollection<string> types, TimeSpan timeout, CancellationToken stoppingToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
        var dbRunner = new DbRunner
        {
            Name = name,
            CreatedAt = DateTime.UtcNow,
            LastSeenAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow,
            JobTypes = types.Select(x => new DbRunnerJobType
            {
                JobType = x
            }).ToList()
        };
        
        db.Runners.Add(dbRunner);
        await db.SaveChangesAsync(stoppingToken);
        var seconds = TimeoutInSeconds(timeout);
        await db.Runners
            .Where(x => x.Id == dbRunner.Id)
            .ExecuteUpdateAsync(
                x => x.SetProperty(w => w.CreatedAt, w => DateTime.UtcNow)
                    .SetProperty(w => w.LastSeenAt, w => DateTime.UtcNow)
                    .SetProperty(w => w.ExpiresAt, w => DateTime.UtcNow.AddSeconds(seconds)),
                stoppingToken);
        await transaction.CommitAsync(stoppingToken);
        return new RunnerId(dbRunner.Id.ToString());
    }

    // Only a runner that has not expired is kept alive: once expired, another runner may already be failing its jobs
    // and about to remove it.
    public async Task<bool> KeepAliveAsync(RunnerId runnerId, TimeSpan timeout, CancellationToken stoppingToken)
    {
        if (!long.TryParse(runnerId.Value, out var id)) return false;
        var seconds = TimeoutInSeconds(timeout);
        await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
        var updated = await db.Runners
            .Where(x => x.Id == id && x.ExpiresAt > DateTime.UtcNow)
            .ExecuteUpdateAsync(
                x => x.SetProperty(w => w.LastSeenAt, w => DateTime.UtcNow)
                    .SetProperty(w => w.ExpiresAt, w => DateTime.UtcNow.AddSeconds(seconds)),
                stoppingToken);
        // With SET NOCOUNT ON, SQL Server reports -1 rows whatever was updated; the row itself tells then.
        var alive = updated >= 0
            ? updated > 0
            : await db.Runners.AnyAsync(x => x.Id == id && x.ExpiresAt > DateTime.UtcNow, stoppingToken);
        await transaction.CommitAsync(stoppingToken);
        return alive;
    }

    public async Task RemoveRunnerAsync(RunnerId runnerId, CancellationToken stoppingToken)
    {
        if (!long.TryParse(runnerId.Value, out var id)) return;
        await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
        // A job whose result could not be saved still points at the runner, and the reference has no ON DELETE. The
        // runner is expired instead, so that maintenance fails such jobs and then removes it.
        if (await db.Jobs.AnyAsync(j => j.RunnerId == id, stoppingToken))
        {
            // Explicit revocation must survive rounding or a backwards step of the database clock.
            await db.Runners
                .Where(x => x.Id == id)
                .ExecuteUpdateAsync(x => x.SetProperty(w => w.ExpiresAt, DateTime.UnixEpoch), stoppingToken);
        }
        else
        {
            await db.Runners
                .Where(x => x.Id == id)
                .ExecuteDeleteAsync(stoppingToken);
        }
        await transaction.CommitAsync(stoppingToken);
    }

    public async Task<bool> RemoveLostRunnerAsync(RunnerId runnerId, CancellationToken stoppingToken)
    {
        if (!long.TryParse(runnerId.Value, out var id)) return false;
        await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
        var deleted = await db.Runners
            .Where(x => x.Id == id && x.ExpiresAt <= DateTime.UtcNow && !db.Jobs.Any(j => j.RunnerId == x.Id))
            .ExecuteDeleteAsync(stoppingToken);
        var removed = deleted >= 0
            ? deleted > 0
            : !await db.Runners.AnyAsync(x => x.Id == id, stoppingToken);
        await transaction.CommitAsync(stoppingToken);
        return removed;
    }

    // Whole seconds, as SQL Server adds them to a date; at least one, so a runner is not born expired.
    private static double TimeoutInSeconds(TimeSpan timeout) =>
        Math.Clamp(Math.Floor(timeout.TotalSeconds), 1, int.MaxValue);

    public async Task<RunnerDetails> GetRunnerDetailsAsync(RunnerId runnerId, CancellationToken stoppingToken)
    {
        if (!long.TryParse(runnerId.Value, out var id)) throw RunnerNotFound(runnerId);
        return await db.Runners
            .AsNoTracking()
            .Include(x => x.JobTypes)
            .Where(x => x.Id == id)
            .Select(runner => new RunnerDetails(
                runnerId,
                runner.Name,
                runner.CreatedAt,
                runner.LastSeenAt,
                runner.JobTypes.Select(jt => jt.JobType).ToArray(),
                db.Jobs
                    .AsNoTracking()
                    .Include(x => x.Recurrence)
                    .Where(j => j.RunnerId == runner.Id)
                    .Select(job => ToJob(job))
                    .ToArray(),
                runner.ExpiresAt
            ))
            .FirstOrDefaultAsync(stoppingToken) ?? throw RunnerNotFound(runnerId);
    }

    public async Task<IReadOnlyCollection<Runner>> GetAllRunnersAsync(CancellationToken stoppingToken)
    {
        var runners = await db.Runners
            .AsNoTracking()
            .Select(x => new { x.Id, x.Name, x.LastSeenAt, x.ExpiresAt, Expired = x.ExpiresAt <= DateTime.UtcNow })
            .ToArrayAsync(stoppingToken);

        return runners.Select(w => new Runner(
            ToRunnerId(w.Id)!.Value,
            w.Name,
            w.LastSeenAt,
            w.ExpiresAt,
            w.Expired ? RunnerStatus.Offline : RunnerStatus.Online
        )).ToArray();
    }

    public async Task InitializeAsync(CancellationToken stoppingToken)
    {
        await db.Database.MigrateAsync(stoppingToken);
    }
    
    public Task<Job> CreateWithoutTransactionAsync(Job job, CancellationToken stoppingToken) =>
        UntrackedAsync(() => CreateJobAsync(job, stoppingToken));

    private async Task<Job> CreateJobAsync(Job job, CancellationToken stoppingToken)
    {
        long? recurrenceId = null;

        if (job.RecurrenceId.HasValue)
        {
            recurrenceId = await db.Recurrences
                .Where(x => x.Key == job.RecurrenceId.Value.Value)
                .Select(x => (long?)x.Id)
                .FirstOrDefaultAsync(stoppingToken);
        }
        
        var dbJob = new DbJob
        {
            Version = job.Version,
            ModifiedAt = DateTime.UtcNow,
            Status = JobStatus.Scheduled,
            Type = job.Data.Type,
            Data = job.Data.Data,
            ScheduledAt = job.ScheduledAt.UtcDateTime,
            Priority = job.Options.Priority,
            Options = new DbJobOptions(job.Options.RetryDelaysInSeconds.ToArray(), job.Options.Timeout),
            ReccurenceId = recurrenceId
        };

        db.Jobs.Add(dbJob);
        await db.SaveChangesAsync(stoppingToken);

        foreach (var auditRecord in job.PendingEvents)
        {
            db.JobsAudit.Add(ToDbJobAudit(auditRecord, dbJob.Id));
        }

        await db.SaveChangesAsync(stoppingToken);

        // The recurrence is not tracked, so it is set from the job itself.
        var created = ToJob(dbJob);
        return recurrenceId == null
            ? created
            : new Job(created.Id, created.Version, created.Data, created.Options, job.RecurrenceId, created.Status,
                created.RunnerId, created.ModifiedAt, created.ScheduledAt, created.RetriesCount);
    }

    public Task<Job> UpdateWithoutTransactionAsync(Job job, CancellationToken stoppingToken) =>
        UntrackedAsync(() => UpdateJobAsync(job, stoppingToken));

    private async Task<Job> UpdateJobAsync(Job job, CancellationToken stoppingToken)
    {
        var id = ParseId(job.Id);
        var dbJob = await db.Jobs
            .Include(x => x.Recurrence)
            .FirstAsync(x => x.Id == id, stoppingToken);
        
        if(dbJob.Version != job.Version)
        {
            throw new DbUpdateConcurrencyException("The job has a newer version");
        }

        dbJob.Version = job.Version + 1;
        dbJob.ModifiedAt = DateTime.UtcNow;
        dbJob.Status = job.Status;
        dbJob.ScheduledAt = job.ScheduledAt.UtcDateTime;
        dbJob.RetriesCount = job.RetriesCount;
        dbJob.RunnerId = job.RunnerId != null ? ParseId(job.RunnerId.Value) : null;
        dbJob.Type = job.Data.Type;
        dbJob.Data = job.Data.Data;
        dbJob.Priority = job.Options.Priority;
        dbJob.Options = new DbJobOptions(job.Options.RetryDelaysInSeconds.ToArray(), job.Options.Timeout);

        foreach (var auditRecord in job.PendingEvents)
        {
            db.JobsAudit.Add(ToDbJobAudit(auditRecord, id));
        }

        await db.SaveChangesAsync(stoppingToken);
        var result = await FindAsync(job.Id, stoppingToken) ?? throw new InvalidOperationException("Job not found after update");
        return result;
    }

    public async Task<Job> CreateAsync(Job job, CancellationToken stoppingToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
        var result = await this.CreateWithoutTransactionAsync(job, stoppingToken);
        await transaction.CommitAsync(stoppingToken);
        return result;
    }

    public async Task<Job> UpdateAsync(Job job, CancellationToken stoppingToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(stoppingToken);
        var result = await this.UpdateWithoutTransactionAsync(job, stoppingToken);
        await transaction.CommitAsync(stoppingToken);
        return result;
    }

    public Task<Job?> GetOneOrDefaultAsync(JobQuery query, CancellationToken stoppingToken)
    {
        var result = db.Jobs
            .Include(x => x.Recurrence)
            .AsNoTracking();

        if (query.Filter != null)
        {
            result = ApplyFilter(result, query.Filter);
        }
        
        if(query.Sorting != null && query.Sorting.Count > 0)
        {
            result = ApplySorting(result, query.Sorting);
        }
        
        return result.Select(x => ToJob(x)).FirstOrDefaultAsync(stoppingToken);
    }

    public async Task<PagedResult<Job>> GetManyAsync(JobsQuery query, CancellationToken stoppingToken)
    {
        var result = db.Jobs
            .Include(x => x.Recurrence)
            .AsNoTracking();

        if (query.Filter != null)
        {
            result = ApplyFilter(result, query.Filter);
        }
        
        var count = await result.CountAsync(stoppingToken);

        if (query.Pagination.Offset >= count) return new PagedResult<Job>([], count);

        // Always ordered: pages of an unordered query can repeat or skip jobs.
        result = ApplySorting(result, query.Sorting ?? []);

        result = result
            .Skip((int)query.Pagination.Offset)
            .Take(query.Pagination.PageSize);

        var pageItems = await result.Select(x => ToJob(x)).ToArrayAsync(stoppingToken);
        return new PagedResult<Job>(pageItems, count);
    }

    public Task<int> GetCountAsync(JobsFilter filter, CancellationToken stoppingToken)
    {
        var query = db.Jobs
            .AsNoTracking()
            .Include(x => x.Recurrence)
            .AsQueryable();
        
        query = ApplyFilter(query, filter);
        return query.CountAsync(stoppingToken);
    }

    public async Task<IReadOnlyCollection<JobTypeCount>> GetCountByTypeAsync(JobsFilter filter, CancellationToken stoppingToken)
    {
        var groups = await ApplyFilter(db.Jobs.AsNoTracking(), filter)
            .GroupBy(x => x.Type)
            .Select(g => new { Type = g.Key, Count = g.Count(), First = g.Min(x => x.ScheduledAt), Last = g.Max(x => x.ScheduledAt) })
            .ToArrayAsync(stoppingToken);

        return groups
            .Select(g => new JobTypeCount(g.Type, g.Count, AsUtc(g.First), AsUtc(g.Last)))
            .ToArray();

        static DateTimeOffset AsUtc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }

    public async Task<IReadOnlyList<int>> GetCountsByPeriodAsync(JobsFilter filter, IReadOnlyList<DateTimeOffset> bounds, CancellationToken stoppingToken)
    {
        var counts = new int[Math.Max(bounds.Count - 1, 0)];
        if (counts.Length == 0) return counts;

        var ends = bounds.Select(b => b.UtcDateTime).ToArray();
        // A query per batch, grouped by CASE WHEN scheduled_at <= ends[1] THEN 0 WHEN ... END. The CASE is nested once
        // per period, and SQL Server refuses nesting deeper than 10.
        const int batchSize = 8;
        for (var start = 0; start < counts.Length; start += batchSize)
        {
            var end = Math.Min(start + batchSize, counts.Length);
            var job = Expression.Parameter(typeof(DbJob), "x");
            var scheduledAt = Expression.Property(job, nameof(DbJob.ScheduledAt));
            Expression period = Expression.Constant(end - 1);
            for (var i = end - 2; i >= start; i--)
                period = Expression.Condition(Expression.LessThanOrEqual(scheduledAt, Expression.Constant(ends[i + 1])), Expression.Constant(i), period);

            var first = ends[start];
            var last = ends[end];
            var groups = await ApplyFilter(db.Jobs.AsNoTracking(), filter)
                .Where(x => x.ScheduledAt > first && x.ScheduledAt <= last)
                .GroupBy(Expression.Lambda<Func<DbJob, int>>(period, job))
                .Select(g => new { Period = g.Key, Count = g.Count() })
                .ToArrayAsync(stoppingToken);

            foreach (var g in groups) counts[g.Period] = g.Count;
        }

        return counts;
    }

    public async Task<IReadOnlyDictionary<JobId, string>> GetLastErrorsAsync(IReadOnlyCollection<JobId> jobIds, CancellationToken stoppingToken)
    {
        var ids = jobIds.Select(x => long.TryParse(x.Value, out var id) ? id : (long?)null).OfType<long>().ToArray();
        var failures = await db.JobsAudit
            .AsNoTracking()
            .Where(a => ids.Contains(a.JobId) && a.Type == JobAuditRecordType.Failed)
            .Select(a => new { a.JobId, a.Time, a.Details })
            .ToArrayAsync(stoppingToken);

        return failures
            .Where(a => a.Details != null)
            .GroupBy(a => a.JobId)
            .ToDictionary(g => ToJobId(g.Key), g => g.MaxBy(a => a.Time)!.Details!);
    }

    public async Task<JobDetails> GetDetailsAsync(JobId jobId, CancellationToken stoppingToken)
    {
        if (!long.TryParse(jobId.Value, out var id)) throw JobNotFound(jobId);
        var result = await db.Jobs
            .Include(x => x.Recurrence)
            .AsNoTracking()
            .Include(x => x.Runner)
            .Where(x => x.Id == id)
            .Select(job => new
            {
                Job = job,
                Audits = db.JobsAudit
                    .Where(a => a.JobId == job.Id)
                    .OrderByDescending(a => a.Time)
                    .ToArray()
            })
            .FirstOrDefaultAsync(stoppingToken) ?? throw JobNotFound(jobId);

        return new JobDetails(
            jobId,
            new JobData(result.Job.Type, result.Job.Data),
            new JobOptions(result.Job.Priority, result.Job.Options.RetryDelays, result.Job.Options.Timeout),
            result.Job.Recurrence == null ? null : ToRecurrenceId(result.Job.Recurrence.Key),
            result.Job.Status,
            result.Job.Runner != null ? ToRunnerInfo(result.Job.Runner) : null,
            result.Job.RetriesCount,
            result.Job.ModifiedAt,
            result.Job.ScheduledAt,
            result.Audits
                .Select(a => new JobAuditRecord(a.Time, a.Type, a.Details))
                .ToArray()
        );
    }

    private const int DeleteBatchSize = 1000;

    // In batches, each in a short transaction of its own, so that deleting many old jobs neither holds locks on the
    // tables for long nor grows one huge transaction. The audit and the jobs of a batch go by the same ids.
    public async Task DeleteAsync(JobsFilter filter, CancellationToken stoppingToken)
    {
        var lastId = long.MinValue;
        while (true)
        {
            var from = lastId;
            var ids = await ApplyFilter(db.Jobs.AsNoTracking(), filter)
                .Where(x => x.Id > from)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .Take(DeleteBatchSize)
                .ToArrayAsync(stoppingToken);
            if (ids.Length == 0) return;
            lastId = ids[^1];

            await using (var transaction = await db.Database.BeginTransactionAsync(stoppingToken))
            {
                // Checked again inside the transaction, as a job may have changed since. A job a recurrence still
                // points at stays: the reference has no ON DELETE. The recurrence lets it go when it gets its next job.
                var batch = await ApplyFilter(db.Jobs.AsNoTracking(), filter)
                    .Where(x => ids.Contains(x.Id) && !db.Recurrences.Any(r => r.JobId == x.Id))
                    .Select(x => x.Id)
                    .ToArrayAsync(stoppingToken);
                if (batch.Length > 0)
                {
                    // The audit has no foreign key to its job, so it is deleted here or not at all.
                    await db.JobsAudit
                        .Where(a => batch.Contains(a.JobId))
                        .ExecuteDeleteAsync(stoppingToken);
                    await db.Jobs
                        .Where(x => batch.Contains(x.Id))
                        .ExecuteDeleteAsync(stoppingToken);
                }
                await transaction.CommitAsync(stoppingToken);
            }

            if (ids.Length < DeleteBatchSize) return;
        }
    }

    public async Task<Recurrence?> FindRecurrenceAsync(RecurrenceId id, CancellationToken stoppingToken)
    {
        var dbRecurrence = await db.Recurrences
            .Include(x => x.Job)
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Key == id.Value, stoppingToken);
        
        return dbRecurrence == null ? null : ToRecurrence(dbRecurrence);
    }

    public Task<Recurrence> CreateRecurrenceWithoutTransactionAsync(Recurrence recurrence, CancellationToken stoppingToken) =>
        UntrackedAsync(() => CreateRecurrenceAsync(recurrence, stoppingToken));

    private async Task<Recurrence> CreateRecurrenceAsync(Recurrence recurrence, CancellationToken stoppingToken)
    {
        var dbRecurrence = new DbRecurrence
        {
            Key = recurrence.Id.Value,
            Version = recurrence.Version,
            Expression = recurrence.Rule,
            Type = recurrence.Data.Type,
            Data = recurrence.Data.Data,
            Options = recurrence.Options,
            JobId = recurrence.CurrentJob?.Id != null ? ParseId(recurrence.CurrentJob.Id) : null
        };

        db.Recurrences.Add(dbRecurrence);
        await db.SaveChangesAsync(stoppingToken);
        var result = await FindRecurrenceAsync(recurrence.Id, stoppingToken) ?? throw new InvalidOperationException("Recurrence not found after create");
        return result;
    }

    public Task<Recurrence> UpdateRecurrenceWithoutTransactionAsync(Recurrence recurrence, CancellationToken stoppingToken) =>
        UntrackedAsync(() => UpdateRecurrenceAsync(recurrence, stoppingToken));

    private async Task<Recurrence> UpdateRecurrenceAsync(Recurrence recurrence, CancellationToken stoppingToken)
    {
        var dbRecurrence = await db.Recurrences
            .FirstAsync(x => x.Key == recurrence.Id.Value, stoppingToken);
        
        if(dbRecurrence.Version != recurrence.Version)
        {
            throw new DbUpdateConcurrencyException("The recurrence has a newer version");
        }

        dbRecurrence.Version = recurrence.Version + 1;
        dbRecurrence.ModifiedAt = DateTime.UtcNow;
        dbRecurrence.JobId = recurrence.CurrentJob?.Id != null ? ParseId(recurrence.CurrentJob.Id) : null;
        dbRecurrence.Data = recurrence.Data.Data;
        dbRecurrence.Options = recurrence.Options;
        dbRecurrence.Type = recurrence.Data.Type;
        dbRecurrence.Expression = recurrence.Rule;

        await db.SaveChangesAsync(stoppingToken);
        var result = await FindRecurrenceAsync(recurrence.Id, stoppingToken) ?? throw new InvalidOperationException("Recurrence not found after update");
        return result;
    }

    public async Task<PagedResult<Recurrence>> GetRecurrencesAsync(Pagination pagination, CancellationToken stoppingToken)
    {
        var query = db.Recurrences
            .Include(x => x.Job)
            .AsNoTracking()
            .OrderBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .Select(r => ToRecurrence(r));

        var count = await query.CountAsync(stoppingToken);
        if (pagination.Offset >= count) return new PagedResult<Recurrence>([], count);
        var items = await query
            .Skip((int)pagination.Offset)
            .Take(pagination.PageSize)
            .ToArrayAsync(stoppingToken);

        return new PagedResult<Recurrence>(items, count);
    }

    public bool IsConcurrencyException(Exception ex)
    {
        return ex is DbUpdateConcurrencyException;
    }

    public async Task<ITransaction> BeginTransactionAsync(CancellationToken stoppingToken)
    {
        var dbTransaction = await db.Database.BeginTransactionAsync(stoppingToken);
        return new Transaction(dbTransaction);
    }

    // Nothing stays tracked after a write. A failed save leaves its entities tracked, and the next SaveChanges of the
    // scope would try them again. A saved entity is not safe either: when its transaction is rolled back or its commit
    // fails, the tracked copy keeps a version the database never got, and every later update of it in this scope would
    // fail as a concurrency conflict. Tracked entities would also hide newer versions from the queries that follow.
    private async Task<T> UntrackedAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return await action();
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private static KeyNotFoundException JobNotFound(JobId id) => new($"Job {id.Value} does not exist.");

    private static KeyNotFoundException RunnerNotFound(RunnerId id) => new($"Runner {id.Value} does not exist.");

    private static long ParseId(JobId jobId) => long.Parse(jobId.Value);
    
    private static long ParseId(RunnerId runnerId) => long.Parse(runnerId.Value);

    private static DbJobAudit ToDbJobAudit(JobAuditRecord auditRecord, long jobId)
    {
        return new DbJobAudit
        {
            JobId = jobId,
            Time = auditRecord.Time.UtcDateTime,
            Type = auditRecord.Type,
            Details = auditRecord.Details
        };
    }

    private IQueryable<DbJob> ApplyFilter(IQueryable<DbJob> query, JobsFilter filter)
    {
        if (filter.MinRetriesCount.HasValue)
        {
            query = query.Where(x => x.RetriesCount >= filter.MinRetriesCount.Value);
        }
        
        if (filter.Statuses != null && filter.Statuses.Count > 0)
        {
            query = query.Where(x => filter.Statuses.Contains(x.Status));
        }

        if (filter.MaxScheduledAt.HasValue)
        {
            query = query.Where(x => x.ScheduledAt <= filter.MaxScheduledAt.Value.UtcDateTime);
        }
        
        if (filter.ScheduledAfter.HasValue)
        {
            query = query.Where(x => x.ScheduledAt > filter.ScheduledAfter.Value.UtcDateTime);
        }

        if (filter.MaxModifiedAt.HasValue)
        {
            query = query.Where(x => x.ModifiedAt <= filter.MaxModifiedAt.Value.UtcDateTime);
        }

        if (filter.SuitableForRunnerId.HasValue)
        {
            // An expired runner claims nothing: its jobs may be failed and given to others at any moment.
            var runnerId = ParseId(filter.SuitableForRunnerId.Value);
            var jobTypes = db.RunnerJobTypes
                .Where(wt => wt.RunnerId == runnerId && db.Runners.Any(r => r.Id == runnerId && r.ExpiresAt > DateTime.UtcNow))
                .Select(wt => wt.JobType);
            
            query = query.Where(x => jobTypes.Contains(x.Type));
        }
        
        if (filter.AssignedRunnerId.HasValue)
        {
            query = query.Where(x => x.RunnerId == ParseId(filter.AssignedRunnerId.Value));
        }
        
        if (filter.RecurrenceId.HasValue)
        {
            query = query.Where(x => x.Recurrence != null && x.Recurrence.Key == filter.RecurrenceId.Value.Value);
        }

        if (filter.ExcludedIds != null && filter.ExcludedIds.Count > 0)
        {
            var excluded = filter.ExcludedIds.Select(x => long.TryParse(x.Value, out var id) ? id : (long?)null).OfType<long>().ToArray();
            query = query.Where(x => !excluded.Contains(x.Id));
        }

        return query;
    }
    
        private static IQueryable<DbJob> ApplySorting(IQueryable<DbJob> query, IReadOnlyCollection<JobsSorting> sorting)
    {
        IOrderedQueryable<DbJob>? orderedResult = null;
        foreach (var s in sorting)
        {
            if (s.Ascending)
            {
                orderedResult = s.Field switch
                {
                    JobSortingField.ModifiedAt => orderedResult == null ? query.OrderBy(x => x.ModifiedAt) : orderedResult.ThenBy(x => x.ModifiedAt),
                    JobSortingField.ScheduledAt => orderedResult == null ? query.OrderBy(x => x.ScheduledAt) : orderedResult.ThenBy(x => x.ScheduledAt),
                    JobSortingField.Priority => orderedResult == null ? query.OrderBy(x => x.Priority) : orderedResult.ThenBy(x => x.Priority),
                    JobSortingField.Status => orderedResult == null ? query.OrderBy(x => x.Status) : orderedResult.ThenBy(x => x.Status),
                    _ => throw new ArgumentOutOfRangeException(nameof(s.Field), $"Unsupported sorting field: {s.Field}")
                };
            }
            else
            {
                orderedResult = s.Field switch
                {
                    JobSortingField.ModifiedAt => orderedResult == null ? query.OrderByDescending(x => x.ModifiedAt) : orderedResult.ThenByDescending(x => x.ModifiedAt),
                    JobSortingField.ScheduledAt => orderedResult == null ? query.OrderByDescending(x => x.ScheduledAt) : orderedResult.ThenByDescending(x => x.ScheduledAt),
                    JobSortingField.Priority => orderedResult == null ? query.OrderByDescending(x => x.Priority) : orderedResult.ThenByDescending(x => x.Priority),
                    JobSortingField.Status => orderedResult == null ? query.OrderByDescending(x => x.Status) : orderedResult.ThenByDescending(x => x.Status),
                    _ => throw new ArgumentOutOfRangeException(nameof(s.Field), $"Unsupported sorting field: {s.Field}")
                };
            }
        }

        // The id last, so jobs with equal values keep their order from page to page.
        return orderedResult?.ThenBy(x => x.Id) ?? query.OrderBy(x => x.Id);
    }

    private static JobId ToJobId(long id)
    {
        var jobId = new JobId(id.ToString());
        return jobId;
    }
    
    private static RecurrenceId ToRecurrenceId(string id)
    {
        var recurrenceId = new RecurrenceId(id);
        return recurrenceId;
    }
    
    private static RunnerId? ToRunnerId(long? id)
    {
        if (id == null)
        {
            return null;
        }
        
        var runnerId = new RunnerId(id.Value.ToString());
        return runnerId;
    }

    private static Recurrence ToRecurrence(DbRecurrence dbRecurrence)
    {
        return new Recurrence(
            ToRecurrenceId(dbRecurrence.Key),
            dbRecurrence.Version,
            dbRecurrence.Expression,
            new JobData(dbRecurrence.Type, dbRecurrence.Data),
            dbRecurrence.Options,
            dbRecurrence.Job == null ? null : ToJob(dbRecurrence.Job)
        );
    }
    
    private static Job ToJob(DbJob dbJob)
    {
        var jobId = ToJobId(dbJob.Id);
        var data = new JobData(dbJob.Type, dbJob.Data);
        var metadata = new JobOptions(dbJob.Priority, dbJob.Options.RetryDelays, dbJob.Options.Timeout);
        var recurrenceId = dbJob.Recurrence != null ? ToRecurrenceId(dbJob.Recurrence.Key) : (RecurrenceId?)null;
        return new Job(jobId, dbJob.Version, data, metadata, recurrenceId, dbJob.Status, ToRunnerId(dbJob.RunnerId), dbJob.ModifiedAt, dbJob.ScheduledAt, dbJob.RetriesCount);
    }

    private static RunnerInfo ToRunnerInfo(DbRunner dbRunner)
    {
        return new RunnerInfo(ToRunnerId(dbRunner.Id)!.Value, dbRunner.Name);
    }
}