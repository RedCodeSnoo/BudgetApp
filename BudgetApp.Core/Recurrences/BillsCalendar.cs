using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Recurrences;

/// <summary>Un abonnement : une série de dépenses active, son coût sur les douze prochains mois, son coût mensuel moyen et sa prochaine échéance.</summary>
public sealed record SubscriptionLine(Series Series, int OccurrencesPerYear, Money PerYear, Money PerMonth, DateOnly? Next);

public sealed record SubscriptionSummary(IReadOnlyList<SubscriptionLine> Lines, Money PerYear, Money PerMonth);

/// <summary>
/// Récapitulatif des abonnements (demande de l'utilisateur du 2026-11-25 ; le calendrier jour par jour est dans <c>Reports.DailyCalendar</c>). Une occurrence n'est jamais
/// comptée deux fois : une occurrence passée n'existe que sous forme d'opération générée, une occurrence future n'existe que sous forme calculée
/// (les séries ne génèrent jamais d'opération après aujourd'hui).
/// </summary>
public static class BillsCalendar
{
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
