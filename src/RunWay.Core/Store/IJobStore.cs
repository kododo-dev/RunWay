using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Store.Queries;

namespace Kododo.RunWay.Core.Store;

public interface IJobStore
{
    Task<Job> CreateAsync(Job job, CancellationToken stoppingToken);
    
    Task<Job> UpdateAsync(Job job, CancellationToken stoppingToken);
    
    Task<Job?> GetOneOrDefaultAsync(JobQuery query, CancellationToken stoppingToken);
    
    Task<PagedResult<Job>> GetManyAsync(JobsQuery query, CancellationToken stoppingToken);

    Task<int> GetCountAsync(JobsFilter filter, CancellationToken stoppingToken);

    /// <summary>The jobs that match the filter, counted by type, with their first and last scheduled time.</summary>
    Task<IReadOnlyCollection<JobTypeCount>> GetCountByTypeAsync(JobsFilter filter, CancellationToken stoppingToken);

    /// <summary>
    /// The jobs that match the filter, counted per period: item <c>i</c> counts those scheduled after <c>bounds[i]</c>
    /// and at or before <c>bounds[i + 1]</c>. The bounds are ascending.
    /// </summary>
    Task<IReadOnlyList<int>> GetCountsByPeriodAsync(JobsFilter filter, IReadOnlyList<DateTimeOffset> bounds, CancellationToken stoppingToken);

    /// <summary>The details of the latest failure of each of the jobs that has failed.</summary>
    Task<IReadOnlyDictionary<JobId, string>> GetLastErrorsAsync(IReadOnlyCollection<JobId> jobIds, CancellationToken stoppingToken);
    
    Task<Job?> FindAsync(JobId jobId, CancellationToken stoppingToken);

    /// <exception cref="KeyNotFoundException">There is no such job.</exception>
    Task<JobDetails> GetDetailsAsync(JobId jobId, CancellationToken stoppingToken);

    Task DeleteAsync(JobsFilter filter, CancellationToken stoppingToken);
}