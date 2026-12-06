# RunWay

[![CI](https://github.com/kododo-dev/RunWay/actions/workflows/ci.yml/badge.svg)](https://github.com/kododo-dev/RunWay/actions/workflows/ci.yml)
[![Demo](https://img.shields.io/badge/demo-live-brightgreen)](https://kododo.dev/runway/demo)

Lightweight, persistent background job queue for .NET. Supports priority scheduling, automatic retries, cooperative timeouts, outbox pattern integration, and a built-in web dashboard.

A live demo is available at [kododo.dev/runway/demo](https://kododo.dev/runway/demo).

## Packages

| Package | NuGet | Description |
|---|---|---|
| `Kododo.RunWay` | [![NuGet](https://img.shields.io/nuget/v/Kododo.RunWay)](https://www.nuget.org/packages/Kododo.RunWay) | Core library: DI registration and job scheduling |
| `Kododo.RunWay.Core` | [![NuGet](https://img.shields.io/nuget/v/Kododo.RunWay.Core)](https://www.nuget.org/packages/Kododo.RunWay.Core) | Abstractions and interfaces (for extension authors) |
| `Kododo.RunWay.EntityFramework` | [![NuGet](https://img.shields.io/nuget/v/Kododo.RunWay.EntityFramework)](https://www.nuget.org/packages/Kododo.RunWay.EntityFramework) | EF Core storage foundation (for building custom providers) |
| `Kododo.RunWay.Runner` | [![NuGet](https://img.shields.io/nuget/v/Kododo.RunWay.Runner)](https://www.nuget.org/packages/Kododo.RunWay.Runner) | Background worker that processes jobs |
| `Kododo.RunWay.Dashboard` | [![NuGet](https://img.shields.io/nuget/v/Kododo.RunWay.Dashboard)](https://www.nuget.org/packages/Kododo.RunWay.Dashboard) | Embedded web dashboard |
| `Kododo.RunWay.PostgreSQL` | [![NuGet](https://img.shields.io/nuget/v/Kododo.RunWay.PostgreSQL)](https://www.nuget.org/packages/Kododo.RunWay.PostgreSQL) | PostgreSQL storage provider |
| `Kododo.RunWay.SqlServer` | [![NuGet](https://img.shields.io/nuget/v/Kododo.RunWay.SqlServer)](https://www.nuget.org/packages/Kododo.RunWay.SqlServer) | SQL Server storage provider |

## Quick start

### 1. Install packages

```bash
dotnet add package Kododo.RunWay
dotnet add package Kododo.RunWay.Runner
dotnet add package Kododo.RunWay.PostgreSQL
dotnet add package Kododo.RunWay.Dashboard     # optional
```

### 2. Define a job and its handler

```csharp
public class SendEmailJob
{
    public required string To      { get; set; }
    public required string Subject { get; set; }
}

public class SendEmailJobHandler : IJobHandler<SendEmailJob>
{
    public async Task HandleAsync(SendEmailJob data, CancellationToken stoppingToken)
    {
    }
}
```

### 3. Register RunWay

```csharp
builder.Services.AddRunWay(x =>
{
    x.UsePostgreSQL<AppDbContext>()
     .AddRunner(opts => opts.AddHandlersFromAssembly(typeof(Program).Assembly))
     .AddDashboard();
});
```

### 4. Schedule a job

```csharp
public class OrderService(IScheduler scheduler)
{
    public async Task PlaceOrderAsync(Order order, CancellationToken ct)
    {
        await scheduler
            .Job(new SendEmailJob { To = order.Email, Subject = "Order confirmed" })
            .ScheduleAsync(ct);
    }
}
```

### 5. Mount the dashboard

```csharp
app.UseRunWayDashboard().RequireAuthorization("Admin");  // available at /scheduler
```

---

## Scheduling options

```csharp
await scheduler
    .Job(new SendEmailJob { To = "user@example.com", Subject = "Hello" })
    .WithPriority(10)                          // higher = processed first (default: 0)
    .WithRetryDelaysInSeconds(10, 60, 300)     // retry after 10s, 60s, 5min (default: 0s, 10s, 60s, 10min)
    .WithTimeout(TimeSpan.FromMinutes(5))      // cancel the handler's token after this time (default: 10min)
    .ScheduleAsync(ct);

// Schedule for a future time
await scheduler
    .Job(new ReminderJob { Message = "Don't forget!" })
    .ScheduleAsync(DateTimeOffset.UtcNow.AddHours(2), ct);
```

The timeout is cooperative: when it runs out, the cancellation token passed to the handler is cancelled and the try fails with a timeout. A handler that ignores the token keeps running and holds one of the runner's `ThreadsCount` threads until it returns, so the runner claims fewer jobs at once meanwhile; its result is then saved as usual, unless the job was changed meanwhile (for example failed by maintenance after its runner expired), in which case the result is dropped with a warning in the log. RunWay does not abandon such a handler, since its job would be tried again while the first try still runs. `WithTimeout` takes a time greater than zero, or `Timeout.InfiniteTimeSpan` for no limit; anything longer than about 49.7 days also means no limit. `SchedulerOptions.Timeout` sets the default with the same meaning.

When the host shuts down, the jobs still running get their token cancelled. A job whose handler stops with `OperationCanceledException` goes back to the queue without using one of its retries. The runner waits for its handlers at most for `HeartbeatTimeout` and no longer than the host's shutdown timeout (`HostOptions.ShutdownTimeout`, 30 seconds by default), and then removes its registration. A handler that ignores its token is not waited for after that: its job stays running in the store until maintenance on another runner fails it at its next run, and it is then tried again by its retry delays; whatever the handler does after the process stops is lost.

A job is stored as the type of its object, also when it is passed as a base class or an interface. A handler of a base class or of an interface handles the derived types too: the runner claims every type derived from it that it finds in the application's assemblies, and runs a job with the handler of its own type, or else of the nearest base class, or else of an interface. A derived type in an assembly the application does not reference (a plugin loaded later) is not found and its jobs wait until a runner handles them.

---

## Recurring jobs

Register recurring jobs using standard 5-field cron expressions. Shorthand like `*/5 * * * *` is stored as-is, not expanded.

```csharp
await app.SetRecurrenceAsync("hourly-report", "0 * * * *", new GenerateReportJob { ReportType = "hourly" });

await app.SetRecurrenceAsync("health-check", "*/5 * * * *", new HealthCheckJob());

await app.SetRecurrenceAsync("nightly-cleanup", "0 2 * * *", new CleanupJob(), opts =>
{
    opts.WithTimeout(TimeSpan.FromMinutes(30))
        .WithRetryDelaysInSeconds(60, 300);
});
```

- Safe to call on every startup. It only updates when the expression, data or options changed; a job already waiting for the next occurrence takes the change, a running one keeps its settings and the next one uses the new ones
- A recurrence with no waiting or running job (it stopped, for example after an error) is started again by the call
- Each recurrence is identified by a unique string key
- An invalid cron expression throws `ArgumentException` before anything is stored

---

## Outbox pattern

RunWay supports the outbox pattern: you can enlist job creation in your existing database transaction, guaranteeing atomicity between your business data and the scheduled job.

```csharp
await using var transaction = await db.Database.BeginTransactionAsync();

db.Orders.Add(new Order { ... });
await db.SaveChangesAsync();

// AsTransactional(false): reuse the ambient transaction instead of opening a new one
await scheduler
    .Job(new SendEmailJob { To = "user@example.com", Subject = "Order confirmed" })
    .AsTransactional(false)
    .ScheduleAsync(ct);

// Both the order and the job are committed or rolled back together
await transaction.CommitAsync();
```

For this to work, RunWay has to use your `DbContext`'s connection and transaction. `UsePostgreSQL<AppDbContext>()` (or `UseSqlServer<AppDbContext>()`) does both:

```csharp
x.UsePostgreSQL<AppDbContext>()
```

With `AsTransactional(false)` RunWay writes in your transaction; with `AsTransactional(true)` it would try to open its own, which the database refuses while yours is open.

---

## Runner configuration

```csharp
.AddRunner(opts =>
{
    opts.ThreadsCount      = 4;                                 // parallel processing threads (default: processor count)
    opts.Interval          = TimeSpan.FromSeconds(5);           // polling interval when queue is empty (default: 5s)
    opts.HeartbeatInterval = TimeSpan.FromSeconds(30);          // keep-alive signal interval (default: 30s)
    opts.HeartbeatTimeout  = TimeSpan.FromMinutes(2);           // runner considered offline after this time (default: 2min)
    opts.DeleteSucceededAfterTimeSpan = TimeSpan.FromHours(24); // auto-delete succeeded jobs (default: disabled)
    opts.MaintenanceInterval = TimeSpan.FromMinutes(5);         // how often jobs of lost runners are failed, stopped recurrences restarted and old jobs deleted (default: 5min)
})
```

The intervals must be greater than zero and at most about 24.8 days, and `HeartbeatTimeout` at least twice `HeartbeatInterval`. Wrong options stop the host when it starts. At startup the runner waits for the database, trying to register every few seconds until it succeeds.

Runners agree on time by the clock of the database, not of their machines. A runner that misses its heartbeats for longer than `HeartbeatTimeout` expires: it can no longer claim jobs nor be kept alive, and maintenance on any runner fails its running jobs (they are tried again by their retry delays) and then removes it. When the expired runner notices, it cancels the tokens of the handlers it started, waits for them to return, at most for `HeartbeatTimeout`, and then registers again under a new id. The tokens are cancelled on another thread, so a callback of a token that blocks (for example a database driver cancelling its command) does not hold up the heartbeat; it only keeps its handler from returning. A job stopped this way goes back to the queue without using a retry, unless it was already failed by maintenance. A handler that ignores its token still holds its thread after that, and a warning names its job; the other threads claim jobs under the new id, the process does not claim that job again until the handler returns, and the late result is dropped if the job was failed by maintenance in the meantime.

Delivery is at least once. A job may run twice, for example when a handler ignores its token after its runner expired and the job was already started again elsewhere, or when the process stops before the result is saved. Handlers should be idempotent.

---

## Dashboard

Mount the dashboard in your ASP.NET Core pipeline:

```csharp
// Default path: /scheduler
app.UseRunWayDashboard();

// Custom path
app.UseRunWayDashboard("/jobs/dashboard");

// With authorization
app.UseRunWayDashboard()
   .RequireAuthorization(policy => policy.RequireRole("Admin"));
```

Outside the Development environment the dashboard and its API answer `403` until you decide who may use them: `RequireAuthorization(...)`, `AllowAnonymous()` for a public demo, or a fallback authorization policy. A dashboard nobody decided on is reported in the log at startup.

The dashboard runs in [Way.Shell](https://github.com/kododo-dev/WayShell), the UI shell shared by the Kododo Way libraries: the layout, theme, language and session handling come from the shell, and with other Ways in the same app it can also be opened from the shell's panel (`app.UseWayShell("/admin")`). Configure the shell's title, links and user with `services.AddWayShell(o => ...)`.

The dashboard shows job counts by status, a list for each status (waiting jobs also by type and for the next hour), the tries of each job with their errors, recurring jobs with their next runs and today's plan, and runner health.

![Dashboard overview](src/docs/screenshots/01-dashboard.png)

![Jobs list](src/docs/screenshots/02-jobs.png)

![Job details](src/docs/screenshots/03-job.png)

---

## Upgrading the database

The provider packages bring EF Core migrations, applied by `InitializeRunWayDatabaseAsync`. The migration of 4.0.0 creates two indexes on the `jobs` table and drops the index on `status` alone. Creating an index blocks writes to the table while it is built, so on a large table apply it at a quiet time, or create the indexes beforehand by hand (`CREATE INDEX CONCURRENTLY` in PostgreSQL, `ONLINE = ON` in SQL Server editions that support it) under the same names.

---

## Breaking changes in 4.0.0

- A job is stored as the type of its object, also when it is passed as a concrete base class. A runner needs a handler of that type, of a base class or of an interface; see [Scheduling options](#scheduling-options). Jobs stored by 3.x keep their stored type.
- `IRunnerStore` (and so `IStore`): `RegisterRunnerAsync` and `KeepAliveAsync` take the timeout as a `TimeSpan` instead of an expiry time, and the store computes the expiry by its own clock. `KeepAliveAsync` returns `false` for an expired runner. `RemoveRunnerAsync` expires a runner that jobs still point at instead of removing it, and the new `RemoveLostRunnerAsync` removes an expired runner without jobs. The new `JobsFilter.ExcludedIds` leaves out the jobs with the given ids. Custom stores have to implement these.
- `IJobStore` (and so `IStore`) has new methods for the dashboard: `GetCountByTypeAsync`, `GetCountsByPeriodAsync` and `GetLastErrorsAsync`, and `JobsFilter` has the new `ScheduledAfter`. Custom stores have to implement them; a store that ignores `ScheduledAfter` shows too many jobs in the summary of pending jobs.
- `Runner` has a constructor that takes its `RunnerStatus`, and an `ExpiresAt` property. `GetAllRunnersAsync` sets the status by the clock of the store.
- `JobRunnerOptions` are validated when the host starts. Intervals longer than about 24.8 days are refused.
- A runner whose registration expired cancels its running handlers and registers again once they return, or after `HeartbeatTimeout` if some of them ignore the token. The result of a handler is dropped, with a warning in the log, when its job was changed meanwhile, for example failed by maintenance.
- When the host shuts down, the runner waits for its handlers at most for `HeartbeatTimeout` and the host's shutdown timeout, and then removes its registration even if a handler still runs.
- A new migration changes the indexes of the `jobs` table; see [Upgrading the database](#upgrading-the-database).

---

## Requirements

- .NET 10 or later
- A storage provider: PostgreSQL 12 or later, or SQL Server 2016 or later (incl. Azure SQL Database)

## License

[MIT](LICENSE)
