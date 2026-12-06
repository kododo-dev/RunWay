using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.EntityFramework;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kododo.RunWay.Storage.Tests;

// Runs in the collection of the provider, so no other test uses the database meanwhile; it is left migrated.
public abstract class MigrationTestsBase<TFixture> : StoreTestBase<TFixture>
    where TFixture : class, IStorageTestFixture
{
    protected MigrationTestsBase(TFixture fixture) : base(fixture) { }

    private JobsDbContext Db => Scope.ServiceProvider.GetRequiredService<JobsDbContext>();

    [Fact]
    public void Migrations_MatchTheModel()
    {
        Assert.False(Db.Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task Migrations_FromAnEmptyDatabase_ApplyThemAll()
    {
        var migrator = Db.GetService<IMigrator>();
        await migrator.MigrateAsync(Migration.InitialDatabase);
        Assert.Empty(await Db.Database.GetAppliedMigrationsAsync());

        await Db.Database.MigrateAsync();

        Assert.Equal(Db.Database.GetMigrations(), await Db.Database.GetAppliedMigrationsAsync());
        var created = await Store.CreateAsync(NewJob(), CancellationToken.None);
        Assert.NotNull(await Store.FindAsync(created.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Migrations_FromThePreviousVersionWithJobs_KeepTheJobsAndCanBeRevertedAgain()
    {
        var migrations = Db.Database.GetMigrations().ToArray();
        Assert.True(migrations.Length >= 2);
        var migrator = Db.GetService<IMigrator>();
        await migrator.MigrateAsync(Migration.InitialDatabase);
        await migrator.MigrateAsync(migrations[^2]);
        var created = await Store.CreateAsync(NewJob(), CancellationToken.None);

        await Db.Database.MigrateAsync();

        Assert.Equal(migrations, await Db.Database.GetAppliedMigrationsAsync());
        var job = await Store.FindAsync(created.Id, CancellationToken.None);
        Assert.NotNull(job);
        Assert.Equal(JobStatus.Scheduled, job.Status);
        Assert.NotNull(await Store.GetOneOrDefaultAsync(ScheduledJobsQuery(), CancellationToken.None));

        // The latest migration can be reverted, and applied once more.
        await migrator.MigrateAsync(migrations[^2]);
        Assert.Equal(migrations[..^1], await Db.Database.GetAppliedMigrationsAsync());
        await Db.Database.MigrateAsync();
        Assert.Equal(migrations, await Db.Database.GetAppliedMigrationsAsync());
        Assert.NotNull(await Store.FindAsync(created.Id, CancellationToken.None));
    }
}
