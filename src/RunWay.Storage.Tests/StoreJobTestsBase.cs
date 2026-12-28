using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Jobs.Audit;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kododo.RunWay.Storage.Tests;

public abstract class StoreJobTestsBase<TFixture> : StoreTestBase<TFixture>
    where TFixture : class, IStorageTestFixture
{
    private RunnerInfo _sampleRunner = null!;

    protected StoreJobTestsBase(TFixture fixture) : base(fixture) { }

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _sampleRunner = await RegisterRunnerAsync("test-runner");
    }

    [Fact]
    public async Task GetCountByTypeAsync_CountsByTypeWithFirstAndLastTime()
    {
        var now = DateTimeOffset.UtcNow;
        await Store.CreateAsync(Job.CreateNew(new JobData("TypeA", "{}"), JobOptions.Default, now.AddMinutes(-1)), CancellationToken.None);
        await Store.CreateAsync(Job.CreateNew(new JobData("TypeA", "{}"), JobOptions.Default, now.AddMinutes(10)), CancellationToken.None);
        await Store.CreateAsync(Job.CreateNew(new JobData("TypeB", "{}"), JobOptions.Default, now.AddMinutes(5)), CancellationToken.None);

        var all = await Store.GetCountByTypeAsync(new JobsFilter { Statuses = [JobStatus.Scheduled] }, CancellationToken.None);
        var due = await Store.GetCountByTypeAsync(new JobsFilter { Statuses = [JobStatus.Scheduled], MaxScheduledAt = now }, CancellationToken.None);

        var a = Assert.Single(all, x => x.Type == "TypeA");
        Assert.Equal(2, a.Count);
        Assert.Equal(now.AddMinutes(-1), a.FirstScheduledAt, TimeSpan.FromSeconds(1));
        Assert.Equal(now.AddMinutes(10), a.LastScheduledAt, TimeSpan.FromSeconds(1));
        Assert.Equal(1, Assert.Single(all, x => x.Type == "TypeB").Count);
        Assert.Equal(1, Assert.Single(due).Count);
        Assert.Equal("TypeA", Assert.Single(due).Type);
    }

    [Fact]
    public async Task GetCountsByPeriodAsync_CountsJobsInEachPeriod()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var minutes in new[] { -1, 2, 3, 7, 20 })
            await Store.CreateAsync(NewJob(scheduledAt: now.AddMinutes(minutes)), CancellationToken.None);

        var counts = await Store.GetCountsByPeriodAsync(
            new JobsFilter { Statuses = [JobStatus.Scheduled] },
            [now, now.AddMinutes(5), now.AddMinutes(10), now.AddMinutes(15)],
            CancellationToken.None);

        Assert.Equal([2, 1, 0], counts);
    }

    [Fact]
    public async Task GetCountsByPeriodAsync_CountsManyPeriods()
    {
        var now = DateTimeOffset.UtcNow;
        var bounds = Enumerable.Range(0, 13).Select(i => now.AddMinutes(5 * i)).ToArray();
        foreach (var minutes in new[] { 1, 5, 6, 41, 42, 56, 60, 61 })
            await Store.CreateAsync(NewJob(scheduledAt: now.AddMinutes(minutes)), CancellationToken.None);

        var counts = await Store.GetCountsByPeriodAsync(
            new JobsFilter { Statuses = [JobStatus.Scheduled] },
            bounds,
            CancellationToken.None);

        Assert.Equal([2, 1, 0, 0, 0, 0, 0, 0, 2, 0, 0, 2], counts);
    }

    [Fact]
    public async Task ScheduledAfter_LeavesOutJobsAtOrBeforeTheTime()
    {
        var now = DateTimeOffset.UtcNow;
        await Store.CreateAsync(NewJob(scheduledAt: now.AddMinutes(-1)), CancellationToken.None);
        await Store.CreateAsync(NewJob(scheduledAt: now.AddMinutes(1)), CancellationToken.None);

        Assert.Equal(1, await Store.GetCountAsync(new JobsFilter { ScheduledAfter = now }, CancellationToken.None));
    }

    [Fact]
    public async Task GetLastErrorsAsync_ReturnsTheLatestFailureOfEachJob()
    {
        var failed = await Store.CreateAsync(NewJob(retryDelays: [0]), CancellationToken.None);
        failed.Started(_sampleRunner);
        failed = await Store.UpdateAsync(failed, CancellationToken.None);
        failed.Failed("first");
        failed = await Store.UpdateAsync(failed, CancellationToken.None);
        await Task.Delay(10);
        failed.Started(_sampleRunner);
        failed = await Store.UpdateAsync(failed, CancellationToken.None);
        failed.Failed("second");
        failed = await Store.UpdateAsync(failed, CancellationToken.None);
        var waiting = await Store.CreateAsync(NewJob(), CancellationToken.None);

        var errors = await Store.GetLastErrorsAsync([failed.Id, waiting.Id], CancellationToken.None);

        Assert.Equal("second", Assert.Single(errors).Value);
    }

    [Fact]
    public async Task GetDetailsAsync_UnknownJob_ThrowsKeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Store.GetDetailsAsync(new JobId("999999"), CancellationToken.None));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Store.GetDetailsAsync(new JobId("abc"), CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_ReturnsNonEmptyJobId()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        Assert.False(string.IsNullOrEmpty(job.Id.Value));
    }

    [Fact]
    public async Task CreateAsync_PersistedJobCanBeFound()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        var found = await Store.FindAsync(job.Id, CancellationToken.None);

        Assert.NotNull(found);
        Assert.Equal(job.Id, found.Id);
    }

    [Fact]
    public async Task CreateAsync_CreatesAuditRecords()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        var details = await Store.GetDetailsAsync(job.Id, CancellationToken.None);

        Assert.Contains(details.Audit, a => a.Type == JobAuditRecordType.Created);
        Assert.Contains(details.Audit, a => a.Type == JobAuditRecordType.Scheduled);
    }

    [Fact]
    public async Task CreateAsync_PersistsJobData()
    {
        var data = new JobData("MyJobType", """{"key":"value"}""");
        var job = await Store.CreateAsync(
            Job.CreateNew(data, JobOptions.Default, DateTimeOffset.UtcNow),
            CancellationToken.None);

        var found = await Store.FindAsync(job.Id, CancellationToken.None);

        Assert.Equal("MyJobType", found!.Data.Type);
    }

    [Fact]
    public async Task FindAsync_WhenJobDoesNotExist_ReturnsNull()
    {
        var result = await Store.FindAsync(new JobId("999999"), CancellationToken.None);
        Assert.Null(result);
    }

    [Fact]
    public async Task UpdateAsync_ChangesJobStatus()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);

        job.Started(_sampleRunner);
        await Store.UpdateAsync(job, CancellationToken.None);

        var updated = await Store.FindAsync(job.Id, CancellationToken.None);
        Assert.Equal(JobStatus.Running, updated!.Status);
    }

    [Fact]
    public async Task UpdateAsync_SavesAuditRecords()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);

        job.Started(_sampleRunner);
        await Store.UpdateAsync(job, CancellationToken.None);

        var details = await Store.GetDetailsAsync(job.Id, CancellationToken.None);
        Assert.Contains(details.Audit, a => a.Type == JobAuditRecordType.Started);
    }

    [Fact]
    public async Task UpdateAsync_Reconfigured_PersistsDataOptionsAndTime()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        var at = new DateTimeOffset(2030, 1, 1, 5, 0, 0, TimeSpan.Zero);

        job.Reconfigure(new JobData("NewType", "{\"kind\":\"weekly\"}"), new JobOptions(5, [30, 90], TimeSpan.FromMinutes(2)), at);
        await Store.UpdateAsync(job, CancellationToken.None);

        var updated = (await Store.FindAsync(job.Id, CancellationToken.None))!;
        Assert.Equal(new JobData("NewType", "{\"kind\":\"weekly\"}"), updated.Data);
        Assert.Equal(new JobOptions(5, [30, 90], TimeSpan.FromMinutes(2)), updated.Options);
        Assert.Equal(at, updated.ScheduledAt);
        Assert.Equal(JobStatus.Scheduled, updated.Status);
    }

    [Fact]
    public async Task UpdateAsync_Started_Succeeded_StatusIsSucceeded()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);

        job.Started(_sampleRunner);
        await Store.UpdateAsync(job, CancellationToken.None);

        var running = (await Store.FindAsync(job.Id, CancellationToken.None))!;
        running.Succeeded();
        await Store.UpdateAsync(running, CancellationToken.None);

        var result = await Store.FindAsync(job.Id, CancellationToken.None);
        Assert.Equal(JobStatus.Succeeded, result!.Status);
    }

    [Fact]
    public async Task GetManyAsync_ReturnsPaginatedResults()
    {
        for (var i = 0; i < 5; i++)
            await Store.CreateAsync(NewJob(), CancellationToken.None);

        var result = await Store.GetManyAsync(
            new JobsQuery { Pagination = new Pagination(1, 3) },
            CancellationToken.None);

        Assert.Equal(3, result.Items.Count);
        Assert.Equal(5, result.TotalItems);
    }

    [Fact]
    public async Task GetManyAsync_HugePageReturnsEmptyWithTotal()
    {
        await Store.CreateAsync(NewJob(), CancellationToken.None);
        var result = await Store.GetManyAsync(
            new JobsQuery { Pagination = new Pagination(1073741825, 4) }, CancellationToken.None);
        Assert.Empty(result.Items);
        Assert.Equal(1, result.TotalItems);
    }

    [Fact]
    public async Task GetManyAsync_SecondPage_ReturnsRemainingItems()
    {
        for (var i = 0; i < 5; i++)
            await Store.CreateAsync(NewJob(), CancellationToken.None);

        var result = await Store.GetManyAsync(
            new JobsQuery { Pagination = new Pagination(2, 3) },
            CancellationToken.None);

        Assert.Equal(2, result.Items.Count);
    }

    [Fact]
    public async Task GetManyAsync_FiltersByStatus()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        job.Started(_sampleRunner);
        await Store.UpdateAsync(job, CancellationToken.None);

        await Store.CreateAsync(NewJob(), CancellationToken.None);

        var result = await Store.GetManyAsync(new JobsQuery
        {
            Pagination = new Pagination(1),
            Filter = new JobsFilter { Statuses = [JobStatus.Running] }
        }, CancellationToken.None);

        Assert.Single(result.Items);
        Assert.Equal(JobStatus.Running, result.Items.Single().Status);
    }

    [Fact]
    public async Task GetManyAsync_FiltersByMaxScheduledAt_ExcludesFuture()
    {
        await Store.CreateAsync(NewJob(scheduledAt: DateTimeOffset.UtcNow.AddHours(-1)), CancellationToken.None);
        await Store.CreateAsync(NewJob(scheduledAt: DateTimeOffset.UtcNow.AddHours(+1)), CancellationToken.None);

        var result = await Store.GetManyAsync(new JobsQuery
        {
            Pagination = new Pagination(1),
            Filter = new JobsFilter { MaxScheduledAt = DateTimeOffset.UtcNow }
        }, CancellationToken.None);

        Assert.Single(result.Items);
    }

    [Fact]
    public async Task GetCountAsync_ReturnsCorrectCount()
    {
        await Store.CreateAsync(NewJob(), CancellationToken.None);
        await Store.CreateAsync(NewJob(), CancellationToken.None);

        var count = await Store.GetCountAsync(new JobsFilter(), CancellationToken.None);
        Assert.Equal(2, count);
    }

    [Fact]
    public async Task GetCountAsync_FiltersByStatus()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        job.Started(_sampleRunner);
        await Store.UpdateAsync(job, CancellationToken.None);

        await Store.CreateAsync(NewJob(), CancellationToken.None);

        var count = await Store.GetCountAsync(
            new JobsFilter { Statuses = [JobStatus.Scheduled] },
            CancellationToken.None);

        Assert.Equal(1, count);
    }

    [Fact]
    public async Task GetDetailsAsync_ReturnsJobWithFullAuditTrail()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        job.Started(_sampleRunner);
        await Store.UpdateAsync(job, CancellationToken.None);

        var details = await Store.GetDetailsAsync(job.Id, CancellationToken.None);

        Assert.Equal(job.Id, details.Id);
        Assert.Contains(details.Audit, a => a.Type == JobAuditRecordType.Created);
        Assert.Contains(details.Audit, a => a.Type == JobAuditRecordType.Scheduled);
        Assert.Contains(details.Audit, a => a.Type == JobAuditRecordType.Started);
    }

    [Fact]
    public async Task GetOneOrDefaultAsync_ReturnsJobMatchingFilter()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);

        var result = await Store.GetOneOrDefaultAsync(new JobQuery
        {
            Filter = new JobsFilter { Statuses = [JobStatus.Scheduled] }
        }, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(job.Id, result.Id);
    }

    [Fact]
    public async Task GetOneOrDefaultAsync_WhenNoMatch_ReturnsNull()
    {
        var result = await Store.GetOneOrDefaultAsync(new JobQuery
        {
            Filter = new JobsFilter { Statuses = [JobStatus.Failed] }
        }, CancellationToken.None);

        Assert.Null(result);
    }

    [Fact]
    public async Task Failed_WithRetries_ReschedulesJobInStore()
    {
        var job = await Store.CreateAsync(NewJob(retryDelays: [30]), CancellationToken.None);
        job.Started(_sampleRunner);
        await Store.UpdateAsync(job, CancellationToken.None);

        var running = (await Store.FindAsync(job.Id, CancellationToken.None))!;
        running.Failed("transient error");
        await Store.UpdateAsync(running, CancellationToken.None);

        var result = await Store.FindAsync(job.Id, CancellationToken.None);
        Assert.Equal(JobStatus.Scheduled, result!.Status);
        Assert.Equal(1, result.RetriesCount);
    }

    [Fact]
    public async Task DataPersistedAcrossStoreInstances()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);

        await using var freshScope = ServiceProvider.CreateAsyncScope();
        var freshStore = freshScope.ServiceProvider.GetRequiredService<IStore>();
        var result = await freshStore.FindAsync(job.Id, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(job.Id, result.Id);
    }

    private async Task<Job> FailedJobAsync()
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        job.Started(_sampleRunner);
        job = await Store.UpdateAsync(job, CancellationToken.None);
        job.Failed("error");
        return await Store.UpdateAsync(job, CancellationToken.None);
    }

    [Fact]
    public async Task DeleteAsync_DeletesTheAuditOfTheDeletedJobs()
    {
        var deleted = await FailedJobAsync();
        var kept = await Store.CreateAsync(NewJob(), CancellationToken.None);

        await Store.DeleteAsync(new JobsFilter { Statuses = [JobStatus.Failed] }, CancellationToken.None);

        Assert.Null(await Store.FindAsync(deleted.Id, CancellationToken.None));
        Assert.Empty(await Store.GetLastErrorsAsync([deleted.Id], CancellationToken.None));
        Assert.NotEmpty((await Store.GetDetailsAsync(kept.Id, CancellationToken.None)).Audit);
    }

    [Fact]
    public async Task DeleteAsync_JobARecurrencePointsAt_IsKeptAndTheOthersDeleted()
    {
        var current = await FailedJobAsync();
        var other = await FailedJobAsync();
        await Store.CreateRecurrenceWithoutTransactionAsync(
            new Recurrence(new RecurrenceId("recurrence"), 1, "0 * * * *", current.Data, current.Options, current), CancellationToken.None);

        await Store.DeleteAsync(new JobsFilter { Statuses = [JobStatus.Failed] }, CancellationToken.None);

        Assert.NotNull(await Store.FindAsync(current.Id, CancellationToken.None));
        Assert.NotEmpty(await Store.GetLastErrorsAsync([current.Id], CancellationToken.None));
        Assert.Null(await Store.FindAsync(other.Id, CancellationToken.None));
    }

    [Fact]
    public async Task UpdateAsync_AfterAnUpdateWasRolledBack_Succeeds()
    {
        var created = await Store.CreateAsync(NewJob(), CancellationToken.None);
        await using (var transaction = await Store.BeginTransactionAsync(CancellationToken.None))
        {
            var first = (await Store.FindAsync(created.Id, CancellationToken.None))!;
            first.Started(_sampleRunner);
            await Store.UpdateWithoutTransactionAsync(first, CancellationToken.None);
            // Not committed, like a commit that failed.
        }

        var again = (await Store.FindAsync(created.Id, CancellationToken.None))!;
        again.Started(_sampleRunner);
        var saved = await Store.UpdateAsync(again, CancellationToken.None);

        Assert.Equal(JobStatus.Running, saved.Status);
    }

    [Fact]
    public async Task DeleteAsync_MoreJobsThanOneBatch_DeletesThemAllWithTheirAudit()
    {
        var jobs = new List<Job>();
        for (var i = 0; i < 1001; i++) jobs.Add(await FailedJobAsync());
        var kept = await Store.CreateAsync(NewJob(), CancellationToken.None);

        await Store.DeleteAsync(new JobsFilter { Statuses = [JobStatus.Failed] }, CancellationToken.None);

        Assert.Equal(0, await Store.GetCountAsync(new JobsFilter { Statuses = [JobStatus.Failed] }, CancellationToken.None));
        Assert.Empty(await Store.GetLastErrorsAsync([jobs[0].Id, jobs[^1].Id], CancellationToken.None));
        Assert.NotNull(await Store.FindAsync(kept.Id, CancellationToken.None));
    }

    [Fact]
    public async Task DeleteAsync_ByModificationTime_DeletesOnlyTheOlderJobs()
    {
        var job = await FailedJobAsync();

        await Store.DeleteAsync(new JobsFilter { Statuses = [JobStatus.Failed], MaxModifiedAt = DateTimeOffset.UtcNow.AddHours(-1) }, CancellationToken.None);
        Assert.NotNull(await Store.FindAsync(job.Id, CancellationToken.None));

        await Store.DeleteAsync(new JobsFilter { Statuses = [JobStatus.Failed], MaxModifiedAt = DateTimeOffset.UtcNow.AddMinutes(1) }, CancellationToken.None);
        Assert.Null(await Store.FindAsync(job.Id, CancellationToken.None));
    }

    [Fact]
    public async Task GetOneOrDefaultAsync_SuitableForAnExpiredRunner_FindsNothing()
    {
        var runnerId = await Store.RegisterRunnerAsync("short-lived", ["TestJob"], TimeSpan.FromSeconds(1), CancellationToken.None);
        await Store.CreateAsync(NewJob(), CancellationToken.None);
        var query = ScheduledJobsQuery();
        query.Filter!.SuitableForRunnerId = runnerId;
        Assert.NotNull(await Store.GetOneOrDefaultAsync(query, CancellationToken.None));

        await Task.Delay(TimeSpan.FromSeconds(1.5));

        Assert.Null(await Store.GetOneOrDefaultAsync(query, CancellationToken.None));
    }

    [Fact]
    public async Task GetOneOrDefaultAsync_ExcludedIds_LeavesThemOut()
    {
        var first = await Store.CreateAsync(NewJob(scheduledAt: DateTimeOffset.UtcNow.AddMinutes(-2)), CancellationToken.None);
        var second = await Store.CreateAsync(NewJob(scheduledAt: DateTimeOffset.UtcNow.AddMinutes(-1)), CancellationToken.None);
        var query = ScheduledJobsQuery();
        query.Filter!.SuitableForRunnerId = _sampleRunner.Id;

        query.Filter.ExcludedIds = [first.Id];
        Assert.Equal(second.Id, (await Store.GetOneOrDefaultAsync(query, CancellationToken.None))?.Id);

        query.Filter.ExcludedIds = [first.Id, second.Id];
        Assert.Null(await Store.GetOneOrDefaultAsync(query, CancellationToken.None));
    }

    // A runner that lost the answer to the saving of a result finds its own write by the audit record of the result.
    [Fact]
    public async Task GetDetailsAsync_AuditRecordOfAResult_KeepsItsTimeAndDetails()
    {
        var job = await Store.CreateAsync(NewJob(retryDelays: [30]), CancellationToken.None);
        job.Started(_sampleRunner);
        var running = await Store.UpdateAsync(job, CancellationToken.None);
        running.Failed("handler error");
        var record = running.PendingEvents.Last();
        await Store.UpdateAsync(running, CancellationToken.None);

        var details = await Store.GetDetailsAsync(job.Id, CancellationToken.None);

        Assert.Contains(details.Audit, a => a.Type == record.Type && a.Details == record.Details
            && (a.Time - record.Time).Duration() < TimeSpan.FromMilliseconds(1));
    }
}
