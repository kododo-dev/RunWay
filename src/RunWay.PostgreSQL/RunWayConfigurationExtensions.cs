using System.Data.Common;
using Kododo.RunWay.EntityFramework;
using Microsoft.EntityFrameworkCore;

namespace Kododo.RunWay.PostgreSQL;

public static class RunWayConfigurationExtensions
{
    /// <summary>Stores the jobs in PostgreSQL, on the connection the factory gives for each scope.</summary>
    public static IRunWayConfiguration UsePostgreSQL(this IRunWayConfiguration configuration, Func<IServiceProvider, DbConnection> connectionFactory)
    {
        configuration.AddRunWayEntityFramework((serviceProvider, optionsBuilder) =>
            UseNpgsql(connectionFactory(serviceProvider), optionsBuilder));
        
        return configuration;
    }

    /// <summary>
    /// Stores the jobs in PostgreSQL on the connection of the application's <typeparamref name="TContext"/>, in its
    /// current transaction if it has one (the outbox pattern).
    /// </summary>
    public static IRunWayConfiguration UsePostgreSQL<TContext>(this IRunWayConfiguration configuration)
        where TContext : DbContext
    {
        return configuration.AddRunWayEntityFramework<TContext>(UseNpgsql);
    }

    private static void UseNpgsql(DbConnection connection, DbContextOptionsBuilder optionsBuilder) =>
        NpgsqlDbContextOptionsBuilderExtensions.UseNpgsql(optionsBuilder, connection,
            options => options.MigrationsAssembly(typeof(RunWayConfigurationExtensions).Assembly.GetName().Name));
}
