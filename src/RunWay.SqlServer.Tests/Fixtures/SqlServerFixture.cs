using Kododo.RunWay;
using Kododo.RunWay.SqlServer;
using Kododo.RunWay.Storage.Tests;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Xunit;

namespace Kododo.RunWay.SqlServer.Tests.Fixtures;

public sealed class SqlServerFixture : IAsyncLifetime, IStorageTestFixture
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    public void ConfigureStorage(IRunWayConfiguration config) =>
        config.UseSqlServer(_ => new SqlConnection(ConnectionString));

    public void ConfigureAppDbContext(DbContextOptionsBuilder options) => options.UseSqlServer(ConnectionString);

    public void ConfigureSharedStorage<TContext>(IRunWayConfiguration config) where TContext : DbContext =>
        config.UseSqlServer<TContext>();

    public async Task ResetAsync()
    {
        await using var conn = new SqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new SqlCommand("""
            UPDATE runway.recurrences SET job_id = NULL;
            DELETE FROM runway.jobs_audit;
            DELETE FROM runway.jobs;
            DELETE FROM runway.recurrences;
            DELETE FROM runway.runner_job_types;
            DELETE FROM runway.runners;
            """, conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
