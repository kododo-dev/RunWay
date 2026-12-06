using Kododo.RunWay.Core.Handlers;
using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Jobs.Audit;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Serialization;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Runner;
using Kododo.RunWay.Schedule;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Kododo.RunWay.Tests.Unit;

public class JobReleaseTests
{
    private static Job Running(int retries)
    {
        var job = new Job(new JobId("1"), 1, new JobData("Type", "{}"), new JobOptions(0, [10], TimeSpan.FromMinutes(1)),
            null, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(-1), retries);
        job.Started(new RunnerInfo(new RunnerId("1"), "runner"));
        return job;
    }

    [Fact]
    public void Released_SchedulesTheJobAgainWithoutCountingATry()
    {
        var job = Running(retries: 1);

        job.Released();

        Assert.Equal(JobStatus.Scheduled, job.Status);
        Assert.Null(job.RunnerId);
        Assert.Equal(1, job.RetriesCount);
        Assert.True(job.ScheduledAt > DateTimeOffset.UtcNow.AddMinutes(-1));
        Assert.Equal(JobAuditRecordType.Scheduled, job.PendingEvents.Last().Type);
    }

    [Fact]
    public void Released_JobNotRunning_Throws()
    {
        var job = Job.CreateNew(new JobData("Type", "{}"), JobOptions.Default, DateTimeOffset.UtcNow);
        Assert.Throws<InvalidOperationException>(job.Released);
    }
}

public class RunnerRegistrationTests
{
    private readonly IStore _store = Substitute.For<IStore>();
    private readonly RunnerRegistration _registration = new("runner", ["A", "B"], TimeSpan.FromMinutes(2));

