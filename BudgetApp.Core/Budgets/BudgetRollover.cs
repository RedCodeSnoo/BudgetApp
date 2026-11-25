using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Budgets;

/// <summary>
/// Report du reste d'un budget sur la période suivante (option demandée par l'utilisateur le 2026-11-25, désactivée par défaut).
/// Depuis la période d'activation du report, chaque période passée ajoute au report son budget moins ses dépenses : un reste positif augmente le
/// budget disponible suivant, un dépassement le diminue. Une période sans montant de budget (budget retiré) remet le report à zéro.
/// </summary>
public static class BudgetRollover
{
    /// <summary>
    /// Report reçu par <paramref name="period"/> : somme, sur les périodes complètes depuis l'activation jusqu'à la période précédente incluse, de
    /// (budget de la période + report reçu − dépenses de la période). Zéro si le report n'est pas activé ou s'il a été activé pendant cette période.
    /// </summary>
    public static Money CarryInto(Budget budget, DatePeriod period, IReadOnlyList<SpendingLine> lines)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(lines);
        if (budget.RolloverFrom is not { } from)
            return Money.Zero;

        var current = BudgetRules.PeriodContaining(budget.Kind, from);
        if (current.Start >= period.Start)
            return Money.Zero;

        // Dépenses de la catégorie regroupées par début de période, calculées une seule fois.
        var spentByPeriod = new Dictionary<DateOnly, Int128>();
        foreach (var line in lines)
        {
            if (line.CategoryId != budget.CategoryId || line.Date < current.Start || line.Date >= period.Start)
                continue;
            var start = BudgetRules.PeriodContaining(budget.Kind, line.Date).Start;
            spentByPeriod[start] = spentByPeriod.GetValueOrDefault(start) + line.Amount.Cents;
        }

        Int128 carry = 0;
        while (current.Start < period.Start)
        {
            if (BudgetRules.AmountFor(budget, current) is { } amount)
                carry += amount.Cents - spentByPeriod.GetValueOrDefault(current.Start);
            else
                carry = 0;
            current = BudgetRules.Next(budget.Kind, current);
        }

        if (carry > long.MaxValue || carry < long.MinValue)
            throw new OverflowException("Le report du budget dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)carry);
    }
}
