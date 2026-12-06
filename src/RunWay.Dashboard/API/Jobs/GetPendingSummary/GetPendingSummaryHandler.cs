using Kododo.Reiho.AspNetCore.API;
using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;

namespace Kododo.RunWay.Dashboard.API.Jobs.GetPendingSummary;

internal sealed class GetPendingSummaryHandler(IJobStore store) : IRequestHandler<GetPendingSummary, PendingSummary>
{
    private const int Periods = 12;
    private const int NextCount = 4;
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(5);

    public async Task<PendingSummary> HandleAsync(GetPendingSummary request, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        JobsFilter Waiting(DateTimeOffset? until = null) => new() { Statuses = [JobStatus.Scheduled], MaxScheduledAt = until };

        var all = await store.GetCountByTypeAsync(Waiting(), cancellationToken);
        var due = (await store.GetCountByTypeAsync(Waiting(now), cancellationToken)).ToDictionary(x => x.Type);
        var bounds = Enumerable.Range(0, Periods + 1).Select(i => now + Period * i).ToArray();
        var nextHour = await store.GetCountsByPeriodAsync(Waiting(), bounds, cancellationToken);
        var next = await store.GetManyAsync(new JobsQuery
        {
            Filter = new JobsFilter { Statuses = [JobStatus.Scheduled], ScheduledAfter = now },
            Sorting = [new JobsSorting(JobSortingField.ScheduledAt), new JobsSorting(JobSortingField.Priority, false)],
            Pagination = new Pagination(1, NextCount),
        }, cancellationToken);

        var byType = all
            .Select(x => new PendingType(
                JobType.FromFullTypeName(x.Type),
                x.Count,
                due.TryGetValue(x.Type, out var d) ? d.Count : 0,
                x.FirstScheduledAt.UtcDateTime,
                x.LastScheduledAt.UtcDateTime))
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.FirstAt)
            .ToArray();

        return new PendingSummary(
            now.UtcDateTime,
            due.Values.Sum(x => x.Count),
            due.Count == 0 ? null : due.Values.Min(x => x.FirstScheduledAt).UtcDateTime,
            nextHour.ToArray(),
            all.Sum(x => x.Count),
            byType,
            next.Items.Select(JobListItem.FromJob).ToArray());
    }
}
