namespace Kododo.RunWay.Core.Store.Queries;

/// <summary>How many jobs of a type match a filter, and when the first and the last of them is scheduled.</summary>
public sealed record JobTypeCount(string Type, int Count, DateTimeOffset FirstScheduledAt, DateTimeOffset LastScheduledAt);
