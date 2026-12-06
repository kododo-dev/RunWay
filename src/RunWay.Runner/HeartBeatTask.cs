using Kododo.RunWay.Core.Store;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Kododo.RunWay.Runner;

internal sealed class HeartBeatTask : BaseTask
{
    private readonly RunnerRegistration _registration;
    private readonly TimeSpan _interval;
    private readonly ILogger _logger;
    
    public HeartBeatTask(RunnerRegistration registration, TimeSpan interval, IServiceProvider serviceProvider, ILogger logger)
        : base(serviceProvider, logger)
    {
        _registration = registration;
        _interval = interval;
        _logger = logger;
    }

    protected internal override async Task ExecuteAsync(AsyncServiceScope scope, IStore store, CancellationToken stoppingToken)
    {
        await _registration.KeepAliveAsync(store, _logger, stoppingToken);
        await Task.Delay(_interval, stoppingToken);
    }
}