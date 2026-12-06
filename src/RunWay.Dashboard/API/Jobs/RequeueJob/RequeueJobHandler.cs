using Kododo.Reiho.AspNetCore.API;
using Kododo.RunWay.Core.Jobs;
using Kododo.RunWay.Core.Store;

namespace Kododo.RunWay.Dashboard.API.Jobs.RequeueJob;

internal sealed class RequeueJobHandler(IStore store) : IRequestHandler<RequeueJob>
{
    public async Task HandleAsync(RequeueJob request, CancellationToken cancellationToken)
    {
        var id = new JobId(request.Id);
        var job = await store.FindAsync(id, cancellationToken)
                  ?? throw RequestException.NotFound($"Job {request.Id} does not exist.");
        if (job.Status != JobStatus.Failed)
            throw RequestException.Conflict($"Job {request.Id} has not failed.");

        job.Requeue();
        try
        {
            await store.UpdateAsync(job, cancellationToken);
        }
        catch (Exception ex) when (store.IsConcurrencyException(ex))
        {
            throw RequestException.Conflict($"Job {request.Id} was changed meanwhile.");
        }
    }
}
