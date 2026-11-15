using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Reports;

/// <summary>Périodes des pages de suivi (§12.3, §16) : semaine (lundi à dimanche), mois civil, année civile ou période personnalisée.</summary>
public enum ReportPeriodKind
{
    Week = 0,
    Month = 1,
    Year = 2,
    Custom = 3,
}

/// <summary>Calcul des périodes de suivi ; une période personnalisée ne se déplace pas.</summary>
public static class ReportPeriods
{
    public static DatePeriod Containing(ReportPeriodKind kind, DateOnly date) => kind switch
    {
        ReportPeriodKind.Week => CalendarPeriods.WeekContaining(date),
        ReportPeriodKind.Month => CalendarPeriods.MonthContaining(date),
        ReportPeriodKind.Year => new DatePeriod(new DateOnly(date.Year, 1, 1), new DateOnly(date.Year, 12, 31)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Une période personnalisée n'a pas de période « contenant » une date."),
    };

    /// <summary>La période précédente du même genre, ou <c>null</c> avant l'an 1.</summary>
    public static DatePeriod? Previous(ReportPeriodKind kind, DatePeriod period) =>
        period.Start == DateOnly.MinValue ? null : Containing(kind, period.Start.AddDays(-1));

    /// <summary>La période suivante du même genre, ou <c>null</c> après l'an 9999.</summary>
    public static DatePeriod? Next(ReportPeriodKind kind, DatePeriod period) =>
        period.End == DateOnly.MaxValue ? null : Containing(kind, period.End.AddDays(1));

    /// <summary>
    /// Les <paramref name="count"/> périodes du même genre qui précèdent <paramref name="period"/> (la plus récente d'abord), sans remonter avant la
    /// période qui contient <paramref name="historyStart"/>.
    /// </summary>
    public static IReadOnlyList<DatePeriod> PreviousPeriods(ReportPeriodKind kind, DatePeriod period, int count, DateOnly historyStart)
    {
        var list = new List<DatePeriod>();
        var current = period;
        while (list.Count < count && Previous(kind, current) is { } previous && previous.End >= historyStart)
        {
            list.Add(previous);
            current = previous;
        }

        return list;
    }
}
