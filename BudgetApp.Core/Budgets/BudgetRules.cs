using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Budgets;

/// <summary>
/// Règles des budgets hebdomadaires et mensuels (§11) : période d'une date, périodes voisines, montant applicable à une période selon
/// l'historique, et comparaison avec les dépenses. Aucune horloge : la date est fournie par l'appelant.
/// </summary>
public static class BudgetRules
{
    /// <summary>La période (semaine du lundi au dimanche, ou mois civil) qui contient la date.</summary>
    public static DatePeriod PeriodContaining(BudgetPeriodKind kind, DateOnly date) => kind switch
    {
        BudgetPeriodKind.Weekly => CalendarPeriods.WeekContaining(date),
        BudgetPeriodKind.Monthly => CalendarPeriods.MonthContaining(date),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Périodicité inconnue."),
    };

    /// <summary>La période précédente (semaine ou mois civil précédent).</summary>
    public static DatePeriod Previous(BudgetPeriodKind kind, DatePeriod period) => PeriodContaining(kind, period.Start.AddDays(-1));

    /// <summary>La période suivante.</summary>
    public static DatePeriod Next(BudgetPeriodKind kind, DatePeriod period) => PeriodContaining(kind, period.End.AddDays(1));

    /// <summary>
    /// Montant du budget applicable à une période (décision D8.1, point 26(a)) : celui de la dernière version en vigueur au plus tard le
    /// dernier jour de la période. Une modification faite en cours de période s'applique donc à toute la période en cours (§11.2 : « le nouveau
    /// montant s'applique immédiatement ») ; une période terminée garde le montant en vigueur à sa fin. <c>null</c> : pas de budget pour cette période.
    /// </summary>
    public static Money? AmountFor(Budget budget, DatePeriod period)
    {
        ArgumentNullException.ThrowIfNull(budget);

        BudgetVersion? applicable = null;
        foreach (var version in budget.Versions)
        {
            if (version.EffectiveFrom <= period.End && (applicable is null || version.EffectiveFrom > applicable.EffectiveFrom))
                applicable = version;
        }

        return applicable?.Amount;
    }

    /// <summary>Un montant de budget est positif ou nul (point 22 : un budget à zéro est autorisé).</summary>
    public static bool IsValidAmount(Money amount) => amount.Sign >= 0;

    /// <summary>
    /// Compare un budget et les dépenses de la période (§11.3) : reste = budget − dépenses, dépassement si les dépenses dépassent strictement le
    /// budget, consommation en dixièmes de pour cent arrondie une seule fois.
    /// </summary>
    /// <exception cref="OverflowException">Le reste dépasse la capacité de l'entier 64 bits.</exception>
    public static BudgetStatus Evaluate(Money budget, Money spent)
    {
        var remaining = budget - spent;
        var state = spent > budget ? BudgetState.Exceeded : BudgetState.Respected;
        long? percent = budget.Sign > 0 ? (long)RoundedDivision.Divide((Int128)spent.Cents * 1000, budget.Cents) : null;
        return new BudgetStatus(budget, spent, remaining, state, percent);
    }
}
