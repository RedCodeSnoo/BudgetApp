using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Recurrences;

public enum CalendarEntryKind
{
    /// <summary>Occurrence d'une série déjà générée : une opération effective existe.</summary>
    Generated,

    /// <summary>Occurrence future d'une série active, calculée (aucune opération n'existe encore).</summary>
    Upcoming,

    /// <summary>Opération prévue saisie à la main (datée après aujourd'hui), hors série.</summary>
    Planned,
}

/// <summary>Une échéance du calendrier : date, libellé, montant positif, type, catégorie, compte, série d'origine éventuelle.</summary>
public sealed record CalendarEntry(
    DateOnly Date, string Description, Money Amount, OperationType Type, long? CategoryId, long AccountId, long? SeriesId, CalendarEntryKind Kind);

/// <summary>Un abonnement : une série de dépenses active, son coût sur les douze prochains mois, son coût mensuel moyen et sa prochaine échéance.</summary>
public sealed record SubscriptionLine(Series Series, int OccurrencesPerYear, Money PerYear, Money PerMonth, DateOnly? Next);

/// <summary>Totaux d'un mois du calendrier : sorties (dépenses) et entrées (revenus) ; les virements entre comptes ne sont ni l'un ni l'autre.</summary>
public sealed record CalendarTotals(Money Expenses, Money Income, int TransferCount);

public sealed record SubscriptionSummary(IReadOnlyList<SubscriptionLine> Lines, Money PerYear, Money PerMonth);

/// <summary>
/// Calendrier des prélèvements et échéances (demande de l'utilisateur du 2026-11-25) et récapitulatif des abonnements. Une occurrence n'est jamais
/// comptée deux fois : une occurrence passée n'existe que sous forme d'opération générée, une occurrence future n'existe que sous forme calculée
/// (les séries ne génèrent jamais d'opération après aujourd'hui).
/// </summary>
public static class BillsCalendar
{
    public static IReadOnlyList<CalendarEntry> Month(
        DatePeriod month,
        IEnumerable<Series> series,
        IEnumerable<Operation> operations,
        IReadOnlyDictionary<long, long> generatedSeriesOf,
        DateOnly today,
        IReadOnlySet<long> archivedAccounts)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(generatedSeriesOf);
        ArgumentNullException.ThrowIfNull(archivedAccounts);

        var entries = new List<CalendarEntry>();
        foreach (var operation in operations)
        {
            if (!month.Contains(operation.Date) || operation.AccountId is not { } account || operation.Type == OperationType.Adjustment)
                continue;
            if (generatedSeriesOf.TryGetValue(operation.Id, out var seriesId))
                entries.Add(new CalendarEntry(operation.Date, operation.Description, operation.Amount, operation.Type, operation.CategoryId, account, seriesId,
                    operation.Date <= today ? CalendarEntryKind.Generated : CalendarEntryKind.Planned));
            else if (operation.Date > today)
                entries.Add(new CalendarEntry(operation.Date, operation.Description, operation.Amount, operation.Type, operation.CategoryId, account, null, CalendarEntryKind.Planned));
        }

        if (month.End > today)
        {
            foreach (var item in series)
            {
                var archived = archivedAccounts.Contains(item.AccountId)
                    || (item.DestinationAccountId is { } destination && archivedAccounts.Contains(destination));
                foreach (var date in SeriesRules.Upcoming(item, today, month.End, archived))
                {
                    if (month.Contains(date))
                        entries.Add(new CalendarEntry(date, item.Description, item.Amount, item.Type, item.CategoryId, item.AccountId, item.Id, CalendarEntryKind.Upcoming));
                }
            }
        }

        return entries.OrderBy(e => e.Date).ThenBy(e => e.Type).ThenByDescending(e => e.Amount.Cents).ThenBy(e => e.Description, StringComparer.CurrentCulture).ToList();
    }

    public static CalendarTotals Totals(IEnumerable<CalendarEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        Int128 expenses = 0, income = 0;
        var transfers = 0;
        foreach (var entry in entries)
        {
            switch (entry.Type)
            {
                case OperationType.Expense:
                    expenses += entry.Amount.Cents;
                    break;
                case OperationType.Income:
                    income += entry.Amount.Cents;
                    break;
                case OperationType.Transfer:
                    transfers++;
                    break;
            }
        }

        return new CalendarTotals(ToMoney(expenses), ToMoney(income), transfers);
    }

    /// <summary>
    /// Abonnements : séries de dépenses actives ayant au moins une échéance dans les douze mois qui suivent aujourd'hui (du lendemain au même jour
    /// un an plus tard). Coût annuel = somme de ces échéances ; coût mensuel = coût annuel ÷ 12, arrondi au centime (demi-centime vers le haut).
    /// </summary>
    public static SubscriptionSummary Subscriptions(IEnumerable<Series> series, DateOnly today, IReadOnlySet<long> archivedAccounts)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(archivedAccounts);
        var until = today.AddYears(1);
        var lines = new List<SubscriptionLine>();
        Int128 total = 0;
        foreach (var item in series)
        {
            if (item.Type != OperationType.Expense)
                continue;
            var dates = SeriesRules.Upcoming(item, today, until, archivedAccounts.Contains(item.AccountId));
            if (dates.Count == 0)
                continue;
            var perYear = (Int128)item.Amount.Cents * dates.Count;
            total += perYear;
            lines.Add(new SubscriptionLine(item, dates.Count, ToMoney(perYear), ToMoney(RoundedDivision.Divide(perYear, 12)), dates[0]));
        }

        return new SubscriptionSummary(
            lines.OrderByDescending(l => l.PerYear.Cents).ThenBy(l => l.Series.Description, StringComparer.CurrentCulture).ToList(),
            ToMoney(total),
            ToMoney(RoundedDivision.Divide(total, 12)));
    }

    private static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Un total d'abonnements dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}
