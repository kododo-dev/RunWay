using Kododo.RunWay.Core.Jobs;

namespace Kododo.RunWay;

public class SchedulerOptions
{
    public bool TransactionalDefault { get; set; } = true;
    public int Priority { get; set; }  = JobOptions.Default.Priority;
    public int[] RetryDelaysInSeconds { get; set; } = JobOptions.Default.RetryDelaysInSeconds.ToArray();
    /// <summary>
    /// The default for <see cref="Schedule.IJobBuilder{T}.WithTimeout"/>, with the same meaning: greater than zero, or
    /// <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> for no limit. The timeout is cooperative: it cancels the
    /// handler's token and does not stop a handler that ignores it. Unlike <c>WithTimeout</c>, this property is not
    /// checked; a runner treats zero, a negative value, or one longer than about 49.7 days as no limit as well.
    /// </summary>
    public TimeSpan Timeout { get; set; } = JobOptions.Default.Timeout;
}