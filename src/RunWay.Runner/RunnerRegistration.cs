using System.Collections.Concurrent;
using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Runners;
using Kododo.RunWay.Core.Store;
using Microsoft.Extensions.Logging;

namespace Kododo.RunWay.Runner;

/// <summary>
/// The registration of this runner in the store. A runner that misses its heartbeats for longer than the timeout
/// expires: another runner then fails its running jobs, which may be tried again at once elsewhere, and removes it.
/// This runner then cancels the handlers it started under the expired id and waits for them to return, at most for
/// the heartbeat timeout, before it registers again under a new id. A handler that ignores its token keeps its thread
/// after that, while the other threads claim jobs under the new id; the job it runs is not claimed again by this
/// process until it returns, and its result is saved only if the job was not changed meanwhile. A job may still run
/// on two runners at once while a handler ignores its token: delivery is at least once.
/// </summary>
internal sealed class RunnerRegistration(string name, IReadOnlyCollection<string> jobTypes, TimeSpan heartbeatTimeout)
{
    private volatile RunnerLease? _lease;
    // Expired registrations whose handlers have not all returned yet.
    private readonly ConcurrentDictionary<RunnerLease, byte> _orphans = new();

    public RunnerInfo Current => (_lease ?? throw new InvalidOperationException("The runner is not registered yet.")).Runner;

    public async Task<RunnerInfo> RegisterAsync(IStore store, CancellationToken stoppingToken)
    {
        var runnerId = await store.RegisterRunnerAsync(name, jobTypes, heartbeatTimeout, stoppingToken);
        var runnerInfo = new RunnerInfo(runnerId, name);
        _lease = new RunnerLease(runnerInfo);
        return runnerInfo;
    }

    /// <summary>
    /// The registration under which a job may be claimed and run, or null while there is none. It must be given back
    /// with <see cref="RunnerLease.Exit"/>.
    /// </summary>
    public RunnerLease? TryEnter() => _lease is { } lease && lease.TryEnter() ? lease : null;

    /// <summary>
    /// The jobs still run by handlers of expired registrations, which this process must not claim again until they
    /// return. Null when there are none.
    /// </summary>
    public IReadOnlyCollection<JobId>? OrphanedJobIds
    {
        get
        {
            if (_orphans.IsEmpty) return null;
            var ids = _orphans.Keys.SelectMany(l => l.JobIds).ToArray();
            return ids.Length == 0 ? null : ids;
        }
    }

    /// <summary>The jobs run by handlers of this process now, under any registration.</summary>
    public IReadOnlyCollection<JobId> RunningJobIds =>
        (_lease?.JobIds ?? []).Concat(_orphans.Keys.SelectMany(l => l.JobIds)).Distinct().ToArray();

    // An expired runner has no job types in the store any more, or is about to lose them, so without a new
    // registration it would never claim a job again.
    public async Task KeepAliveAsync(IStore store, ILogger logger, CancellationToken stoppingToken)
    {
        var lease = _lease ?? throw new InvalidOperationException("The runner is not registered yet.");
        if (await store.KeepAliveAsync(lease.Runner.Id, heartbeatTimeout, stoppingToken)) return;

        // Revoked already when an earlier try to register again failed: its handlers were waited for then.
        var waited = lease.IsRevoked;
        var stopped = lease.RevokeAsync(logger);
        if (!waited)
        {
            logger.LogWarning("Runner {RunnerId} has expired and was taken for lost; its running jobs are cancelled and it is registered again.", lease.Runner.Id.Value);
            await WaitForHandlersAsync(lease, stopped, logger, stoppingToken);
        }

        var registered = await RegisterAsync(store, stoppingToken);
        logger.LogInformation("Runner {Name} is registered again as {RunnerId}.", registered.Name, registered.Id.Value);
    }

