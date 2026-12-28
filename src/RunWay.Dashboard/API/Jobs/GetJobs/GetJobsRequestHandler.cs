using Kododo.Reiho.AspNetCore.API;
using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;
using Kododo.RunWay.Dashboard.Utils;

namespace Kododo.RunWay.Dashboard.API.Jobs.GetJobs;

internal sealed class GetJobsRequestHandler(IJobStore store) : IRequestHandler<GetJobs, PagedResult<JobListItem>>
{
    private const int PageSize = 20;

    public async Task<PagedResult<JobListItem>> HandleAsync(GetJobs request, CancellationToken cancellationToken)
    {
        var (jobs, total) = request.Category == JobCategory.Pending
            ? await GetPendingAsync(request.Page, cancellationToken)
            : await GetCategoryAsync(request.Category, request.Page, cancellationToken);

        var items = jobs.Select(JobListItem.FromJob).ToArray();
        if (request.Category == JobCategory.Failed && items.Length > 0)
        {
            var errors = await store.GetLastErrorsAsync(jobs.Select(x => x.Id).ToArray(), cancellationToken);
            items = items
                .Select(x => errors.TryGetValue(new JobId(x.Id), out var error) ? x with { Error = error.Split('\n', 2)[0].Trim() } : x)
                .ToArray();
        }

        var totalPages = (int)Math.Ceiling((double)total / PageSize);
        return new PagedResult<JobListItem>(items, total, totalPages, PageSize);
    }

    private async Task<(IReadOnlyCollection<Job> Jobs, int Total)> GetCategoryAsync(JobCategory category, int page, CancellationToken cancellationToken)
    {
        var result = await store.GetManyAsync(PrepareQuery(category).ToMany(page), cancellationToken);
        return (result.Items, result.TotalItems);
    }

    // In the order the runners take them: the due jobs by priority, then the later ones by time.
    private async Task<(IReadOnlyCollection<Job> Jobs, int Total)> GetPendingAsync(int page, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var due = new JobsFilter { Statuses = [JobStatus.Scheduled], MaxScheduledAt = now };
        var later = new JobsFilter { Statuses = [JobStatus.Scheduled], ScheduledAfter = now };
        var dueCount = await store.GetCountAsync(due, cancellationToken);
        var laterCount = await store.GetCountAsync(later, cancellationToken);

        var offset = new Pagination(Math.Max(page, 1), PageSize).Offset;
        if (offset >= (long)dueCount + laterCount) return ([], dueCount + laterCount);
        var start = (int)offset;
        var jobs = new List<Job>();
        if (start < dueCount)
        {
            jobs.AddRange(await GetRangeAsync(due, [new JobsSorting(JobSortingField.Priority, false), new JobsSorting(JobSortingField.ScheduledAt)],
                start, Math.Min(PageSize, dueCount - start), cancellationToken));
        }

        if (jobs.Count < PageSize && laterCount > 0)
        {
            jobs.AddRange(await GetRangeAsync(later, [new JobsSorting(JobSortingField.ScheduledAt), new JobsSorting(JobSortingField.Priority, false)],
                Math.Max(start - dueCount, 0), PageSize - jobs.Count, cancellationToken));
        }

        return (jobs, dueCount + laterCount);
    }

    private async Task<IEnumerable<Job>> GetRangeAsync(JobsFilter filter, JobsSorting[] sorting, int offset, int count, CancellationToken cancellationToken)
    {
        // The store pages by page number, so the range is cut from the one or two pages of its size that cover it.
        var first = offset / count + 1;
        var jobs = new List<Job>();
        for (var page = first; page <= first + 1 && jobs.Count < offset - (first - 1) * count + count; page++)
        {
            var result = await store.GetManyAsync(new JobsQuery { Filter = filter, Sorting = sorting, Pagination = new Pagination(page, count) }, cancellationToken);
            jobs.AddRange(result.Items);
            if (result.Items.Count < count) break;
        }

        return jobs.Skip(offset - (first - 1) * count).Take(count);
    }

    private static Query PrepareQuery(JobCategory category)
    {
        var query = new Query();
        switch (category)
        {
            case JobCategory.Running:
                return query
                    .WhereStatus(JobStatus.Running)
                    .OrderByDescending(JobSortingField.ModifiedAt);
            
            case JobCategory.Retrying:
                return query
                    .WhereStatus(JobStatus.Scheduled, JobStatus.Running)
                    .WhereMinRetriesCount(1)
                    .OrderByDescending(JobSortingField.Status)
                    .OrderByDescending(JobSortingField.Priority)
                    .OrderBy(JobSortingField.ScheduledAt);
            
            case JobCategory.Succeeded:
                return query
                    .WhereStatus(JobStatus.Succeeded)
                    .OrderByDescending(JobSortingField.ModifiedAt);
            
            case JobCategory.Failed:
                return query
                    .WhereStatus(JobStatus.Failed)
                    .OrderByDescending(JobSortingField.ModifiedAt);
            
            default:
                throw new ArgumentOutOfRangeException(nameof(category), category, null);
        }
    }
}