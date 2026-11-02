namespace BudgetApp.Core.Periods;

/// <summary>
/// Jours d'un mois du calendrier. Règle validée (cahier des charges §8.5.2, décision 6) : un jour absent du mois
/// tombe le dernier jour de ce mois. Cette classe ne calcule que cela, pas de dates de répétition.
/// </summary>
public static class MonthDays
{
    private const int MaxDayOfMonth = 31;

    /// <summary>
    /// Nombre de jours du mois (28 à 31, février selon l'année bissextile).
    /// Lève une <see cref="ArgumentOutOfRangeException"/> si l'année n'est pas comprise entre 1 et 9999 ou le mois entre 1 et 12.
    /// </summary>
    public static int LastDay(int year, int month)
    {
        if (year < DateOnly.MinValue.Year || year > DateOnly.MaxValue.Year)
            throw new ArgumentOutOfRangeException(nameof(year), year, "L'année doit être comprise entre 1 et 9999.");

        if (month < 1 || month > 12)
            throw new ArgumentOutOfRangeException(nameof(month), month, "Le mois doit être compris entre 1 et 12.");

        return DateTime.DaysInMonth(year, month);
    }

    /// <summary>
    /// Date du jour demandé dans le mois ; si le mois ne contient pas ce jour, dernier jour du mois.
    /// Lève une <see cref="ArgumentOutOfRangeException"/> si l'année, le mois ou le jour (1 à 31) est hors limites.
    /// </summary>
    public static DateOnly DateOrLastDay(int year, int month, int day)
    {
        var lastDay = LastDay(year, month);

        if (day < 1 || day > MaxDayOfMonth)
            throw new ArgumentOutOfRangeException(nameof(day), day, "Le jour doit être compris entre 1 et 31.");

        return new DateOnly(year, month, Math.Min(day, lastDay));
    }
}
