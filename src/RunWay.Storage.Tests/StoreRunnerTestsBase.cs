using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Runners;
using Xunit;

namespace Kododo.RunWay.Storage.Tests;

public abstract class StoreRunnerTestsBase<TFixture> : StoreTestBase<TFixture>
    where TFixture : class, IStorageTestFixture
{
    protected StoreRunnerTestsBase(TFixture fixture) : base(fixture) { }

    [Fact]
    public async Task RegisterRunnerAsync_ReturnsNonEmptyRunnerId()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.False(string.IsNullOrEmpty(runnerId.Value));
    }

    [Fact]
    public async Task RegisterRunnerAsync_RunnerAppearsInGetAll()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var runners = await Store.GetAllRunnersAsync(CancellationToken.None);

        Assert.Single(runners, r => r.Id == runnerId);
    }

    [Fact]
    public async Task RegisterRunnerAsync_PersistsName()
    {
        await Store.RegisterRunnerAsync("my-runner", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var runners = await Store.GetAllRunnersAsync(CancellationToken.None);

        Assert.Single(runners, r => r.Name == "my-runner");
    }

    [Fact]
    public async Task GetAllRunnersAsync_WhenNoRunners_ReturnsEmpty()
    {
        var runners = await Store.GetAllRunnersAsync(CancellationToken.None);
        Assert.Empty(runners);
    }

    [Fact]
    public async Task GetAllRunnersAsync_ReturnsAllRegisteredRunners()
    {
        await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);
        await Store.RegisterRunnerAsync("runner-2", ["JobB"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var runners = await Store.GetAllRunnersAsync(CancellationToken.None);

        Assert.Equal(2, runners.Count);
        Assert.Equal(new[] { "runner-1", "runner-2" }, runners.Select(r => r.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GetAllRunnersAsync_RecentlyRegisteredRunner_IsOnline()
    {
        await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var runners = await Store.GetAllRunnersAsync(CancellationToken.None);

        Assert.Equal(RunnerStatus.Online, runners.Single().Status);
    }

    [Fact]
    public async Task KeepAliveAsync_DoesNotThrow()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var act = async () => await Store.KeepAliveAsync(runnerId, TimeSpan.FromMinutes(1), CancellationToken.None);
        Assert.Null(await Record.ExceptionAsync(act));
    }

    [Fact]
    public async Task RemoveRunnerAsync_RunnerNoLongerInGetAll()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);
        await Store.RemoveRunnerAsync(runnerId, CancellationToken.None);

        var runners = await Store.GetAllRunnersAsync(CancellationToken.None);
        Assert.DoesNotContain(runners, r => r.Id == runnerId);
    }

    [Fact]
    public async Task RemoveRunnerAsync_OtherRunnersNotAffected()
    {
        var runnerId1 = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);
        var runnerId2 = await Store.RegisterRunnerAsync("runner-2", ["JobB"], TimeSpan.FromMinutes(1), CancellationToken.None);

        await Store.RemoveRunnerAsync(runnerId1, CancellationToken.None);

        var runners = await Store.GetAllRunnersAsync(CancellationToken.None);
        Assert.Single(runners, r => r.Id == runnerId2);
    }

    [Fact]
    public async Task GetRunnerDetailsAsync_ReturnsCorrectName()
    {
        var runnerId = await Store.RegisterRunnerAsync("details-runner", ["JobA", "JobB"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var details = await Store.GetRunnerDetailsAsync(runnerId, CancellationToken.None);

        Assert.Equal("details-runner", details.Name);
    }

    [Fact]
    public async Task GetRunnerDetailsAsync_ReturnsRegisteredJobTypes()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA", "JobB"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var details = await Store.GetRunnerDetailsAsync(runnerId, CancellationToken.None);

        Assert.Equal(new[] { "JobA", "JobB" }, details.JobTypes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task GetRunnerDetailsAsync_InitiallyHasNoJobs()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);

        var details = await Store.GetRunnerDetailsAsync(runnerId, CancellationToken.None);

        Assert.Empty(details.Jobs);
    }

    [Fact]
    public async Task InitializeAsync_WhenCalledTwice_IsIdempotent()
    {
        var act = async () => await Store.InitializeAsync(CancellationToken.None);
        Assert.Null(await Record.ExceptionAsync(act));
    }

    [Fact]
    public async Task KeepAliveAsync_RegisteredRunner_ReturnsTrue()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);

        Assert.True(await Store.KeepAliveAsync(runnerId, TimeSpan.FromMinutes(1), CancellationToken.None));
    }

    [Fact]
    public async Task KeepAliveAsync_RemovedRunner_ReturnsFalse()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);
        await Store.RemoveRunnerAsync(runnerId, CancellationToken.None);

        Assert.False(await Store.KeepAliveAsync(runnerId, TimeSpan.FromMinutes(1), CancellationToken.None));
    }

    private async Task<RunnerId> ExpiredRunnerAsync()
    {
        var runnerId = await Store.RegisterRunnerAsync("short-lived", ["TestJob"], TimeSpan.FromSeconds(1), CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(1.5));
        return runnerId;
    }

    private async Task<Job> RunningJobAsync(RunnerId runnerId)
    {
        var job = await Store.CreateAsync(NewJob(), CancellationToken.None);
        job.Started(new RunnerInfo(runnerId, "runner"));
        return await Store.UpdateAsync(job, CancellationToken.None);
    }

    [Fact]
    public async Task KeepAliveAsync_ExpiredRunner_ReturnsFalseAndItStaysOffline()
    {
        var runnerId = await ExpiredRunnerAsync();

        Assert.False(await Store.KeepAliveAsync(runnerId, TimeSpan.FromMinutes(1), CancellationToken.None));

        var runner = Assert.Single(await Store.GetAllRunnersAsync(CancellationToken.None), r => r.Id == runnerId);
        Assert.Equal(RunnerStatus.Offline, runner.Status);
    }

    [Fact]
    public async Task RemoveLostRunnerAsync_RunnerAlive_IsKept()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["JobA"], TimeSpan.FromMinutes(1), CancellationToken.None);

        Assert.False(await Store.RemoveLostRunnerAsync(runnerId, CancellationToken.None));
        Assert.True(await Store.KeepAliveAsync(runnerId, TimeSpan.FromMinutes(1), CancellationToken.None));
    }

    [Fact]
    public async Task RemoveLostRunnerAsync_ExpiredWithoutJobs_IsRemoved()
    {
        var runnerId = await ExpiredRunnerAsync();

        Assert.True(await Store.RemoveLostRunnerAsync(runnerId, CancellationToken.None));
        Assert.DoesNotContain(await Store.GetAllRunnersAsync(CancellationToken.None), r => r.Id == runnerId);
    }

    [Fact]
    public async Task RemoveLostRunnerAsync_ExpiredWithARunningJob_IsKept()
    {
        var runnerId = await Store.RegisterRunnerAsync("short-lived", ["TestJob"], TimeSpan.FromSeconds(1), CancellationToken.None);
        await RunningJobAsync(runnerId);
        await Task.Delay(TimeSpan.FromSeconds(1.5));

        Assert.False(await Store.RemoveLostRunnerAsync(runnerId, CancellationToken.None));
        Assert.Contains(await Store.GetAllRunnersAsync(CancellationToken.None), r => r.Id == runnerId);
    }

    [Fact]
    public async Task RemoveRunnerAsync_RunnerWithARunningJob_IsExpiredInsteadOfRemoved()
    {
        var runnerId = await Store.RegisterRunnerAsync("runner-1", ["TestJob"], TimeSpan.FromMinutes(1), CancellationToken.None);
        await RunningJobAsync(runnerId);

        await Store.RemoveRunnerAsync(runnerId, CancellationToken.None);

        var runner = Assert.Single(await Store.GetAllRunnersAsync(CancellationToken.None), r => r.Id == runnerId);
        Assert.Equal(DateTimeOffset.UnixEpoch, runner.ExpiresAt);
        Assert.Equal(RunnerStatus.Offline, runner.Status);
        Assert.False(await Store.KeepAliveAsync(runnerId, TimeSpan.FromMinutes(1), CancellationToken.None));
    }
}
