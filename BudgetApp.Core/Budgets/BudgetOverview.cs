using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Budgets;

/// <summary>
/// Une ligne de suivi pour une catégorie de dépense et une période (§11, §12) : budget applicable éventuel, dépenses réelles, et comparaison
/// seulement s'il y a un budget (une catégorie sans budget n'a pas d'« économie », §12.2).
/// </summary>
/// <param name="Carry">Report reçu des périodes précédentes (zéro sans report) ; le statut compare les dépenses au budget disponible = budget + report.</param>
public sealed record BudgetLine(Category Category, Money? Budget, Money Spent, BudgetStatus? Status, Money Carry = default)
{
    public Money? Available => Budget is { } budget ? budget + Carry : null;
}

/// <summary>Totaux d'une périodicité et d'une période (§12.3 : on n'additionne jamais les comparaisons hebdomadaires et mensuelles entre elles).</summary>
public sealed record BudgetTotals(Money Budgeted, Money SpentWithBudget, Money SpentWithoutBudget, Money Remaining);

/// <summary>Le suivi des budgets d'une périodicité pour une période : une ligne par catégorie de dépense retenue, et les totaux.</summary>
public sealed record BudgetOverviewResult(IReadOnlyList<BudgetLine> Lines, BudgetTotals Totals);

/// <summary>
/// Construit le suivi des budgets (§11, §12). Une catégorie de dépense est retenue si elle est active, si elle a un budget applicable ou si elle a
/// des dépenses sur la période (une catégorie inactive sans budget ni dépense n'est pas montrée : décision D8.5). L'ordre des catégories
/// reçues est conservé.
/// </summary>
public static class BudgetOverview
{
    /// <exception cref="OverflowException">Un total dépasse la capacité de l'entier 64 bits.</exception>
    public static BudgetOverviewResult Build(
        BudgetPeriodKind kind,
        DatePeriod period,
        IEnumerable<Category> categories,
        IEnumerable<Budget> budgets,
        IReadOnlyList<SpendingLine> lines)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(budgets);
        ArgumentNullException.ThrowIfNull(lines);

        var byCategory = budgets.Where(budget => budget.Kind == kind).ToDictionary(budget => budget.CategoryId);
        var result = new List<BudgetLine>();
        Money budgeted = Money.Zero, spentWithBudget = Money.Zero, spentWithoutBudget = Money.Zero, remaining = Money.Zero;

        foreach (var category in categories)
        {
            if (category.Kind != CategoryKind.Expense)
                continue;

            var amount = byCategory.TryGetValue(category.Id, out var budget) ? BudgetRules.AmountFor(budget, period) : null;
            var spent = SpendingLines.Total(lines, period, category.Id);
            if (category.State == CategoryState.Inactive && amount is null && spent.Sign == 0)
                continue;

            if (amount is { } value)
            {
                var carry = BudgetRollover.CarryInto(budget!, period, lines);
                var status = BudgetRules.Evaluate(value + carry, spent);
                result.Add(new BudgetLine(category, value, spent, status, carry));
                budgeted += value + carry;
                spentWithBudget += spent;
                remaining += status.Remaining;
            }
            else
            {
                result.Add(new BudgetLine(category, null, spent, null));
                spentWithoutBudget += spent;
            }
        }

        return new BudgetOverviewResult(result, new BudgetTotals(budgeted, spentWithBudget, spentWithoutBudget, remaining));
    }
}
