using Kododo.RunWay.Runner;
using Xunit;

namespace Kododo.RunWay.Tests.Unit;

public class JobRunnerOptionsValidatorTests
{
    private readonly JobRunnerOptionsValidator _validator = new();

    [Fact]
    public void Validate_WhenThreadsCountIsZero_Fails()
    {
        var options = new JobRunnerOptions { ThreadsCount = 0 };
        var result  = _validator.Validate(null, options);
        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_WhenThreadsCountIsNegative_Fails()
    {
        var options = new JobRunnerOptions { ThreadsCount = -1 };
        var result  = _validator.Validate(null, options);
        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_WhenThreadsCountIsPositive_Succeeds()
    {
        var options = new JobRunnerOptions { ThreadsCount = 4 };
        var result  = _validator.Validate(null, options);
        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_WhenThreadsCountIsOne_Succeeds()
    {
        var options = new JobRunnerOptions { ThreadsCount = 1 };
        var result  = _validator.Validate(null, options);
        Assert.True(result.Succeeded);
    }

    [Fact]
    public void Validate_WhenFailed_FailureMessageMentionsThreadsCount()
    {
        var options = new JobRunnerOptions { ThreadsCount = 0 };
        var result  = _validator.Validate(null, options);
        Assert.Contains(nameof(JobRunnerOptions.ThreadsCount), result.FailureMessage);
    }

    [Fact]
    public void Validate_Defaults_Succeed()
    {
        Assert.True(_validator.Validate(null, new JobRunnerOptions()).Succeeded);
    }

    [Fact]
    public void Validate_HeartbeatTimeoutLessThanTwiceTheInterval_Fails()
    {
        var options = new JobRunnerOptions { HeartbeatInterval = TimeSpan.FromSeconds(30), HeartbeatTimeout = TimeSpan.FromSeconds(59) };
        var result = _validator.Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains(nameof(JobRunnerOptions.HeartbeatTimeout), result.FailureMessage);
    }

    [Fact]
    public void Validate_HeartbeatTimeoutTwiceTheInterval_Succeeds()
    {
        var options = new JobRunnerOptions { HeartbeatInterval = TimeSpan.FromSeconds(30), HeartbeatTimeout = TimeSpan.FromMinutes(1) };
        Assert.True(_validator.Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData(nameof(JobRunnerOptions.Interval))]
    [InlineData(nameof(JobRunnerOptions.HeartbeatInterval))]
    [InlineData(nameof(JobRunnerOptions.MaintenanceInterval))]
    public void Validate_IntervalNotPositive_Fails(string property)
    {
        var options = new JobRunnerOptions();
        typeof(JobRunnerOptions).GetProperty(property)!.SetValue(options, TimeSpan.Zero);
        var result = _validator.Validate(null, options);
        Assert.True(result.Failed);
        Assert.Contains(property, result.FailureMessage);
    }

    [Fact]
    public void Validate_NegativeDeleteSucceededAfter_Fails()
    {
        var options = new JobRunnerOptions { DeleteSucceededAfterTimeSpan = TimeSpan.FromHours(-1) };
        Assert.True(_validator.Validate(null, options).Failed);
    }

    [Fact]
    public void Validate_HeartbeatIntervalTooLongToDouble_FailsWithoutOverflow()
    {
        var options = new JobRunnerOptions { HeartbeatInterval = TimeSpan.MaxValue, HeartbeatTimeout = TimeSpan.MaxValue };

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
    }

    [Fact]
    public void Validate_HeartbeatTimeoutNegative_FailsWithoutOverflow()
    {
        var options = new JobRunnerOptions { HeartbeatTimeout = TimeSpan.MinValue };

        Assert.True(_validator.Validate(null, options).Failed);
    }

    [Theory]
    [InlineData(nameof(JobRunnerOptions.Interval))]
    [InlineData(nameof(JobRunnerOptions.HeartbeatInterval))]
    [InlineData(nameof(JobRunnerOptions.MaintenanceInterval))]
    public void Validate_IntervalLongerThanADelayCanWait_Fails(string property)
    {
        var options = new JobRunnerOptions { HeartbeatTimeout = TimeSpan.FromDays(100) };
        typeof(JobRunnerOptions).GetProperty(property)!.SetValue(options, TimeSpan.FromDays(25));

        var result = _validator.Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.StartsWith(property + " must not be longer", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_IntervalsAtTheLongestDelay_Succeed()
    {
        var max = TimeSpan.FromMilliseconds(int.MaxValue);
        var options = new JobRunnerOptions { Interval = max, HeartbeatInterval = max, MaintenanceInterval = max, HeartbeatTimeout = max * 2 };

        Assert.True(_validator.Validate(null, options).Succeeded);
    }

    [Fact]
    public async Task AddRunner_InvalidOptions_FailWhenTheHostStarts()
    {
        using var host = new Microsoft.Extensions.Hosting.HostBuilder()
            .ConfigureServices((_, services) => services.AddRunWay(c => c.AddRunner(o => o.ThreadsCount = 0)))
            .Build();

        await Assert.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(() => host.StartAsync());
    }
}
