using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Recurrences;

/// <summary>
/// Calendrier d'une série (§8.5.2) : l'occurrence n° k (k = 0, 1, 2…) tombe à la date de début plus k fois la périodicité, calculée depuis la
/// date de début et non de proche en proche, donc sans dérive. Pour les mois et les années, le jour de la date de début est conservé ; s'il
/// n'existe pas dans le mois visé, l'occurrence tombe le dernier jour de ce mois (point 6) : une série du 31 tombe le 30 avril puis le 31 mai,
/// une série annuelle du 29 février tombe le 28 février les années non bissextiles. Les dates sont des dates calendaires, sans heure.
/// La date de début est la première occurrence ; la date de fin, si elle existe, est incluse.
/// </summary>
public static class SeriesSchedule
{
    /// <summary>La date de l'occurrence n° <paramref name="index"/>, ou <c>null</c> si elle sort des dates représentables.</summary>
    public static DateOnly? DateAt(DateOnly start, Recurrence recurrence, long index)
    {
        ArgumentNullException.ThrowIfNull(recurrence);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        if (!recurrence.IsValid)
            throw new ArgumentException("Périodicité non valide.", nameof(recurrence));

        var steps = (Int128)index * recurrence.Interval;
        switch (recurrence.Unit)
        {
            case RecurrenceUnit.Day:
            case RecurrenceUnit.Week:
                var days = recurrence.Unit == RecurrenceUnit.Day ? steps : steps * 7;
                var number = start.DayNumber + days;
                return number > DateOnly.MaxValue.DayNumber ? null : DateOnly.FromDayNumber((int)number);

            case RecurrenceUnit.Month:
            case RecurrenceUnit.Year:
                var months = recurrence.Unit == RecurrenceUnit.Month ? steps : steps * 12;
                var total = (Int128)start.Year * 12 + (start.Month - 1) + months;
                var year = total / 12;
                if (year > DateOnly.MaxValue.Year)
                    return null;
                return MonthDays.DateOrLastDay((int)year, (int)(total % 12) + 1, start.Day);

            default:
                throw new ArgumentOutOfRangeException(nameof(recurrence));
        }
    }

    /// <summary>
    /// Les dates d'occurrence comprises entre <paramref name="from"/> et <paramref name="to"/> (incluses), bornées par la date de début et la
    /// date de fin éventuelle de la série, dans l'ordre chronologique.
    /// </summary>
    public static IEnumerable<DateOnly> Between(DateOnly start, DateOnly? end, Recurrence recurrence, DateOnly from, DateOnly to)
    {
        ArgumentNullException.ThrowIfNull(recurrence);
        var last = end is { } e && e < to ? e : to;
        if (last < start || last < from)
            yield break;

        for (long index = FirstIndexNotBefore(start, recurrence, from); ; index++)
        {
            var date = DateAt(start, recurrence, index);
            if (date is not { } value || value > last)
                yield break;
            if (value >= from)
                yield return value;
        }
    }

    // Saute directement près de la première occurrence utile, pour ne pas parcourir des années d'occurrences quotidiennes passées.
    private static long FirstIndexNotBefore(DateOnly start, Recurrence recurrence, DateOnly from)
    {
        if (from <= start)
            return 0;

        long estimate = recurrence.Unit switch
        {
            RecurrenceUnit.Day => (from.DayNumber - start.DayNumber) / recurrence.Interval,
            RecurrenceUnit.Week => (from.DayNumber - start.DayNumber) / (7L * recurrence.Interval),
            RecurrenceUnit.Month => ((from.Year - start.Year) * 12L + from.Month - start.Month) / recurrence.Interval,
            _ => (from.Year - start.Year) / (long)recurrence.Interval,
        };

        // Prudence : on recule d'un pas pour ne jamais sauter une occurrence (fins de mois raccourcies).
        return Math.Max(0, estimate - 1);
    }

    /// <summary>Texte de la périodicité : « Tous les mois », « Toutes les 2 semaines », « Tous les 3 mois (trimestrielle) »…</summary>
    public static string Describe(Recurrence recurrence)
    {
        ArgumentNullException.ThrowIfNull(recurrence);
        var n = recurrence.Interval;
        return recurrence.Unit switch
        {
            RecurrenceUnit.Day => n == 1 ? "Tous les jours" : $"Tous les {n} jours",
            RecurrenceUnit.Week => n == 1 ? "Toutes les semaines" : $"Toutes les {n} semaines",
            RecurrenceUnit.Month => n == 1 ? "Tous les mois" : n == 3 ? "Tous les 3 mois (trimestrielle)" : $"Tous les {n} mois",
            RecurrenceUnit.Year => n == 1 ? "Tous les ans" : $"Tous les {n} ans",
            _ => "Périodicité inconnue",
        };
    }
}
