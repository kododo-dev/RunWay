using Microsoft.Extensions.Options;

namespace Kododo.RunWay.Runner;

internal sealed class JobRunnerOptionsValidator : IValidateOptions<JobRunnerOptions>
{
    // The longest wait Task.Delay accepts on every supported runtime, about 24.8 days.
    internal static readonly TimeSpan MaxInterval = TimeSpan.FromMilliseconds(int.MaxValue);

    public ValidateOptionsResult Validate(string? name, JobRunnerOptions options)
    {
        var errors = new List<string>();

        if (options.ThreadsCount <= 0)
            errors.Add($"{nameof(options.ThreadsCount)} must be greater than 0.");

        CheckInterval(nameof(options.Interval), options.Interval, errors);
        CheckInterval(nameof(options.HeartbeatInterval), options.HeartbeatInterval, errors);
        CheckInterval(nameof(options.MaintenanceInterval), options.MaintenanceInterval, errors);

        if (options.DeleteSucceededAfterTimeSpan < TimeSpan.Zero)
            errors.Add($"{nameof(options.DeleteSucceededAfterTimeSpan)} must not be negative.");

        // With less, one late heartbeat would get the runner taken for lost and its running jobs failed. Compared
        // without multiplying, which could overflow.
        if (options.HeartbeatInterval > TimeSpan.Zero &&
            (options.HeartbeatTimeout < options.HeartbeatInterval || options.HeartbeatTimeout - options.HeartbeatInterval < options.HeartbeatInterval))
            errors.Add($"{nameof(options.HeartbeatTimeout)} must be at least twice {nameof(options.HeartbeatInterval)}.");
        
        return errors.Count > 0
            ? ValidateOptionsResult.Fail(errors)
            : ValidateOptionsResult.Success;
    }

    private static void CheckInterval(string name, TimeSpan value, List<string> errors)
    {
        if (value <= TimeSpan.Zero)
            errors.Add($"{name} must be greater than 0.");
        else if (value > MaxInterval)
            errors.Add($"{name} must not be longer than {MaxInterval}.");
    }
}
