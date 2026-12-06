using Kododo.Reiho.AspNetCore.API;
using Kododo.RunWay.Core.Recurrences;
using Kododo.RunWay.Core.Store;
using Kododo.RunWay.Core.Store.Queries;

namespace Kododo.RunWay.Dashboard.API.Recurrences.GetRecurrences;

internal sealed class GetRecurrencesHandler(IRecurrenceStore recurrenceStore, IRecurrenceCalculator calculator)
    : IRequestHandler<GetRecurrences, PagedResult<RecurrenceDto>>
{
    public async Task<PagedResult<RecurrenceDto>> HandleAsync(GetRecurrences request, CancellationToken stoppingToken)
    {
        RecurrenceDto.CheckDayStart(request.DayStart);
        var pagination = new Pagination(request.Page);
        var result = await recurrenceStore.GetRecurrencesAsync(pagination, stoppingToken);
        
        var totalPages = (int)Math.Ceiling((double)result.TotalItems / pagination.PageSize);
        var items = result.Items.Select(x => RecurrenceDto.FromRecurrence(x, calculator, request.DayStart)).ToArray();
        return new PagedResult<RecurrenceDto>(items, result.TotalItems, totalPages, pagination.PageSize);
    }
}