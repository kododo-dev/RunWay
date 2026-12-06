using Kododo.RunWay;
using Microsoft.EntityFrameworkCore;

namespace Kododo.RunWay.Storage.Tests;

public interface IStorageTestFixture
{
    void ConfigureStorage(IRunWayConfiguration config);

    /// <summary>The application's own context, on the test database.</summary>
    void ConfigureAppDbContext(DbContextOptionsBuilder options);

    /// <summary>RunWay on the connection and in the transaction of the application's context.</summary>
    void ConfigureSharedStorage<TContext>(IRunWayConfiguration config) where TContext : DbContext;

    Task ResetAsync();
}
