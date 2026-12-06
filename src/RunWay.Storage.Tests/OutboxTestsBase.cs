using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Kododo.RunWay.Schedule;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kododo.RunWay.Storage.Tests;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options);

public sealed class OutboxJob
{
    public string Order { get; set; } = "";
}

public abstract class OutboxTestsBase<TFixture>(TFixture fixture) : IAsyncLifetime
    where TFixture : class, IStorageTestFixture
{
    private ServiceProvider _provider = null!;

    public async ValueTask InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(fixture.ConfigureAppDbContext);
        services.AddRunWay(fixture.ConfigureSharedStorage<AppDbContext>);
        _provider = services.BuildServiceProvider();

        await using var scope = _provider.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IStore>().InitializeAsync(CancellationToken.None);
        await fixture.ResetAsync();
    }

    public async ValueTask DisposeAsync() => await _provider.DisposeAsync();

    private async Task<int> CountJobsAsync()
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IStore>().GetCountAsync(new JobsFilter(), CancellationToken.None);
    }

    private async Task<Recurrence?> FindRecurrenceAsync(string key)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IStore>().FindRecurrenceAsync(new RecurrenceId(key), CancellationToken.None);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task Job_ScheduledInTheAppTransaction_IsSavedOnlyWhenItCommits(bool commit, int expected)
    {
        await using (var scope = _provider.CreateAsyncScope())
        {
            var app = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var scheduler = scope.ServiceProvider.GetRequiredService<IScheduler>();
            await using var transaction = await app.Database.BeginTransactionAsync();

            await scheduler.Job(new OutboxJob { Order = "42" }).AsTransactional(false).ScheduleAsync(CancellationToken.None);

            if (commit) await transaction.CommitAsync();
        }

        Assert.Equal(expected, await CountJobsAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Recurrence_SetInTheAppTransaction_IsSavedOnlyWhenItCommits(bool commit)
    {
        await using (var scope = _provider.CreateAsyncScope())
        {
            var app = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var scheduler = scope.ServiceProvider.GetRequiredService<IScheduler>();
            await using var transaction = await app.Database.BeginTransactionAsync();

            await scheduler.Recurrence(new OutboxJob { Order = "daily" }).AsTransactional(false)
                .SetRecurrenceAsync("outbox-daily", "0 2 * * *", CancellationToken.None);

            if (commit) await transaction.CommitAsync();
        }

        Assert.Equal(commit, await FindRecurrenceAsync("outbox-daily") != null);
        Assert.Equal(commit ? 1 : 0, await CountJobsAsync());
    }

    [Fact]
    public async Task Job_ScheduledWithoutAppTransaction_IsSaved()
    {
        await using (var scope = _provider.CreateAsyncScope())
        {
            var scheduler = scope.ServiceProvider.GetRequiredService<IScheduler>();
            await scheduler.Job(new OutboxJob { Order = "7" }).ScheduleAsync(CancellationToken.None);
        }

        Assert.Equal(1, await CountJobsAsync());
    }
}
