namespace Kododo.RunWay.Core.Runners;

public class Runner(RunnerId id, string name, DateTimeOffset lastSeenAt, DateTimeOffset expiresAt, RunnerStatus status)
{
    /// <summary>A runner whose status is set by the clock of this machine.</summary>
    public Runner(RunnerId id, string name, DateTimeOffset lastSeenAt, DateTimeOffset expiresAt)
        : this(id, name, lastSeenAt, expiresAt, DateTimeOffset.UtcNow > expiresAt ? RunnerStatus.Offline : RunnerStatus.Online)
    {
    }

    public RunnerId Id { get; } = id;
    public string Name { get; } = name;
    public DateTimeOffset LastSeenAt { get; } = lastSeenAt;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
    public RunnerStatus Status { get; } = status;
}
