using System.Data.Common;
using Kododo.RunWay.Core.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Kododo.RunWay.EntityFramework;

public static class RunWayConfigurationExtensions
{
    public static IRunWayConfiguration AddRunWayEntityFramework(this IRunWayConfiguration configuration, Action<IServiceProvider, DbContextOptionsBuilder>? optionsAction = null)
    {
        configuration.Services.AddDbContext<JobsDbContext>(optionsAction);
        configuration.Services.AddTransient<IStore, Store>();
        return configuration;
    }

    /// <summary>
    /// Stores the jobs on the connection of the application's <typeparamref name="TContext"/>, in its current
    /// transaction if it has one, so jobs scheduled with <c>AsTransactional(false)</c> commit or roll back with it.
    /// </summary>
    /// <param name="useProvider">Sets the database provider on the given connection.</param>
    public static IRunWayConfiguration AddRunWayEntityFramework<TContext>(this IRunWayConfiguration configuration, Action<DbConnection, DbContextOptionsBuilder> useProvider)
        where TContext : DbContext
    {
        return configuration.AddRunWayEntityFramework((serviceProvider, optionsBuilder) =>
        {
            var context = serviceProvider.GetRequiredService<TContext>();
            useProvider(context.Database.GetDbConnection(), optionsBuilder);
            optionsBuilder.AddInterceptors(new AmbientTransactionInterceptor(() => context.Database.CurrentTransaction?.GetDbTransaction()));
        });
    }
}