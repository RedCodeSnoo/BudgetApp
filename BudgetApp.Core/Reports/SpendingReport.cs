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
/// <summary>Une couche du graphique empilé : une catégorie (ou « sans catégorie »), ou le regroupement « Autres », avec un montant par période.</summary>
public sealed record EvolutionGroup(long? CategoryId, bool IsOthers, int OthersCount, IReadOnlyList<Money> Amounts);

/// <summary>
/// Évolution des dépenses par catégorie sur plusieurs périodes : couches par catégorie, total par période, budget disponible total par période
/// (null quand aucun budget ne s'applique ou que la comparaison n'a pas de sens) et moyenne des totaux affichés.
/// </summary>
public sealed record CategoryEvolution(
    IReadOnlyList<DatePeriod> Periods, IReadOnlyList<EvolutionGroup> Groups, IReadOnlyList<Money> Totals, IReadOnlyList<Money?> Budgets, Money Average);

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
        long? accountId = null,
        DateOnly? until = null)
    {
        ArgumentNullException.ThrowIfNull(categories);
        ArgumentNullException.ThrowIfNull(budgets);
        ArgumentNullException.ThrowIfNull(lines);

        var compare = accountId is null;
        // Budget comparé aux dépenses déjà faites : la période est coupée à « until » (aujourd'hui) quand elle n'est pas terminée.
        var budgetRange = CutAt(period, until);
        var historyStart = lines.Count == 0 ? (DateOnly?)null : lines.Min(line => line.Date);
        var previous = historyStart is { } start
            ? ReportPeriods.PreviousPeriods(kind, period, AveragePeriods, start)
            : [];
        // Période personnalisée : seules les périodes entièrement couvertes par l'historique comptent dans la moyenne (une période de 334 jours
        // dont seul le dernier mois contient des dépenses donnerait une moyenne trompeuse).
        if (kind == ReportPeriodKind.Custom && historyStart is { } first)
            previous = previous.Where(p => p.Start >= first).ToList();

        var result = new List<CategorySpendingLine>();
        Int128 differenceSum = 0;
        var anyComparison = false;
        foreach (var category in categories.Where(c => c.Kind == CategoryKind.Expense).OrderBy(c => c, CategoryOrdering.Instance))
        {
            if (categoryId is { } only && category.Id != only)
                continue;

            var spent = SpendingLines.Total(lines, period, category.Id, accountId);
            BudgetStatus? comparison = null;
            if (compare && budgetRange is { } range && BudgetOver(kind, budgets, category.Id, range) is { } available)
            {
                comparison = BudgetRules.Evaluate(available, spent);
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

    /// <summary>
    /// Budget d'une catégorie sur une période quelconque, le même pour toute la page « Économies budgétaires » (correction du 2026-11-29 : deux
    /// chiffres différents pour une même catégorie) : budget de même périodicité de préférence (hebdomadaire pour une semaine, mensuel sinon), à
    /// défaut l'autre ; chaque semaine ou mois couvert compte au prorata de ses jours dans la période ; le report n'est pas compté.
    /// </summary>
    public static Money? BudgetOver(ReportPeriodKind kind, IReadOnlyList<Budget> budgets, long categoryId, DatePeriod range)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        var order = kind == ReportPeriodKind.Week
            ? new[] { BudgetPeriodKind.Weekly, BudgetPeriodKind.Monthly }
            : [BudgetPeriodKind.Monthly, BudgetPeriodKind.Weekly];
        foreach (var budgetKind in order)
        {
            if (budgets.FirstOrDefault(b => b.CategoryId == categoryId && b.Kind == budgetKind) is { } budget && BudgetRules.AmountOver(budget, range) is { } total)
                return total;
        }

        return null;
    }

    /// <summary>La période coupée à <paramref name="until"/> (incluse), ou null si elle commence après ; sans <paramref name="until"/>, la période entière.</summary>
    public static DatePeriod? CutAt(DatePeriod period, DateOnly? until) =>
        until is not { } last ? period : period.Start > last ? null : new DatePeriod(period.Start, period.End < last ? period.End : last);

    /// <summary>Dépenses des <paramref name="count"/> dernières périodes du même genre (la période affichée comprise), de la plus ancienne à la plus récente.</summary>
    public static IReadOnlyList<(DatePeriod Period, Money Spent)> Evolution(
        ReportPeriodKind kind, DatePeriod period, IReadOnlyList<SpendingLine> lines, int count, long? categoryId = null, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var periods = new List<DatePeriod> { period };
        periods.AddRange(ReportPeriods.PreviousPeriods(kind, period, count - 1, DateOnly.MinValue));
        periods.Reverse();
        return periods.Select(p => (p, SpendingLines.Total(lines, p, categoryId, accountId))).ToList();
    }

    /// <summary>
    /// Dépenses des <paramref name="count"/> dernières périodes jusqu'à <paramref name="period"/>, détaillées par catégorie : les
    /// <paramref name="maxGroups"/> catégories les plus dépensières sur l'ensemble des périodes, le reste regroupé dans « Autres ». Le budget de
    /// chaque période est la somme des budgets disponibles (montant + report) de même périodicité ; il n'existe que pour la semaine et le mois,
    /// sans filtre de compte (§12.3). La moyenne est celle des totaux affichés, arrondie au centime.
    /// </summary>
    public static CategoryEvolution EvolutionByCategory(
        ReportPeriodKind kind,
        DatePeriod period,
        IReadOnlyList<Budget> budgets,
        IReadOnlyList<SpendingLine> lines,
        int count,
        int maxGroups = 5,
        long? categoryId = null,
        long? accountId = null,
        DateOnly? until = null)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxGroups, 1);
        var periods = Evolution(kind, period, lines, count, categoryId, accountId).Select(e => e.Period).ToList();
        if (periods.Count == 0)
            return new CategoryEvolution([], [], [], [], Money.Zero);

        var selected = lines.Where(l => (categoryId is null || l.CategoryId == categoryId) && (accountId is null || l.AccountId == accountId)).ToList();
        var perCategory = new Dictionary<long, Int128[]>();
        const long NoCategory = long.MinValue;
        foreach (var line in selected)
        {
            var index = periods.FindIndex(p => p.Contains(line.Date));
            if (index < 0)
                continue;
            var key = line.CategoryId ?? NoCategory;
            if (!perCategory.TryGetValue(key, out var sums))
                perCategory[key] = sums = new Int128[periods.Count];
            sums[index] += line.Amount.Cents;
        }

        var ranked = perCategory
            .Select(pair => (pair.Key, pair.Value, Total: pair.Value.Aggregate((Int128)0, (a, b) => a + b)))
            .Where(item => item.Total != 0)
            .OrderByDescending(item => item.Total)
            .ThenBy(item => item.Key)
            .ToList();
        var groups = new List<EvolutionGroup>();
        var keep = ranked.Count <= maxGroups + 1 ? ranked.Count : maxGroups;
        foreach (var item in ranked.Take(keep))
            groups.Add(new EvolutionGroup(item.Key == NoCategory ? null : item.Key, false, 0, item.Value.Select(ToMoney).ToList()));
        if (ranked.Count > keep)
        {
            var others = new Int128[periods.Count];
            foreach (var item in ranked.Skip(keep))
            {
                for (var i = 0; i < others.Length; i++)
                    others[i] += item.Value[i];
            }

            groups.Add(new EvolutionGroup(null, true, ranked.Count - keep, others.Select(ToMoney).ToList()));
        }

        var totals = Enumerable.Range(0, periods.Count)
            .Select(i => ToMoney(perCategory.Values.Aggregate((Int128)0, (sum, sums) => sum + sums[i])))
            .ToList();

        var budgetCategories = budgets.Select(b => b.CategoryId).Distinct().Where(id => categoryId is null || id == categoryId).ToList();
        var budgetValues = periods.Select(p =>
        {
            if (accountId is not null)
                return (Money?)null;
            Int128 sum = 0;
            var any = false;
            foreach (var id in budgetCategories)
            {
                if (CutAt(p, until) is not { } range || BudgetOver(kind, budgets, id, range) is not { } amount)
                    continue;
                sum += amount.Cents;
                any = true;
            }

            return any ? ToMoney(sum) : (Money?)null;
        }).ToList();

        var average = ToMoney(RoundedDivision.Divide(totals.Aggregate((Int128)0, (sum, t) => sum + t.Cents), totals.Count));
        return new CategoryEvolution(periods, groups, totals, budgetValues, average);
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
