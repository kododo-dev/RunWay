using Kododo.RunWay.Core.Runners;

namespace Kododo.RunWay.Core.Store;

/// <summary>
/// The registrations of runners. Times are measured by the clock of the store, so that the clocks of the machines
/// running the runners do not have to agree.
/// </summary>
public interface IRunnerStore
{
    /// <summary>Registers a runner that expires <paramref name="timeout"/> from now unless it is kept alive.</summary>
    Task<RunnerId> RegisterRunnerAsync(string name, IReadOnlyCollection<string> types, TimeSpan timeout, CancellationToken stoppingToken);
    /// <summary>Extends the runner's registration to <paramref name="timeout"/> from now, but only while it has not expired.</summary>
    /// <returns>
    /// <c>false</c> when the runner has expired or is no longer registered, e.g. after it was taken for lost. An
    /// expired runner never comes back: it has to be registered again.
    /// </returns>
    Task<bool> KeepAliveAsync(RunnerId runnerId, TimeSpan timeout, CancellationToken stoppingToken);
    /// <summary>All runners, with <see cref="Runner.Status"/> set by the clock of the store.</summary>
    Task<IReadOnlyCollection<Runner>> GetAllRunnersAsync(CancellationToken stoppingToken);
    /// <summary>
    /// Unregisters a runner that stops. A runner that some job still points at is not removed but expired, so that
    /// <see cref="RemoveLostRunnerAsync"/> deals with its jobs.
    /// </summary>
    Task RemoveRunnerAsync(RunnerId runnerId, CancellationToken stoppingToken);
    /// <summary>Removes a runner that has expired and that no job points at any more.</summary>
    /// <returns><c>false</c> when the runner was left in place, because it is alive or still has jobs.</returns>
    Task<bool> RemoveLostRunnerAsync(RunnerId runnerId, CancellationToken stoppingToken);
    /// <exception cref="KeyNotFoundException">There is no such runner.</exception>
    Task<RunnerDetails> GetRunnerDetailsAsync(RunnerId runnerId, CancellationToken stoppingToken);
}
