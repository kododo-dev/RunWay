using System.Data.Common;
using Kododo.RunWay.EntityFramework;
using Microsoft.EntityFrameworkCore;

namespace Kododo.RunWay.SqlServer;

public static class RunWayConfigurationExtensions
{
    /// <summary>Stores the jobs in SQL Server, on the connection the factory gives for each scope.</summary>
    public static IRunWayConfiguration UseSqlServer(this IRunWayConfiguration configuration, Func<IServiceProvider, DbConnection> connectionFactory)
    {
        configuration.AddRunWayEntityFramework((serviceProvider, optionsBuilder) =>
            UseSqlServer(connectionFactory(serviceProvider), optionsBuilder));

        return configuration;
    }

    /// <summary>
    /// Stores the jobs in SQL Server on the connection of the application's <typeparamref name="TContext"/>, in its
    /// current transaction if it has one (the outbox pattern).
    /// </summary>
    public static IRunWayConfiguration UseSqlServer<TContext>(this IRunWayConfiguration configuration)
        where TContext : DbContext
    {
        return configuration.AddRunWayEntityFramework<TContext>(UseSqlServer);
    }

    private static void UseSqlServer(DbConnection connection, DbContextOptionsBuilder optionsBuilder) =>
        SqlServerDbContextOptionsExtensions.UseSqlServer(optionsBuilder, connection,
            options =>
            {
                options.MigrationsAssembly(typeof(RunWayConfigurationExtensions).Assembly.GetName().Name);
#if NET10_0_OR_GREATER
                // EF Core 10 sends a list (the job statuses runners poll for) as one parameter per item; the plan
                // that gives deadlocks runners polling with runners updating jobs. One JSON parameter, as in EF
                // Core 8 and 9, does not.
                options.UseParameterizedCollectionMode(ParameterTranslationMode.Parameter);
#endif
            });
}
