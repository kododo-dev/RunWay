# Kododo.RunWay.Dashboard

Embedded web dashboard for [Kododo.RunWay](https://www.nuget.org/packages/Kododo.RunWay). Inspect job statuses, audit timelines, and runner health directly from your ASP.NET Core application, without a separate deployment.

## Install

```bash
dotnet add package Kododo.RunWay
dotnet add package Kododo.RunWay.Dashboard
```

## Setup

```csharp
builder.Services.AddRunWay(x =>
{
    x.UsePostgreSQL(...)
     .AddDashboard();   // registers the API handlers and Way.Shell
});

app.UseRunWayDashboard();  // mounts dashboard at /scheduler
```

## Custom path

```csharp
app.UseRunWayDashboard("/jobs/dashboard");
```

## Authorization

`UseRunWayDashboard()` returns a `RouteGroupBuilder`. Outside the Development environment the dashboard answers `403` until you decide who may use it:

```csharp
app.UseRunWayDashboard()
   .RequireAuthorization(policy => policy.RequireRole("Admin"));

app.UseRunWayDashboard().AllowAnonymous();   // a public demo
```

## Way.Shell

The dashboard runs in [Kododo.Way.Shell](https://www.nuget.org/packages/Kododo.Way.Shell): the layout, theme, language and session handling come from the shell. Configure the title, links and user with `services.AddWayShell(o => ...)`, and add `app.UseWayShell("/admin")` for one panel with every Way in the app.

## Features

- Job counts by status and a list for each status, with pagination
- Waiting jobs by time, by type and as a chart of the next hour
- The tries of each job with their errors, and requeueing of failed jobs
- Recurring jobs with their cron rule, next runs, today's plan and past runs
- Runners with their health, last heartbeat and running jobs

## Links

- Source: https://github.com/kododo-dev/RunWay
