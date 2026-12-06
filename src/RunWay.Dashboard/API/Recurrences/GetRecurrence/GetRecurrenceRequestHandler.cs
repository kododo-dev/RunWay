using Kododo.Reiho.AspNetCore.API;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Store;

namespace Kododo.RunWay.Dashboard.API.Recurrences.GetRecurrence;

internal sealed class GetRecurrenceRequestHandler(IRecurrenceStore store, IRecurrenceCalculator calculator) : IRequestHandler<GetRecurrence, RecurrenceDto>
{
    public async Task<RecurrenceDto> HandleAsync(GetRecurrence request, CancellationToken cancellationToken)
    {
        RecurrenceDto.CheckDayStart(request.DayStart);
        var recurrence = await store.FindRecurrenceAsync(new RecurrenceId(request.Id), cancellationToken)
                         ?? throw RequestException.NotFound($"Recurrence {request.Id} does not exist.");
        return RecurrenceDto.FromRecurrence(recurrence, calculator, request.DayStart);
    }
}