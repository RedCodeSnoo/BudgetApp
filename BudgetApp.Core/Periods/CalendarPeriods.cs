namespace BudgetApp.Core.Periods;

/// <summary>
/// Périodes du calendrier : semaine du lundi au dimanche et mois civil (cahier des charges §11.1).
/// Les calculs partent d'une date fournie par l'appelant : aucune horloge n'est lue ici.
/// </summary>
public static class CalendarPeriods
{
    /// <summary>
    /// Semaine du lundi au dimanche qui contient la date. Lève une <see cref="ArgumentOutOfRangeException"/>
    /// (paramètre « date ») si la semaine complète sort des dates représentables.
    /// </summary>
    public static DatePeriod WeekContaining(DateOnly date)
    {
        // DayOfWeek vaut 0 pour le dimanche et 6 pour le samedi : le nombre de jours écoulés depuis le lundi vaut (valeur + 6) modulo 7.
        var daysSinceMonday = ((int)date.DayOfWeek + 6) % 7;
        var startNumber = date.DayNumber - daysSinceMonday;
        var endNumber = startNumber + 6;

        if (startNumber < DateOnly.MinValue.DayNumber || endNumber > DateOnly.MaxValue.DayNumber)
            throw new ArgumentOutOfRangeException(nameof(date), date, "La semaine complète de cette date sort des dates représentables.");

        return new DatePeriod(DateOnly.FromDayNumber(startNumber), DateOnly.FromDayNumber(endNumber));
    }

    /// <summary>Mois civil qui contient la date, du premier au dernier jour.</summary>
    public static DatePeriod MonthContaining(DateOnly date)
    {
        var first = new DateOnly(date.Year, date.Month, 1);
        var last = new DateOnly(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month));

        return new DatePeriod(first, last);
    }
}
