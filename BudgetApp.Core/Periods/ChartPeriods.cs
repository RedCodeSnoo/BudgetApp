namespace BudgetApp.Core.Periods;

/// <summary>Pas d'un graphique (demande de l'utilisateur du 2026-12-04) : jour, semaine du lundi au dimanche, mois civil ou année civile.</summary>
public enum ChartGranularity
{
    Day,
    Week,
    Month,
    Year,
}

/// <summary>
/// Périodes des graphiques ouverts en grand sur la page Statistiques : la période d'un pas qui contient une date, la période voisine, et une suite
/// de périodes consécutives qui finit par une date. Les semaines vont du lundi au dimanche, les mois et les années sont civils.
/// </summary>
public static class ChartPeriods
{
    /// <summary>Nombre de périodes montrées par défaut dans une évolution : 14 jours, 12 semaines, 12 mois ou 5 ans.</summary>
    public static int DefaultCount(ChartGranularity granularity) => granularity switch
    {
        ChartGranularity.Day => 14,
        ChartGranularity.Week => 12,
        ChartGranularity.Month => 12,
        _ => 5,
    };

    public static DatePeriod Containing(ChartGranularity granularity, DateOnly date) => granularity switch
    {
        ChartGranularity.Day => new DatePeriod(date, date),
        ChartGranularity.Week => CalendarPeriods.WeekContaining(date),
        ChartGranularity.Month => CalendarPeriods.MonthContaining(date),
        _ => new DatePeriod(new DateOnly(date.Year, 1, 1), new DateOnly(date.Year, 12, 31)),
    };

    /// <summary>La période décalée de <paramref name="steps"/> pas (négatif : vers le passé). Reste bornée au calendrier (an 1 à 9999).</summary>
    public static DatePeriod Shift(ChartGranularity granularity, DatePeriod period, int steps)
    {
        var current = period;
        for (var i = 0; i < Math.Abs(steps); i++)
        {
            if (steps > 0)
            {
                if (current.End == DateOnly.MaxValue)
                    break;
                current = Containing(granularity, current.End.AddDays(1));
            }
            else
            {
                if (current.Start == DateOnly.MinValue)
                    break;
                current = Containing(granularity, current.Start.AddDays(-1));
            }
        }

        return current;
    }

    /// <summary>Les <paramref name="count"/> périodes consécutives qui finissent par celle qui contient <paramref name="last"/>, de la plus ancienne à la plus récente.</summary>
    public static IReadOnlyList<DatePeriod> Window(ChartGranularity granularity, DateOnly last, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var periods = new List<DatePeriod> { Containing(granularity, last) };
        while (periods.Count < count && periods[0].Start != DateOnly.MinValue)
            periods.Insert(0, Containing(granularity, periods[0].Start.AddDays(-1)));
        return periods;
    }
}
