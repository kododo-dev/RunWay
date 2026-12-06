using Kododo.RunWay.Core.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Kododo.RunWay.Runner;

public static class RunWayConfigurationExtensions
{
    public static IRunWayConfiguration AddRunner(this IRunWayConfiguration configuration, Action<JobRunnerOptions>? configureOptions = null)
    {
        var tempOptions = new JobRunnerOptions();
        configureOptions?.Invoke(tempOptions);

        // Checked when the host starts, so that wrong options stop the application rather than the runner alone.
        configuration.Services.AddOptions<JobRunnerOptions>()
            .Configure(configureOptions ?? (_ => { }))
            .ValidateOnStart();
        configuration.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<JobRunnerOptions>, JobRunnerOptionsValidator>());
        
        foreach (var handlerType in tempOptions.HandlerTypes)
        {
            var handlerInterfaces = handlerType.GetInterfaces()
                .Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IJobHandler<>));

            foreach (var handlerInterface in handlerInterfaces)
            {
                configuration.Services.AddScoped(handlerInterface, handlerType);
            }
        }

        configuration.Services.AddHostedService<JobRunner>();
        return configuration;
    }
}