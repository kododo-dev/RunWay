using System.Data;
using System.Diagnostics;
using Kododo.RunWay.Core.Handlers;
using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Jobs.Audit;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Kododo.RunWay.Runner;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Kododo.RunWay.Tests.Unit;

public class JobsRunnerTaskTests
{
    public sealed class PingJob
    {
        public int Count { get; set; }
    }

    public sealed class PingHandler : IJobHandler<PingJob>
    {
        public int Handled { get; private set; }

        public Task HandleAsync(PingJob data, CancellationToken stoppingToken)
        {
            Handled++;
            return Task.CompletedTask;
        }
    }

    public sealed class BlockingJob;

    // Waits until its token is cancelled.
    public sealed class BlockingHandler : IJobHandler<BlockingJob>
    {
        public Task HandleAsync(BlockingJob data, CancellationToken stoppingToken) => Task.Delay(Timeout.Infinite, stoppingToken);
    }

    public sealed class StuckJob;

    // Ignores its token and returns only when let go.
    public sealed class StuckHandler : IJobHandler<StuckJob>
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task HandleAsync(StuckJob data, CancellationToken stoppingToken)
        {
            Started.TrySetResult();
            await Release.Task;
            throw new InvalidOperationException("stuck handler gave up");
        }
    }

    public sealed class FailingJob;

    public sealed class FailingHandler : IJobHandler<FailingJob>
    {
        public Task HandleAsync(FailingJob data, CancellationToken stoppingToken) => throw new InvalidOperationException("handler error 42");
    }

    public sealed class ListLogger : ILogger
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];

        // A copy: the runner also logs from other threads, e.g. when the last handler of an expired runner returns.
        public IReadOnlyList<(LogLevel Level, string Message)> Entries
        {
            get { lock (_entries) return _entries.ToArray(); }
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_entries) _entries.Add((logLevel, formatter(state, exception)));
        }
    }

    public class BaseJob
    {
        public int Id { get; set; }
    }

    public sealed class DerivedJob : BaseJob
    {
        public string Extra { get; set; } = "";
    }

    public sealed class BaseHandler : IJobHandler<BaseJob>
    {
        public List<BaseJob> Handled { get; } = [];

        public Task HandleAsync(BaseJob data, CancellationToken stoppingToken)
        {
            Handled.Add(data);
            return Task.CompletedTask;
        }
    }

    private static readonly RunnerInfo Runner = new(new RunnerId("7"), "test");
    private readonly RunnerRegistration _registration = new("test", ["x"], TimeSpan.FromMinutes(2));
    private readonly BaseHandler _baseHandler = new();

    private readonly IStore _store = Substitute.For<IStore>();
    private readonly PingHandler _handler = new();
    private readonly BlockingHandler _blocking = new();
    private readonly StuckHandler _stuck = new();
    private readonly ServiceProvider _services;
    private readonly List<Job> _saved = [];

    public JobsRunnerTaskTests()
    {
        _services = new ServiceCollection()
            .AddSingleton(new RunWayOptions())
            .AddSingleton<IJobHandler<PingJob>>(_handler)
            .AddSingleton<IJobHandler<BlockingJob>>(_blocking)
            .AddSingleton<IJobHandler<StuckJob>>(_stuck)
            .AddSingleton<IJobHandler<FailingJob>>(new FailingHandler())
            .AddSingleton<IJobHandler<BaseJob>>(_baseHandler)
            .AddSingleton(_store)
            .BuildServiceProvider();
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(Runner.Id, new RunnerId("8"));
        _registration.RegisterAsync(_store, CancellationToken.None).GetAwaiter().GetResult();
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => { _saved.Add(c.Arg<Job>()); return c.Arg<Job>(); });
    }

    private Task RunOnceAsync(Job? job, CancellationToken stoppingToken = default)
    {
        _store.GetOneOrDefaultAsync(Arg.Any<JobQuery>(), Arg.Any<CancellationToken>()).Returns(job);
        var task = new JobsRunnerTask(new SemaphoreSlim(1, 1), TimeSpan.Zero, _registration, _services, NullLogger.Instance);
        return task.ExecuteAsync(_services.CreateAsyncScope(), _store, stoppingToken);
    }

    private static Job Waiting(string data, int retries = 0, RecurrenceId? recurrenceId = null) =>
        new(new JobId("1"), 1, new JobData(typeof(PingJob).FullName!, data), new JobOptions(0, [10], TimeSpan.FromMinutes(1)),
            recurrenceId, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, retries);

    private static Job Blocking(TimeSpan timeout, IReadOnlyList<int>? retryDelays = null) =>
        new(new JobId("1"), 1, new JobData(typeof(BlockingJob).FullName!, "{}"), new JobOptions(0, retryDelays ?? [10], timeout),
            null, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0);

    [Fact]
    public async Task Execute_ValidJob_ClaimsItThenSucceeds()
    {
        await RunOnceAsync(Waiting("""{"Count":1}"""));

        Assert.Equal(1, _handler.Handled);
        Assert.Equal(2, _saved.Count);
        Assert.Equal(JobStatus.Succeeded, _saved[^1].Status);
    }

    [Fact]
    public async Task Execute_DataThatCannotBeRead_FailsTheTryWithTheReason()
    {
        await RunOnceAsync(Waiting("not json"));

        Assert.Equal(0, _handler.Handled);
        var job = Assert.Single(_saved.Distinct());
        Assert.Equal(JobStatus.Scheduled, job.Status);
        Assert.Equal(1, job.RetriesCount);
        var failure = Assert.Single(job.PendingEvents, e => e.Type == JobAuditRecordType.Failed);
        Assert.StartsWith($"The job's data could not be read as {typeof(PingJob).FullName}", failure.Details);
    }

    [Fact]
    public async Task Execute_JobClaimedByAnotherRunner_DoesNotRunIt()
    {
        _store.IsConcurrencyException(Arg.Any<Exception>()).Returns(true);
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>()).Returns<Job>(_ => throw new InvalidOperationException("newer version"));

        await RunOnceAsync(Waiting("""{"Count":1}"""));

        Assert.Equal(0, _handler.Handled);
    }

    [Fact]
    public async Task Execute_ResultNotSavedAtFirst_IsSavedAgain()
    {
        var calls = 0;
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => ++calls == 2 ? throw new TimeoutException("database error") : c.Arg<Job>());

        await RunOnceAsync(Waiting("""{"Count":1}"""));

        Assert.Equal(3, calls);
        Assert.Equal(1, _handler.Handled);
    }

    [Fact]
    public async Task Execute_RunnerShutsDown_ReleasesTheJobWithoutUsingATry()
    {
        using var shutdown = new CancellationTokenSource();
        // The runner stops once the job is claimed, before its handler returns.
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => { _saved.Add(c.Arg<Job>()); if (_saved.Count == 1) shutdown.Cancel(); return c.Arg<Job>(); });

        await RunOnceAsync(Blocking(TimeSpan.FromMinutes(1), retryDelays: []), shutdown.Token);

        var job = _saved[^1];
        Assert.Equal(JobStatus.Scheduled, job.Status);
        Assert.Null(job.RunnerId);
        Assert.Equal(0, job.RetriesCount);
        Assert.DoesNotContain(job.PendingEvents, e => e.Type == JobAuditRecordType.Failed);
    }

    [Fact]
    public async Task Execute_JobTimesOut_FailsTheTry()
    {
        await RunOnceAsync(Blocking(TimeSpan.FromMilliseconds(50)));

        var job = _saved[^1];
        Assert.Equal(1, job.RetriesCount);
        var failure = Assert.Single(job.PendingEvents, e => e.Type == JobAuditRecordType.Failed);
        Assert.StartsWith("Job timed out after", failure.Details);
    }

    [Theory]
    [MemberData(nameof(TimeoutsWithoutLimit))]
    public async Task Execute_TimeoutOutOfRange_RunsWithoutLimit(TimeSpan timeout)
    {
        Assert.False(JobsRunnerTask.HasLimit(timeout));

        await RunOnceAsync(new Job(new JobId("1"), 1, new JobData(typeof(PingJob).FullName!, "{}"), new JobOptions(0, [10], timeout),
            null, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0));

        Assert.Equal(1, _handler.Handled);
        Assert.Equal(JobStatus.Succeeded, _saved[^1].Status);
    }

    public static TheoryData<TimeSpan> TimeoutsWithoutLimit() =>
        [TimeSpan.MaxValue, TimeSpan.FromDays(50), Timeout.InfiniteTimeSpan, TimeSpan.Zero, TimeSpan.FromSeconds(-5)];

    [Fact]
    public async Task Execute_ResultNotSaved_IsSavedAgainInANewScope()
    {
        var scopes = new List<IStore>();
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => c.Arg<Job>().Status == JobStatus.Succeeded && scopes.Count == 0
                ? throw new TimeoutException("database error")
                : c.Arg<Job>());
        var services = new ServiceCollection()
            .AddSingleton(new RunWayOptions())
            .AddSingleton<IJobHandler<PingJob>>(_handler)
            .AddScoped(_ => { scopes.Add(_store); return _store; })
            .BuildServiceProvider();
        _store.GetOneOrDefaultAsync(Arg.Any<JobQuery>(), Arg.Any<CancellationToken>()).Returns(Waiting("{}"));
        var task = new JobsRunnerTask(new SemaphoreSlim(1, 1), TimeSpan.Zero, _registration, services, NullLogger.Instance);

        await task.ExecuteAsync(_services.CreateAsyncScope(), _store, CancellationToken.None);

        Assert.Single(scopes);
        await _store.Received(3).UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_RunnerExpiresWhileTheJobRuns_ReleasesItAndRegistersAgainOnlyAfterward()
    {
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        Task? keepAlive = null;
        // The heartbeat finds the runner expired once the job is claimed, while its handler runs.
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c =>
            {
                _saved.Add(c.Arg<Job>());
                if (_saved.Count == 1) keepAlive = _registration.KeepAliveAsync(_store, NullLogger.Instance, CancellationToken.None);
                return c.Arg<Job>();
            });

        await RunOnceAsync(Blocking(TimeSpan.FromMinutes(1), retryDelays: []));
        await keepAlive!;

        var job = _saved[^1];
        Assert.Equal(JobStatus.Scheduled, job.Status);
        Assert.Equal(0, job.RetriesCount);
        Assert.DoesNotContain(job.PendingEvents, e => e.Type == JobAuditRecordType.Failed);
        Assert.Equal(new RunnerId("8"), _registration.Current.Id);
    }

    [Fact]
    public async Task Execute_WhileTheRunnerRegistersAgain_ClaimsNothing()
    {
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs<RunnerId>(_ => throw new TimeoutException("database is down"));
        await Assert.ThrowsAsync<TimeoutException>(() => _registration.KeepAliveAsync(_store, NullLogger.Instance, CancellationToken.None));

        await RunOnceAsync(Waiting("{}"));

        await _store.DidNotReceiveWithAnyArgs().GetOneOrDefaultAsync(default!, default);
        Assert.Equal(0, _handler.Handled);
    }

    [Fact]
    public async Task Execute_JobOfADerivedType_RunsWithTheHandlerOfItsBaseClass()
    {
        var data = new RunWayOptions().JobDataSerializer.Serialize<BaseJob>(new DerivedJob { Id = 4, Extra = "x" });
        Assert.Equal(typeof(DerivedJob).FullName, data.Type);

        await RunOnceAsync(new Job(new JobId("1"), 1, data, new JobOptions(0, [10], TimeSpan.FromMinutes(1)),
            null, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0));

        var handled = Assert.IsType<DerivedJob>(Assert.Single(_baseHandler.Handled));
        Assert.Equal("x", handled.Extra);
        Assert.Equal(JobStatus.Succeeded, _saved[^1].Status);
    }

    [Fact]
    public async Task Execute_ResultSavedButItsAnswerLost_StillStartsTheNextJobOfTheRecurrence()
    {
        var calls = 0;
        _store.IsConcurrencyException(Arg.Any<Exception>()).Returns(c => c.Arg<Exception>() is DBConcurrencyException);
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => ++calls switch
            {
                1 => c.Arg<Job>(),
                2 => throw new TimeoutException("connection lost after the commit"),
                _ => throw new DBConcurrencyException("newer version")
            });
        _store.FindAsync(default, default).ReturnsForAnyArgs(new Job(new JobId("1"), 2, new JobData(typeof(PingJob).FullName!, "{}"),
            new JobOptions(0, [10], TimeSpan.FromMinutes(1)), new RecurrenceId("r"), JobStatus.Succeeded, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0));
        // The audit holds the record of this very result.
        _store.GetDetailsAsync(default, default).ReturnsForAnyArgs(c => Details(_store.ReceivedCalls()
            .Where(x => x.GetMethodInfo().Name == nameof(IStore.UpdateAsync))
            .Select(x => (Job)x.GetArguments()[0]!).Last().PendingEvents.ToArray()));

        await RunOnceAsync(Waiting("{}", recurrenceId: new RecurrenceId("r")));

        Assert.Equal(3, calls);
        await _store.Received(1).FindRecurrenceAsync(new RecurrenceId("r"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_LookupOfTheSavedResultFailsAtFirst_IsTriedAgainAndStartsTheNextJobOfTheRecurrence()
    {
        var calls = 0;
        _store.IsConcurrencyException(Arg.Any<Exception>()).Returns(c => c.Arg<Exception>() is DBConcurrencyException);
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => ++calls switch
            {
                1 => c.Arg<Job>(),
                2 => throw new TimeoutException("connection lost after the commit"),
                _ => throw new DBConcurrencyException("newer version")
            });
        var finds = 0;
        _store.FindAsync(default, default).ReturnsForAnyArgs(_ => ++finds == 1
            ? throw new TimeoutException("database error")
            : new Job(new JobId("1"), 2, new JobData(typeof(PingJob).FullName!, "{}"),
                new JobOptions(0, [10], TimeSpan.FromMinutes(1)), new RecurrenceId("r"), JobStatus.Succeeded, null,
                DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0));
        _store.GetDetailsAsync(default, default).ReturnsForAnyArgs(c => Details(LastUpdate().PendingEvents.ToArray()));

        await RunOnceAsync(Waiting("{}", recurrenceId: new RecurrenceId("r")));

        Assert.Equal(3, calls);
        Assert.Equal(2, finds);
        await _store.Received(1).FindRecurrenceAsync(new RecurrenceId("r"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Execute_ResultSavedThenChangedWhileItsAnswerWasLost_IsLoggedAsSavedNotDropped()
    {
        var logger = new ListLogger();
        var calls = 0;
        _store.IsConcurrencyException(Arg.Any<Exception>()).Returns(c => c.Arg<Exception>() is DBConcurrencyException);
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => ++calls switch
            {
                1 => c.Arg<Job>(),
                2 => throw new TimeoutException("connection lost after the commit"),
                _ => throw new DBConcurrencyException("newer version")
            });
        // The result was saved, and the job was changed once more after that.
        _store.FindAsync(default, default).ReturnsForAnyArgs(new Job(new JobId("1"), 3, new JobData(typeof(PingJob).FullName!, "{}"),
            new JobOptions(0, [10], TimeSpan.FromMinutes(1)), new RecurrenceId("r"), JobStatus.Scheduled, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0));
        _store.GetDetailsAsync(default, default).ReturnsForAnyArgs(c => Details(LastUpdate().PendingEvents
            .Append(new JobAuditRecord(DateTimeOffset.UtcNow, JobAuditRecordType.Scheduled, "requeued")).ToArray()));
        _store.GetOneOrDefaultAsync(Arg.Any<JobQuery>(), Arg.Any<CancellationToken>()).Returns(Waiting("{}", recurrenceId: new RecurrenceId("r")));

        await new JobsRunnerTask(new SemaphoreSlim(1, 1), TimeSpan.Zero, _registration, _services, logger)
            .ExecuteAsync(_services.CreateAsyncScope(), _store, CancellationToken.None);

        Assert.Equal(3, calls);
        await _store.DidNotReceiveWithAnyArgs().FindRecurrenceAsync(default, default);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("was saved, but"));
        Assert.DoesNotContain(logger.Entries, e => e.Message.Contains("was dropped"));
    }

    private Job LastUpdate() => _store.ReceivedCalls()
        .Where(x => x.GetMethodInfo().Name == nameof(IStore.UpdateAsync))
        .Select(x => (Job)x.GetArguments()[0]!).Last();

    [Fact]
    public async Task Execute_ResultNotSavedWhileTheHostStops_TriesAgainWithoutWaiting()
    {
        using var shutdown = new CancellationTokenSource();
        var calls = 0;
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c =>
            {
                if (++calls == 1)
                {
                    shutdown.Cancel();
                    return c.Arg<Job>();
                }
                return calls < 4 ? throw new TimeoutException("database error") : c.Arg<Job>();
            });
        var watch = Stopwatch.StartNew();

        await RunOnceAsync(Blocking(TimeSpan.FromMinutes(1)), shutdown.Token);

        Assert.Equal(4, calls);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"Took {watch.Elapsed}.");
    }

    private static JobDetails Details(params JobAuditRecord[] audit) =>
        new(new JobId("1"), new JobData("x", "{}"), JobOptions.Default, null, JobStatus.Scheduled, null, 0,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, audit);

    private static Job Of<T>(string id, IReadOnlyList<int>? retryDelays = null) =>
        new(new JobId(id), 1, new JobData(typeof(T).FullName!, "{}"), new JobOptions(0, retryDelays ?? [10], TimeSpan.FromMinutes(1)),
            null, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0);

    // Each update must name the stored version, as in a real store.
    private Dictionary<JobId, int> UseVersions()
    {
        var versions = new Dictionary<JobId, int>();
        _store.IsConcurrencyException(Arg.Any<Exception>()).Returns(c => c.Arg<Exception>() is DBConcurrencyException);
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var job = c.Arg<Job>();
            lock (versions)
            {
                if (versions.GetValueOrDefault(job.Id, 1) != job.Version) throw new DBConcurrencyException("newer version");
                versions[job.Id] = job.Version + 1;
            }
            lock (_saved) _saved.Add(job);
            return new Job(job.Id, job.Version + 1, job.Data, job.Options, job.RecurrenceId, job.Status, job.RunnerId,
                DateTimeOffset.UtcNow, job.ScheduledAt, job.RetriesCount);
        });
        return versions;
    }

    [Fact]
    public async Task Execute_HandlerIgnoresItsTokenAfterTheRunnerExpired_OtherJobsAreStillClaimedUnderANewId()
    {
        var versions = UseVersions();
        var logger = new ListLogger();
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("10"), new RunnerId("11"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        var registration = new RunnerRegistration("test", ["x"], TimeSpan.FromMilliseconds(100));
        await registration.RegisterAsync(_store, CancellationToken.None);
        var queries = new List<JobQuery>();
        _store.GetOneOrDefaultAsync(Arg.Any<JobQuery>(), Arg.Any<CancellationToken>())
            .Returns(c => { queries.Add(c.Arg<JobQuery>()); return queries.Count == 1 ? Of<StuckJob>("1") : Of<PingJob>("2"); });

        var stuck = new JobsRunnerTask(new SemaphoreSlim(1, 1), TimeSpan.Zero, registration, _services, logger)
            .ExecuteAsync(_services.CreateAsyncScope(), _store, CancellationToken.None);
        await _stuck.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await registration.KeepAliveAsync(_store, logger, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new RunnerId("11"), registration.Current.Id);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("ignore the cancellation"));
        // Maintenance fails the job of the lost runner and it is started again.
        lock (versions) versions[new JobId("1")] = 4;

        await new JobsRunnerTask(new SemaphoreSlim(1, 1), TimeSpan.Zero, registration, _services, logger)
            .ExecuteAsync(_services.CreateAsyncScope(), _store, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(stuck.IsCompleted);
        Assert.Equal(1, _handler.Handled);
        Assert.Equal(new RunnerId("11"), _saved.First(j => j.Id == new JobId("2")).RunnerId);
        Assert.Equal(JobStatus.Succeeded, _saved.Last(j => j.Id == new JobId("2")).Status);
        // The job still run here is not claimed again by this process.
        Assert.Equal(new[] { new JobId("1") }, queries[1].Filter!.ExcludedIds!);

        _stuck.Release.SetResult();
        await stuck.WaitAsync(TimeSpan.FromSeconds(5));

        // The late result of the first try does not overwrite the later one.
        Assert.Single(_saved, j => j.Id == new JobId("1"));
        Assert.Equal(4, versions[new JobId("1")]);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("was dropped") && e.Message.Contains("stuck handler gave up"));
        await WaitUntilAsync(() => registration.OrphanedJobIds == null);
    }

    [Fact]
    public async Task Execute_ResultFailedByMaintenanceWhileItsAnswerWasLost_IsNotTakenForItsOwn()
    {
        var logger = new ListLogger();
        var calls = 0;
        _store.IsConcurrencyException(Arg.Any<Exception>()).Returns(c => c.Arg<Exception>() is DBConcurrencyException);
        _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>())
            .Returns(c => ++calls switch
            {
                1 => c.Arg<Job>(),
                2 => throw new TimeoutException("connection lost before the commit"),
                _ => throw new DBConcurrencyException("newer version")
            });
        // Meanwhile maintenance failed the job to the same state as the failure of its handler.
        _store.FindAsync(default, default).ReturnsForAnyArgs(new Job(new JobId("1"), 2, new JobData(typeof(FailingJob).FullName!, "{}"),
            new JobOptions(0, [10], TimeSpan.FromMinutes(1)), new RecurrenceId("r"), JobStatus.Scheduled, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 1));
        _store.GetDetailsAsync(default, default).ReturnsForAnyArgs(Details(
            new JobAuditRecord(DateTimeOffset.UtcNow, JobAuditRecordType.Failed, "Runner was lost while job was running.")));
        _store.GetOneOrDefaultAsync(Arg.Any<JobQuery>(), Arg.Any<CancellationToken>()).Returns(new Job(new JobId("1"), 1,
            new JobData(typeof(FailingJob).FullName!, "{}"), new JobOptions(0, [10], TimeSpan.FromMinutes(1)), new RecurrenceId("r"),
            JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0));

        await new JobsRunnerTask(new SemaphoreSlim(1, 1), TimeSpan.Zero, _registration, _services, logger)
            .ExecuteAsync(_services.CreateAsyncScope(), _store, CancellationToken.None);

        Assert.Equal(3, calls);
        await _store.DidNotReceiveWithAnyArgs().FindRecurrenceAsync(default, default);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("was dropped") && e.Message.Contains("handler error 42"));
    }

    [Fact]
    public void IsSavedResult_SameStateWithItsOwnRecord_IsTheSavedResult()
    {
        var result = Running();
        result.Failed("handler error");
        var current = Stored(result);

        Assert.True(JobsRunnerTask.IsSavedResult(current, result.PendingEvents.ToArray(), result));
        // A store keeps the time to the microsecond.
        var record = result.PendingEvents.Last();
        var rounded = record with { Time = new DateTimeOffset(record.Time.Ticks / 10 * 10, TimeSpan.Zero) };
        Assert.True(JobsRunnerTask.IsSavedResult(current, [rounded], result));
    }

    [Fact]
    public void IsSavedResult_SameStateWrittenByMaintenance_IsNotTheSavedResult()
    {
        var result = Running();
        result.Failed("handler error");
        var lost = Running();
        lost.Failed("Runner was lost while job was running.");

        Assert.Equal(result.Status, lost.Status);
        Assert.Equal(result.RetriesCount, lost.RetriesCount);
        Assert.False(JobsRunnerTask.IsSavedResult(Stored(lost), lost.PendingEvents.ToArray(), result));
    }

    private static Job Running()
    {
        var job = Of<FailingJob>("1");
        job.Started(Runner);
        return job;
    }

    private static Job Stored(Job job) =>
        new(job.Id, job.Version + 1, job.Data, job.Options, job.RecurrenceId, job.Status, job.RunnerId, DateTimeOffset.UtcNow,
            job.ScheduledAt, job.RetriesCount);

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "The condition was not met in time.");
            await Task.Delay(10);
        }
    }
}
