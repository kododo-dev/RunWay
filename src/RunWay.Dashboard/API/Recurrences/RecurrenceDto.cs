using Kododo.Reiho.AspNetCore.API;
using Kododo.RunWay.Core.Recurrences;

namespace Kododo.RunWay.Dashboard.API.Recurrences;

internal sealed record RecurrenceDto(
    string Id,
    string Rule,
    JobType Type,
    string Data,
    DateTime[] NextRuns,
    int[] DayRuns)
{
    private const int NextRunsCount = 5;

    // Outside these years the end of the day, or the moment before it starts, cannot be represented.
    public static void CheckDayStart(DateTimeOffset? dayStart)
    {
        if (dayStart is { UtcDateTime.Year: <= 1 or >= 9999 })
            throw RequestException.Invalid("DayStart", "The day start is out of range.");
    }

    // DayRuns are minutes from dayStart, the start of the viewer's day.
    public static RecurrenceDto FromRecurrence(Recurrence x, IRecurrenceCalculator calculator, DateTimeOffset? dayStart)
    {
        return new RecurrenceDto(
            x.Id.Value,
            x.Rule,
            JobType.FromFullTypeName(x.Data.Type),
            x.Data.Data,
            Occurrences(calculator, x.Rule, DateTimeOffset.UtcNow)
                .Take(NextRunsCount)
                .Select(o => o.UtcDateTime)
                .ToArray(),
            dayStart is not { } start ? [] : Occurrences(calculator, x.Rule, start.AddTicks(-1))
                .TakeWhile(o => o < start.AddDays(1))
                .Select(o => (int)(o - start).TotalMinutes)
                .ToArray());
    }

    private static IEnumerable<DateTimeOffset> Occurrences(IRecurrenceCalculator calculator, string rule, DateTimeOffset from)
    {
        while (true)
        {
            // NCrontab returns DateTime.MaxValue when there is no next occurrence.
            from = calculator.CalculateNextOccurrence(rule, from);
            if (from.Year >= DateTime.MaxValue.Year) yield break;
            yield return from;
        }
    }
}
