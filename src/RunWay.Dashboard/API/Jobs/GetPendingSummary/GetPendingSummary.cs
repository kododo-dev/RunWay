using Kododo.Reiho.AspNetCore.API;

namespace Kododo.RunWay.Dashboard.API.Jobs.GetPendingSummary;

internal sealed record GetPendingSummary : IRequest<PendingSummary>;

// NextHour: jobs in each of the twelve five-minute periods after Now. Next: the first jobs after Now.
internal sealed record PendingSummary(
    DateTime Now,
    int Due,
    DateTime? OldestDueAt,
    int[] NextHour,
    int Total,
    PendingType[] ByType,
    JobListItem[] Next);

internal sealed record PendingType(JobType Type, int Count, int Due, DateTime FirstAt, DateTime LastAt);