    [Fact]
    public async Task KeepAlive_RunnerStillRegistered_KeepsItsId()
    {
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("1"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(true);
        await _registration.RegisterAsync(_store, CancellationToken.None);

        await _registration.KeepAliveAsync(_store, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(new RunnerId("1"), _registration.Current.Id);
        await _store.Received(1).RegisterRunnerAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepAlive_RunnerRemovedAsLost_RegistersItAgainWithItsJobTypes()
    {
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("1"), new RunnerId("2"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        await _registration.RegisterAsync(_store, CancellationToken.None);

        await _registration.KeepAliveAsync(_store, NullLogger.Instance, CancellationToken.None);

        Assert.Equal(new RunnerId("2"), _registration.Current.Id);
        await _store.Received(2).RegisterRunnerAsync("runner", Arg.Is<IReadOnlyCollection<string>>(t => t.SequenceEqual(new[] { "A", "B" })),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HeartBeat_RunnerRemovedAsLost_RegistersItAgain()
    {
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("1"), new RunnerId("2"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        await _registration.RegisterAsync(_store, CancellationToken.None);
        await using var services = new ServiceCollection().BuildServiceProvider();
        var task = new HeartBeatTask(_registration, TimeSpan.Zero, services, NullLogger.Instance);

        await task.ExecuteAsync(services.CreateAsyncScope(), _store, CancellationToken.None);

        Assert.Equal(new RunnerId("2"), _registration.Current.Id);
    }

    [Fact]
    public async Task KeepAlive_Expired_CancelsTheRunningJobsAndWaitsForThemBeforeRegisteringAgain()
    {
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("1"), new RunnerId("2"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        await _registration.RegisterAsync(_store, CancellationToken.None);
        var lease = _registration.TryEnter();
        Assert.NotNull(lease);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lease.Token.Register(() => cancelled.TrySetResult());

        var keepAlive = _registration.KeepAliveAsync(_store, NullLogger.Instance, CancellationToken.None);

        // The token is cancelled on another thread, but nothing is claimed under the registration from now on.
        Assert.Null(_registration.TryEnter());
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Task.Delay(50);
        Assert.False(keepAlive.IsCompleted);
        await _store.Received(1).RegisterRunnerAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());

        lease.Exit();
        await keepAlive;

        Assert.Equal(new RunnerId("2"), _registration.Current.Id);
        var next = _registration.TryEnter();
        Assert.NotNull(next);
        Assert.False(next.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task KeepAlive_CallbackOfTheTokenBlocks_RegistersAgainAfterTheTimeout()
    {
        var registration = new RunnerRegistration("runner", ["A"], TimeSpan.FromMilliseconds(100));
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("1"), new RunnerId("2"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        await registration.RegisterAsync(_store, CancellationToken.None);
        var lease = registration.TryEnter();
        Assert.NotNull(lease);
        lease.Track(new JobId("9"));
        // A driver that cancels its command, or a handler's own callback, may block the thread that cancels.
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lease.Token.Register(() =>
        {
            entered.TrySetResult();
            release.Wait(TimeSpan.FromSeconds(30));
        });

        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await registration.KeepAliveAsync(_store, NullLogger.Instance, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Took {watch.Elapsed}.");
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Equal(new RunnerId("2"), registration.Current.Id);
            Assert.Equal(new[] { new JobId("9") }, registration.OrphanedJobIds!);
        }
        finally
        {
            release.Set();
        }

        lease.Exit(new JobId("9"));
        watch.Restart();
        while (registration.OrphanedJobIds != null)
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), "The expired registration was not let go.");
            await Task.Delay(10);
        }
    }

    [Fact]
    public async Task KeepAlive_HostStopsWhileJobsStillRun_DoesNotRegisterAgain()
    {
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("1"), new RunnerId("2"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(false);
        await _registration.RegisterAsync(_store, CancellationToken.None);
        Assert.NotNull(_registration.TryEnter());
        using var stopping = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _registration.KeepAliveAsync(_store, NullLogger.Instance, stopping.Token));

        Assert.Equal(new RunnerId("1"), _registration.Current.Id);
    }
}

public class JobRunnerStartTests
{
    public sealed class PingJob;

    public sealed class PingHandler : Core.Handlers.IJobHandler<PingJob>
    {
        public Task HandleAsync(PingJob data, CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private readonly IStore _store = Substitute.For<IStore>();

    private JobRunner CreateRunner()
    {
        var options = new JobRunnerOptions { Name = "runner" }.AddHandler<PingHandler, PingJob>();
        var services = new ServiceCollection()
            .AddSingleton(new RunWayOptions())
            .AddSingleton(_store)
            .BuildServiceProvider();
        return new JobRunner(Options.Create(options), NullLogger<JobRunner>.Instance, services) { RegistrationRetryDelay = TimeSpan.Zero };
    }

    [Fact]
    public async Task Initialize_DatabaseNotReadyAtFirst_TriesAgainUntilRegistered()
    {
        var calls = 0;
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(_ =>
            ++calls < 3 ? throw new TimeoutException("database is starting") : new RunnerId("5"));

        var registration = await CreateRunner().InitializeAsync(CancellationToken.None);

        Assert.NotNull(registration);
        Assert.Equal(new RunnerId("5"), registration.Current.Id);
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task Initialize_HostStopsBeforeRegistered_ReturnsNull()
    {
        using var stopping = new CancellationTokenSource();
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs<RunnerId>(_ =>
        {
            stopping.Cancel();
            throw new TimeoutException("database is down");
        });

        Assert.Null(await CreateRunner().InitializeAsync(stopping.Token));
    }

    public sealed class StuckJob;

    // Ignores its token and returns only when let go.
    public sealed class StuckHandler : Core.Handlers.IJobHandler<StuckJob>
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task HandleAsync(StuckJob data, CancellationToken stoppingToken)
        {
            Started.TrySetResult();
            await Release.Task;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stop_HandlerIgnoresItsToken_RemovesTheRunnerAfterTheLimit(bool hostGivesUpFirst)
    {
        var stuck = new StuckHandler();
        var options = new JobRunnerOptions { Name = "runner", ThreadsCount = 1, Interval = TimeSpan.FromMilliseconds(10) }.AddHandler<StuckHandler, StuckJob>();
        var services = new ServiceCollection()
            .AddSingleton(new RunWayOptions())
            .AddSingleton<Core.Handlers.IJobHandler<StuckJob>>(stuck)
            .AddSingleton(_store)
            .BuildServiceProvider();
        _store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("5"));
        _store.KeepAliveAsync(default, default, default).ReturnsForAnyArgs(true);
        var claims = 0;
        _store.GetOneOrDefaultAsync(default!, default).ReturnsForAnyArgs(_ => Interlocked.Increment(ref claims) == 1
            ? new Job(new JobId("1"), 1, new JobData(typeof(StuckJob).FullName!, "{}"), new JobOptions(0, [10], TimeSpan.FromMinutes(1)),
                null, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0)
            : null);
        _store.UpdateAsync(default!, default).ReturnsForAnyArgs(c => c.Arg<Job>());
        // Either the host's shutdown timeout runs out first, or the runner's own limit.
        var runner = new JobRunner(Options.Create(options), NullLogger<JobRunner>.Instance, services)
        {
            ShutdownWaitLimit = hostGivesUpFirst ? TimeSpan.FromMinutes(2) : TimeSpan.FromMilliseconds(200)
        };
        using var hostGivesUp = new CancellationTokenSource(hostGivesUpFirst ? TimeSpan.FromMilliseconds(200) : Timeout.InfiniteTimeSpan);

        try
        {
            await runner.StartAsync(CancellationToken.None);
            await stuck.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));

            await runner.StopAsync(hostGivesUp.Token).WaitAsync(TimeSpan.FromSeconds(5));

            await _store.Received(1).RemoveRunnerAsync(new RunnerId("5"), Arg.Any<CancellationToken>());
        }
        finally
        {
            stuck.Release.TrySetResult();
            runner.Dispose();
        }
    }
}

public class BaseTaskTests
{
    private sealed class CountingTask(IServiceProvider services, CancellationTokenSource stop) : BaseTask(services, NullLogger.Instance)
    {
        public int Runs { get; private set; }

        protected internal override Task ExecuteAsync(AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
        {
            Runs++;
            stop.Cancel();
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Run_StoreCannotBeCreated_KeepsTrying()
    {
        var attempts = 0;
        var store = Substitute.For<IStore>();
        await using var services = new ServiceCollection()
            .AddScoped<IStore>(_ => ++attempts == 1 ? throw new InvalidOperationException("no connection") : store)
            .BuildServiceProvider();
        using var stop = new CancellationTokenSource();
        var task = new CountingTask(services, stop);

        await task.Run(stop.Token);

        Assert.Equal(2, attempts);
        Assert.Equal(1, task.Runs);
    }
}

public class SchedulingValidationTests
{
    public interface IEmailJob;

    public sealed class SendEmailJob : IEmailJob
    {
        public string To { get; set; } = "";
    }

    public class BaseJob
    {
        public int Id { get; set; }
    }

    public sealed class DerivedJob : BaseJob
    {
        public string Extra { get; set; } = "";
    }

    private readonly SystemJsonJobDataSerializer _serializer = new();

    [Fact]
    public void Serialize_PassedAsInterface_StoresTheTypeOfTheObject()
    {
        IEmailJob job = new SendEmailJob { To = "a@b.c" };

        var data = _serializer.Serialize(job);

        Assert.Equal(typeof(SendEmailJob).FullName, data.Type);
        var read = Assert.IsType<SendEmailJob>(_serializer.Deserialize(data));
        Assert.Equal("a@b.c", read.To);
    }

    [Fact]
    public void Serialize_PassedAsObject_StoresTheTypeOfTheObject()
    {
        object job = new SendEmailJob { To = "a@b.c" };

        Assert.Equal(typeof(SendEmailJob).FullName, _serializer.Serialize(job).Type);
    }

    [Fact]
    public void Serialize_PassedAsConcreteBaseClass_StoresTheTypeOfTheObject()
    {
        BaseJob job = new DerivedJob { Id = 3, Extra = "x" };

        var data = _serializer.Serialize(job);

        Assert.Equal(typeof(DerivedJob).FullName, data.Type);
        var read = Assert.IsType<DerivedJob>(_serializer.Deserialize(data));
        Assert.Equal("x", read.Extra);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1000)]
    public void WithTimeout_ZeroOrNegative_Throws(int milliseconds)
    {
        var builder = new ScheduleJobBuilder<SendEmailJob>(new SendEmailJob(), Substitute.For<IStore>(), new RunWayOptions());

        Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithTimeout(TimeSpan.FromMilliseconds(milliseconds)));
    }

    [Fact]
    public void WithTimeout_InfiniteOrMax_IsAccepted()
    {
        var builder = new ScheduleJobBuilder<SendEmailJob>(new SendEmailJob(), Substitute.For<IStore>(), new RunWayOptions());

        builder.WithTimeout(Timeout.InfiniteTimeSpan).WithTimeout(TimeSpan.MaxValue);
    }

    [Theory]
    [InlineData("not a cron")]
    [InlineData("61 * * * *")]
    [InlineData("")]
    public async Task SetRecurrence_InvalidCron_ThrowsBeforeAnythingIsStored(string expression)
    {
        var store = Substitute.For<IStore>();
        var builder = new RecurringJobBuilder<SendEmailJob>(new SendEmailJob(), store, new NCrontabRecurrenceCalculator(), new RunWayOptions())
            .AsTransactional(false);

        await Assert.ThrowsAsync<ArgumentException>(() => builder.SetRecurrenceAsync("key", expression, CancellationToken.None));

        Assert.Empty(store.ReceivedCalls());
    }

    [Fact]
    public async Task SetRecurrence_InvalidCronWhileTheJobRuns_Throws()
    {
        var store = Substitute.For<IStore>();
        var options = new RunWayOptions();
        var running = new Job(new JobId("1"), 1, options.JobDataSerializer.Serialize(new SendEmailJob()), JobOptions.Default,
            new RecurrenceId("key"), JobStatus.Running, new RunnerId("1"), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0);
        store.FindRecurrenceAsync(default, default).ReturnsForAnyArgs(new Recurrence(new RecurrenceId("key"), 1, "0 * * * *",
            running.Data, JobOptions.Default, running));
        var builder = new RecurringJobBuilder<SendEmailJob>(new SendEmailJob(), store, new NCrontabRecurrenceCalculator(), options);

        await Assert.ThrowsAsync<ArgumentException>(() => builder.SetRecurrenceAsync("key", "bad", CancellationToken.None));

        await store.DidNotReceiveWithAnyArgs().UpdateRecurrenceWithoutTransactionAsync(default!, default);
    }
}

public class JobHandlersTests
{
    public interface INotice;

    public sealed class Email : INotice;

    public abstract class Shape;

    public class Square : Shape;

    public sealed class BigSquare : Square;

    public sealed class Ping;

    private sealed class NoticeHandler : IJobHandler<INotice>
    {
        public Task HandleAsync(INotice data, CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private sealed class ShapeHandler : IJobHandler<Shape>
    {
        public Task HandleAsync(Shape data, CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private sealed class SquareHandler : IJobHandler<Square>
    {
        public Task HandleAsync(Square data, CancellationToken stoppingToken) => Task.CompletedTask;
    }

    private sealed class PingHandler : IJobHandler<Ping>
    {
        public Task HandleAsync(Ping data, CancellationToken stoppingToken) => Task.CompletedTask;
    }

    [Fact]
    public void ClaimedTypes_HandlerOfABaseClass_ClaimsTheDerivedTypesButNotTheAbstractOne()
    {
        var types = JobHandlers.ClaimedTypes([typeof(ShapeHandler)]);

        Assert.Contains(typeof(Square), types);
        Assert.Contains(typeof(BigSquare), types);
        Assert.DoesNotContain(typeof(Shape), types);
    }

    [Fact]
    public void ClaimedTypes_HandlerOfAnInterface_ClaimsItsImplementations()
    {
        var types = JobHandlers.ClaimedTypes([typeof(NoticeHandler)]);

        Assert.Contains(typeof(Email), types);
        Assert.DoesNotContain(typeof(INotice), types);
    }

    [Fact]
    public void ClaimedTypes_HandlerOfASealedClass_ClaimsOnlyIt()
    {
        Assert.Equal([typeof(Ping)], JobHandlers.ClaimedTypes([typeof(PingHandler)]));
    }

    [Fact]
    public void Resolve_PrefersTheHandlerOfTheNearestClass()
    {
        var services = new ServiceCollection()
            .AddSingleton<IJobHandler<Shape>, ShapeHandler>()
            .AddSingleton<IJobHandler<Square>, SquareHandler>()
            .AddSingleton<IJobHandler<INotice>, NoticeHandler>()
            .BuildServiceProvider();

        Assert.IsType<SquareHandler>(JobHandlers.Resolve(services, typeof(BigSquare)));
        Assert.IsType<NoticeHandler>(JobHandlers.Resolve(services, typeof(Email)));
        Assert.Throws<InvalidOperationException>(() => JobHandlers.Resolve(services, typeof(Ping)));
    }

    [Fact]
    public async Task Initialize_HandlerOfABaseClass_RegistersTheRunnerForTheDerivedTypes()
    {
        var store = Substitute.For<IStore>();
        store.RegisterRunnerAsync(default!, default!, default, default).ReturnsForAnyArgs(new RunnerId("1"));
        var options = new JobRunnerOptions { Name = "runner" }.AddHandler<ShapeHandler, Shape>();
        var services = new ServiceCollection().AddSingleton(new RunWayOptions()).AddSingleton(store).BuildServiceProvider();

        await new JobRunner(Options.Create(options), NullLogger<JobRunner>.Instance, services).InitializeAsync(CancellationToken.None);

        await store.Received(1).RegisterRunnerAsync("runner",
            Arg.Is<IReadOnlyCollection<string>>(t => t.Contains(typeof(Square).FullName!) && t.Contains(typeof(BigSquare).FullName!) && !t.Contains(typeof(Shape).FullName!)),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }
}
