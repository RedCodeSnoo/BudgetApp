using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Reports;

/// <summary>
/// Une ligne du suivi des dépenses (§12) : dépenses réelles de la période, moyenne historique éventuelle, et comparaison au budget éventuel
/// (<see cref="Comparison"/> vaut <c>null</c> pour une catégorie sans budget : elle n'est jamais présentée comme une économie, §12.2).
/// <see cref="Category"/> vaut <c>null</c> pour la ligne « Sans catégorie ».
/// </summary>
public sealed record CategorySpendingLine(Category? Category, Money Spent, Money? Average, int AveragePeriods, BudgetStatus? Comparison);

/// <summary>
/// Résultat du suivi : lignes, total des dépenses (une seule fois chaque dépense, sous-opérations comprises), et différence budgétaire totale
/// (budget − dépenses, sur les seules catégories qui ont un budget de la périodicité affichée ; <c>null</c> sans comparaison).
/// </summary>
public sealed record SpendingReportResult(IReadOnlyList<CategorySpendingLine> Lines, Money TotalSpent, Money? BudgetDifference);

/// <summary>
/// Suivi des dépenses réelles et économies budgétaires (§12, phase 13). Les dépenses viennent de <see cref="SpendingLines"/> (dépenses effectives,
/// sous-opérations dans leur catégorie, reste dans la catégorie parente). La comparaison au budget n'existe que pour une semaine (budget
/// hebdomadaire) ou un mois (budget mensuel) et sans filtre de compte (un budget couvre tous les comptes) : les comparaisons hebdomadaires et
/// mensuelles ne sont jamais additionnées (décision D13.5). La moyenne historique porte sur les six périodes complètes précédentes du
/// même genre au plus, à partir de la première dépense enregistrée (décision D13.6), avec un seul arrondi au centime le plus proche.
/// </summary>
public static class SpendingReport
{
    public const int AveragePeriods = 6;

    public static SpendingReportResult Build(
        ReportPeriodKind kind,
        DatePeriod period,
        IReadOnlyList<Category> categories,
        IReadOnlyList<Budget> budgets,
        IReadOnlyList<SpendingLine> lines,
        long? categoryId = null,
        long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(budgets);
        ArgumentNullException.ThrowIfNull(lines);

        var budgetKind = kind switch
        {
            ReportPeriodKind.Week => BudgetPeriodKind.Weekly,
            ReportPeriodKind.Month => BudgetPeriodKind.Monthly,
            _ => (BudgetPeriodKind?)null,
        };
        var compare = budgetKind is not null && accountId is null;
        var historyStart = lines.Count == 0 ? (DateOnly?)null : lines.Min(line => line.Date);
        var previous = kind != ReportPeriodKind.Custom && historyStart is { } start
            ? ReportPeriods.PreviousPeriods(kind, period, AveragePeriods, start)
            : [];

        var result = new List<CategorySpendingLine>();
        Int128 differenceSum = 0;
        var anyComparison = false;
        foreach (var category in categories.Where(c => c.Kind == CategoryKind.Expense).OrderBy(c => c, CategoryOrdering.Instance))
        {
            if (categoryId is { } only && category.Id != only)
                continue;

            var spent = SpendingLines.Total(lines, period, category.Id, accountId);
            BudgetStatus? comparison = null;
            if (compare && budgets.FirstOrDefault(b => b.CategoryId == category.Id && b.Kind == budgetKind) is { } budget
                && BudgetRules.AmountFor(budget, period) is { } amount)
            {
                comparison = BudgetRules.Evaluate(amount, spent);
                differenceSum += comparison.Remaining.Cents;
                anyComparison = true;
            }

            // Une catégorie inactive sans dépense ni budget n'encombre pas le suivi ; une catégorie active reste toujours visible (§12.2).
            if (category.State == CategoryState.Inactive && spent.Sign == 0 && comparison is null)
                continue;

            var (average, count) = Average(lines, previous, category.Id, accountId);
            result.Add(new CategorySpendingLine(category, spent, average, count, comparison));
        }

        if (categoryId is null)
        {
            var uncategorized = Sum(lines.Where(l => l.CategoryId is null && period.Contains(l.Date) && (accountId is null || l.AccountId == accountId)));
            if (uncategorized.Sign != 0)
            {
                var (average, count) = Average(lines.Where(l => l.CategoryId is null).ToList(), previous, null, accountId, uncategorizedOnly: true);
                result.Add(new CategorySpendingLine(null, uncategorized, average, count, null));
            }
        }

        var total = SpendingLines.Total(lines, period, categoryId, accountId);
        return new SpendingReportResult(result, total, anyComparison ? ToMoney(differenceSum) : null);
    }

    /// <summary>Dépenses des <paramref name="count"/> dernières périodes du même genre (la période affichée comprise), de la plus ancienne à la plus récente.</summary>
    public static IReadOnlyList<(DatePeriod Period, Money Spent)> Evolution(
        ReportPeriodKind kind, DatePeriod period, IReadOnlyList<SpendingLine> lines, int count, long? categoryId = null, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        if (kind == ReportPeriodKind.Custom)
            return [];
        var periods = new List<DatePeriod> { period };
        periods.AddRange(ReportPeriods.PreviousPeriods(kind, period, count - 1, DateOnly.MinValue));
        periods.Reverse();
        return periods.Select(p => (p, SpendingLines.Total(lines, p, categoryId, accountId))).ToList();
    }

    private static (Money? Average, int Count) Average(
        IReadOnlyList<SpendingLine> lines, IReadOnlyList<DatePeriod> periods, long? categoryId, long? accountId, bool uncategorizedOnly = false)
    {
        if (periods.Count == 0)
            return (null, 0);
        Int128 sum = 0;
        foreach (var period in periods)
            sum += (uncategorizedOnly ? SpendingLines.Total(lines, period, null, accountId) : SpendingLines.Total(lines, period, categoryId, accountId)).Cents;
        return (ToMoney(RoundedDivision.Divide(sum, periods.Count)), periods.Count);
    }

    private static Money Sum(IEnumerable<SpendingLine> lines)
    {
        Int128 sum = 0;
        foreach (var line in lines)
            sum += line.Amount.Cents;
        return ToMoney(sum);
    }

    private static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Un total de dépenses dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}
