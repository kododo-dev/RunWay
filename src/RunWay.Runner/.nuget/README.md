# Kododo.RunWay.Runner

Background job runner for [Kododo.RunWay](https://www.nuget.org/packages/Kododo.RunWay). Polls the job queue and executes registered handlers with configurable concurrency, retries, and heartbeat.

## Install

```bash
dotnet add package Kododo.RunWay
dotnet add package Kododo.RunWay.Runner
dotnet add package Kododo.RunWay.PostgreSQL  # storage provider required
```

## Setup

```csharp
builder.Services.AddRunWay(x =>
{
    x.UsePostgreSQL<AppDbContext>()
     .AddRunner(opts =>
     {
         opts.AddHandlersFromAssembly(typeof(Program).Assembly);
     });
});
```

## Registering handlers

```csharp
// From a specific assembly: discovers all IJobHandler<T> implementations automatically
opts.AddHandlersFromAssembly(typeof(Program).Assembly);

// Individually
opts.AddHandler<SendEmailJobHandler, SendEmailJob>();
```

## Configuration

```csharp
opts =>
{
    opts.Name              = Environment.MachineName;          // runner name shown in dashboard (default: machine name)
    opts.ThreadsCount      = 4;                                // parallel processing threads (default: processor count)
    opts.Interval          = TimeSpan.FromSeconds(5);          // polling interval when queue is empty (default: 5s)
    opts.HeartbeatInterval = TimeSpan.FromSeconds(30);         // keep-alive signal interval (default: 30s)
    opts.HeartbeatTimeout  = TimeSpan.FromMinutes(2);          // runner considered offline after this time without heartbeat (default: 2min)
    opts.MaintenanceInterval = TimeSpan.FromMinutes(5);        // how often jobs of lost runners are failed, stopped recurrences restarted and old jobs deleted (default: 5min)
    opts.DeleteSucceededAfterTimeSpan = TimeSpan.FromHours(24); // auto-delete succeeded jobs (default: disabled)
}
```

The intervals must be greater than zero and at most about 24.8 days, and `HeartbeatTimeout` at least twice `HeartbeatInterval`; wrong options stop the host when it starts. Runners agree on time by the clock of the database. A runner that expires cancels the handlers it started, waits for them to return, at most for `HeartbeatTimeout`, and then registers again under a new id; its jobs are failed by maintenance and tried again. The late result of a handler that ignored its token is dropped if its job was failed meanwhile. Delivery is at least once, so handlers should be idempotent. A handler of a base class or an interface also handles the jobs of the types derived from it. When the host shuts down, a job whose handler stops with `OperationCanceledException` goes back to the queue without using one of its retries. The runner waits for its handlers at most for `HeartbeatTimeout` and no longer than the host's shutdown timeout, and then removes its registration; the job of a handler that ignores its token is then failed by maintenance on another runner and tried again. Until it returns, such a handler holds one of the `ThreadsCount` threads.

## Links

- Source: https://github.com/kododo-dev/RunWay