    // A handler that ignores its token must not stop the whole runner: after the heartbeat timeout the runner
    // registers again without it, and the registration lives on apart until its last handler returns.
    private async Task WaitForHandlersAsync(RunnerLease lease, Task stopped, ILogger logger, CancellationToken stoppingToken)
    {
        if (stopped.IsCompleted) return;

        logger.LogWarning("Runner {RunnerId} waits for its running jobs to stop before it registers again.", lease.Runner.Id.Value);
        try
        {
            await stopped.WaitAsync(heartbeatTimeout, stoppingToken);
        }
        catch (TimeoutException)
        {
            _orphans.TryAdd(lease, 0);
            logger.LogWarning(
                "The handlers of jobs {JobIds} of runner {RunnerId} ignore the cancellation of their token and did not stop within {Timeout}. The runner registers again without them; their threads stay busy until they return, and their results are dropped if the jobs were changed meanwhile.",
                string.Join(", ", lease.JobIds.Select(x => x.Value)), lease.Runner.Id.Value, heartbeatTimeout);
            _ = stopped.ContinueWith(_ =>
            {
                _orphans.TryRemove(lease, out var _);
                logger.LogInformation("The last handler of expired runner {RunnerId} has returned.", lease.Runner.Id.Value);
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}

/// <summary>
/// One registration of the runner. Its token is cancelled when the registration expires, and the registration counts
/// the threads that work under it and the jobs they run, so that the runner knows when they have all stopped.
/// </summary>
internal sealed class RunnerLease
{
    private readonly Lock _lock = new();
    private readonly CancellationTokenSource _revoked = new();
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<JobId> _jobs = [];
    private int _users;
    // Set when the revocation starts: no thread may enter from then on.
    private bool _isRevoking;
    // Set once the token has been cancelled: the source may be disposed from then on.
    private bool _isRevoked;

    public RunnerLease(RunnerInfo runner)
    {
        Runner = runner;
        // Kept apart from the source, which is disposed once the registration has expired and its threads exited.
        Token = _revoked.Token;
    }

    public RunnerInfo Runner { get; }

    /// <summary>Cancelled when the registration has expired.</summary>
    public CancellationToken Token { get; }

    internal bool IsRevoked
    {
        get { lock (_lock) return _isRevoking; }
    }

    /// <summary>The jobs run under the registration now.</summary>
    internal IReadOnlyCollection<JobId> JobIds
    {
        get { lock (_lock) return _jobs.ToArray(); }
    }

    internal bool TryEnter()
    {
        lock (_lock)
        {
            if (_isRevoking || Token.IsCancellationRequested) return false;
            _users++;
            return true;
        }
    }

    /// <summary>Marks a job as run under the registration until <see cref="Exit"/>.</summary>
    public void Track(JobId jobId)
    {
        lock (_lock) _jobs.Add(jobId);
    }

    public void Exit(JobId? jobId = null)
    {
        lock (_lock)
        {
            if (jobId is { } id) _jobs.Remove(id);
            _users--;
            if (_isRevoked && _users == 0) Stop();
        }
    }

    /// <summary>Cancels the token and completes once every thread working under the registration has exited.</summary>
    internal Task RevokeAsync(ILogger logger)
    {
        lock (_lock)
        {
            if (_isRevoking) return _stopped.Task;
            _isRevoking = true;
        }

        // The callbacks of the token run on the thread that cancels it, and one may block, e.g. a database driver
        // that cancels its command, or a handler's own. Cancelled on another thread and outside the lock, so that
        // the heartbeat starts its limited wait for the handlers at once. The source is disposed only after it.
        _ = Task.Run(() =>
        {
            try
            {
                _revoked.Cancel();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "A callback of the cancellation of runner {RunnerId} failed.", Runner.Id.Value);
            }
            finally
            {
                lock (_lock)
                {
                    _isRevoked = true;
                    if (_users == 0) Stop();
                }
            }
        });
        return _stopped.Task;
    }

    private void Stop()
    {
        _revoked.Dispose();
        _stopped.TrySetResult();
    }
}