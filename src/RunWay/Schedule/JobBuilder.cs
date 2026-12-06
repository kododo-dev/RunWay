namespace Kododo.RunWay.Schedule;

public interface IJobBuilder<T>
{
    IJobBuilder<T> AsTransactional(bool transactional);
    IJobBuilder<T> WithPriority(int priority);
    IJobBuilder<T> WithRetryDelaysInSeconds(params int[] retryDelaysInSeconds);
    /// <summary>
    /// Cancels the cancellation token passed to the handler after <paramref name="timeout"/>, and the try then fails
    /// with a timeout. The timeout is cooperative: a handler that ignores the token keeps running, holds its runner
    /// thread until it returns, and its result is saved as usual.
    /// </summary>
    /// <param name="timeout">
    /// Greater than zero. <see cref="System.Threading.Timeout.InfiniteTimeSpan"/>, and any time longer than about 49.7
    /// days (the longest a cancellation timer can wait), means no limit.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="timeout"/> is zero or negative and not infinite.</exception>
    IJobBuilder<T> WithTimeout(TimeSpan timeout);
}

public abstract class JobBuilder<T>(RunWayOptions options) : IJobBuilder<T>
{
    protected readonly JobOptionsBuilder JobOptionsBuilder = new(options.SchedulerOptions);
    protected bool Transactional = options.SchedulerOptions.TransactionalDefault;

    public IJobBuilder<T> AsTransactional(bool transactional)
    {
        Transactional = transactional;
        return this;
    }

    public IJobBuilder<T> WithPriority(int priority)
    {
        JobOptionsBuilder.Priority = priority;
        return this;
    }
    
    public IJobBuilder<T> WithRetryDelaysInSeconds(params int[] retryDelaysInSeconds)
    {
        JobOptionsBuilder.RetryDelaysInSeconds = retryDelaysInSeconds;
        return this;
    }

    public IJobBuilder<T> WithTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero && timeout != System.Threading.Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be greater than zero, or infinite.");

        JobOptionsBuilder.Timeout = timeout;
        return this;
    }
}