# Kododo.RunWay.PostgreSQL

PostgreSQL storage provider for [Kododo.RunWay](https://www.nuget.org/packages/Kododo.RunWay). Without a storage provider, RunWay has nowhere to keep jobs and runner state.

## Install

```bash
dotnet add package Kododo.RunWay
dotnet add package Kododo.RunWay.PostgreSQL
```

## Setup

Use your application's `DbContext`: RunWay shares its connection and, when it has one, its current transaction, so jobs scheduled with `AsTransactional(false)` commit or roll back with your data (the outbox pattern):

```csharp
builder.Services.AddRunWay(x =>
{
    x.UsePostgreSQL<AppDbContext>();
});
```

Or provide a connection of its own:

```csharp
builder.Services.AddRunWay(x =>
{
    x.UsePostgreSQL(_ => new NpgsqlConnection(connectionString));
});
```

## Schema initialization

Call `InitializeRunWayDatabaseAsync` on startup to apply migrations:

```csharp
await app.InitializeRunWayDatabaseAsync();
```

It applies the pending EF Core migrations and is safe to call on every startup.

## Requirements

- PostgreSQL 12 or later
- The database user needs `CREATE` privileges on first run

## Links

- Source: https://github.com/kododo-dev/RunWay
