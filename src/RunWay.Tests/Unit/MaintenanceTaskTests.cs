using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Kododo.RunWay.Runner;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Kododo.RunWay.Tests.Unit;

public class MaintenanceTaskTests
{
    private readonly IStore _store = Substitute.For<IStore>();
    private readonly ServiceProvider _services;
    private readonly MaintenanceTask _task;

    public MaintenanceTaskTests()
    {
        var calculator = Substitute.For<IRecurrenceCalculator>();
        calculator.CalculateNextOccurrence(Arg.Any<string>(), Arg.Any<DateTimeOffset>()).Returns(DateTimeOffset.UtcNow.AddHours(1));
        _services = new ServiceCollection().AddSingleton(calculator).BuildServiceProvider();
        _task = new MaintenanceTask(TimeSpan.Zero, null, _services, NullLogger.Instance);

        _store.GetAllRunnersAsync(Arg.Any<CancellationToken>()).Returns(Array.Empty<Core.Runners.Runner>());
        _store.BeginTransactionAsync(Arg.Any<CancellationToken>()).Returns(Substitute.For<ITransaction>());
        _store.CreateWithoutTransactionAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>()).Returns(c => c.Arg<Job>());
        _store.UpdateRecurrenceWithoutTransactionAsync(Arg.Any<Recurrence>(), Arg.Any<CancellationToken>()).Returns(c => c.Arg<Recurrence>());
    }

    private static Recurrence Stopped(string key, int version = 1) =>
        new(new RecurrenceId(key), version, "0 * * * *", new JobData("Type", "{}"), JobOptions.Default, null);

    private void Stored(params Recurrence[] recurrences) =>
        _store.GetRecurrencesAsync(Arg.Any<Pagination>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<Recurrence>(recurrences, recurrences.Length));

    private Task PassAsync() => _task.ExecuteAsync(_services.CreateAsyncScope(), _store, CancellationToken.None);

    [Fact]
    public async Task StoppedRecurrence_IsStartedAgainOnlyWhenTheNextPassFindsItUnchanged()
    {
        Stored(Stopped("a"));

        await PassAsync();
        await _store.DidNotReceive().CreateWithoutTransactionAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>());

        await PassAsync();
        await _store.Received(1).CreateWithoutTransactionAsync(Arg.Is<Job>(j => j.RecurrenceId == new RecurrenceId("a")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecurrenceChangedBetweenPasses_IsLeftAlone()
    {
        Stored(Stopped("a"));
        await PassAsync();

        Stored(Stopped("a", version: 2));
        await PassAsync();

        await _store.DidNotReceive().CreateWithoutTransactionAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecurrenceThatFails_DoesNotStopTheOthers()
    {
        Stored(Stopped("a"), Stopped("b"));
        _store.CreateWithoutTransactionAsync(Arg.Is<Job>(j => j.RecurrenceId == new RecurrenceId("a")), Arg.Any<CancellationToken>())
            .Returns<Job>(_ => throw new InvalidOperationException("database error"));

        await PassAsync();
        await PassAsync();

        await _store.Received(1).CreateWithoutTransactionAsync(Arg.Is<Job>(j => j.RecurrenceId == new RecurrenceId("b")), Arg.Any<CancellationToken>());
    }

    private static Core.Runners.Runner RunnerWith(string id, RunnerStatus status) =>
        new(new RunnerId(id), "runner-" + id, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, status);

    private static Job RunningOn(string runnerId)
    {
        var job = new Job(new JobId("1"), 1, new JobData("Type", "{}"), new JobOptions(0, [0], TimeSpan.FromMinutes(1)),
            null, JobStatus.Scheduled, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 0);
        job.Started(new RunnerInfo(new RunnerId(runnerId), "runner"));
        return job;
    }

    [Fact]
    public async Task LostRunner_ItsJobsAreFailedAndThenItIsRemoved()
    {
        Stored();
        _store.GetAllRunnersAsync(default).ReturnsForAnyArgs([RunnerWith("1", RunnerStatus.Offline), RunnerWith("2", RunnerStatus.Online)]);
        _store.GetManyAsync(Arg.Is<JobsQuery>(q => q.Filter!.AssignedRunnerId == new RunnerId("1")), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<Job>([RunningOn("1")], 1));
        _store.UpdateAsync(default!, default).ReturnsForAnyArgs(c => c.Arg<Job>());
        _store.RemoveLostRunnerAsync(default, default).ReturnsForAnyArgs(true);

        await PassAsync();

        await _store.Received(1).UpdateAsync(Arg.Is<Job>(j => j.RunnerId == null && j.RetriesCount == 1), Arg.Any<CancellationToken>());
        Received.InOrder(() =>
        {
            _store.UpdateAsync(Arg.Any<Job>(), Arg.Any<CancellationToken>());
            _store.RemoveLostRunnerAsync(new RunnerId("1"), Arg.Any<CancellationToken>());
        });
        await _store.DidNotReceive().RemoveLostRunnerAsync(new RunnerId("2"), Arg.Any<CancellationToken>());
        await _store.DidNotReceive().GetManyAsync(Arg.Is<JobsQuery>(q => q.Filter!.AssignedRunnerId == new RunnerId("2")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LostRunnerThatCannotBeRemovedYet_IsLeftForTheNextPass()
    {
        Stored();
        _store.GetAllRunnersAsync(default).ReturnsForAnyArgs([RunnerWith("1", RunnerStatus.Offline)]);
        _store.GetManyAsync(default!, default).ReturnsForAnyArgs(new PagedResult<Job>([], 0));
        _store.RemoveLostRunnerAsync(default, default).ReturnsForAnyArgs(false);

        await PassAsync();

        await _store.Received(1).GetAllRunnersAsync(Arg.Any<CancellationToken>());
        await _store.Received(1).RemoveLostRunnerAsync(new RunnerId("1"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LostRunner_JobChangedMeanwhile_TheOtherJobsAreStillFailed()
    {
        Stored();
        _store.GetAllRunnersAsync(default).ReturnsForAnyArgs([RunnerWith("1", RunnerStatus.Offline)]);
        _store.GetManyAsync(default!, default).ReturnsForAnyArgs(new PagedResult<Job>([RunningOn("1"), RunningOn("1")], 2));
        var calls = 0;
        _store.IsConcurrencyException(Arg.Any<Exception>()).Returns(true);
        _store.UpdateAsync(default!, default).ReturnsForAnyArgs(c => ++calls == 1 ? throw new InvalidOperationException("newer version") : c.Arg<Job>());

        await PassAsync();

        Assert.Equal(2, calls);
        await _store.Received(1).RemoveLostRunnerAsync(new RunnerId("1"), Arg.Any<CancellationToken>());
    }
}
