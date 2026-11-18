using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Reports;

/// <summary>Revenus, dépenses et différence d'un mois (opérations effectives, virements et ajustements exclus).</summary>
public sealed record MonthFigures(DatePeriod Month, Money Income, Money Expense, Money Net);

/// <summary>Part d'une catégorie dans les dépenses (dixièmes de pour cent du total, ou <c>null</c> si le total est nul). Catégorie <c>null</c> : sans catégorie.</summary>
public sealed record CategoryShare(long? CategoryId, Money Amount, long? PercentTenths);

/// <summary>Les catégories principales d'une répartition et le reste regroupé (« Autres »), avec sa part en dixièmes de pour cent.</summary>
public sealed record ShareGroups(IReadOnlyList<CategoryShare> Top, Money Others, long? OthersPercentTenths, int OthersCount);

/// <summary>Évolution d'une catégorie entre deux périodes : montants, écart (courante − précédente) et variation en dixièmes de pour cent.</summary>
public sealed record CategoryChange(long? CategoryId, Money Current, Money Previous, Money Difference, long? ChangeTenths);

/// <summary>Solde à une date (fin de mois, ou aujourd'hui pour le mois en cours).</summary>
public sealed record BalancePoint(DatePeriod Month, DateOnly Date, Money Balance);

/// <summary>
/// Statistiques fondées sur les données réelles (§16, phase 13) : seules les opérations effectives comptent ; virements et ajustements ne sont ni
/// des revenus ni des dépenses ; les sous-opérations sont attribuées à leur catégorie sans double comptage (via <see cref="SpendingLines"/>).
/// Les opérations des comptes archivés font partie de l'historique réel et sont comptées dans « tous les comptes » ; les soldes, eux, ne portent
/// que sur les comptes actifs, comme le patrimoine (décision D13.8). Calculs exacts en centimes.
/// </summary>
public static class Statistics
{
    /// <summary>Les dépenses de la période par catégorie, de la plus coûteuse à la moins coûteuse, avec leur part du total.</summary>
    public static IReadOnlyList<CategoryShare> CategoryBreakdown(IReadOnlyList<SpendingLine> lines, DatePeriod period, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var groups = lines
            .Where(line => period.Contains(line.Date) && (accountId is null || line.AccountId == accountId))
            .GroupBy(line => line.CategoryId)
            .Select(group =>
            {
                Int128 sum = 0;
                foreach (var line in group)
                    sum += line.Amount.Cents;
                return (group.Key, Sum: sum);
            })
            .ToList();

        Int128 total = 0;
        foreach (var group in groups)
            total += group.Sum;

        return groups
            .OrderByDescending(group => group.Sum)
            .ThenBy(group => group.Key ?? long.MaxValue)
            .Select(group => new CategoryShare(
                group.Key,
                ToMoney(group.Sum),
                total > 0 ? (long)RoundedDivision.Divide(group.Sum * 1000, total) : null))
            .ToList();
    }

    /// <summary>Les <paramref name="count"/> mois qui se terminent par le mois de <paramref name="lastMonthDate"/>, du plus ancien au plus récent.</summary>
    public static IReadOnlyList<MonthFigures> Months(IEnumerable<Operation> operations, DateOnly lastMonthDate, int count, DateOnly today, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var list = operations as IReadOnlyList<Operation> ?? operations.ToList();
        var months = new List<DatePeriod>();
        var month = CalendarPeriods.MonthContaining(lastMonthDate);
        for (var i = 0; i < count; i++)
        {
            months.Add(month);
            if (month.Start.Year == 1 && month.Start.Month == 1)
                break;
            month = CalendarPeriods.MonthContaining(month.Start.AddDays(-1));
        }

        months.Reverse();
        return months.Select(m =>
        {
            var flow = CashFlow.Summarize(list, m, today, accountId);
            return new MonthFigures(m, flow.Income, flow.Expense, flow.Net);
        }).ToList();
    }

    /// <summary>
    /// Solde à la fin de chacun des mois donnés (aujourd'hui pour un mois en cours, rien pour un mois futur) : le compte choisi, ou le total des
    /// comptes actifs.
    /// </summary>
    public static IReadOnlyList<BalancePoint> BalanceEvolution(
        IEnumerable<Account> accounts, IReadOnlyList<Operation> operations, IEnumerable<DatePeriod> months, DateOnly today, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(months);
        var selected = accounts.Where(a => accountId is { } id ? a.Id == id : a.State == AccountState.Active).ToList();
        var points = new List<BalancePoint>();
        foreach (var month in months)
        {
            if (month.Start > today)
                continue;
            var date = month.End < today ? month.End : today;
            Int128 sum = 0;
            foreach (var account in selected)
                sum += BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, operations, date).Cents;
            points.Add(new BalancePoint(month, date, ToMoney(sum)));
        }

        return points;
    }

    /// <summary>
    /// Garde les <paramref name="count"/> catégories les plus importantes et regroupe les autres (« Autres »). Les parts doivent venir de
    /// <see cref="CategoryBreakdown"/> (triées) ; la somme des montants est inchangée. Un seul reste n'est pas regroupé.
    /// </summary>
    public static ShareGroups Group(IReadOnlyList<CategoryShare> shares, int count)
    {
        ArgumentNullException.ThrowIfNull(shares);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        if (shares.Count <= count + 1)
            return new ShareGroups(shares, Money.Zero, null, 0);

        Int128 others = 0, total = 0;
        foreach (var share in shares)
            total += share.Amount.Cents;
        foreach (var share in shares.Skip(count))
            others += share.Amount.Cents;
        return new ShareGroups(
            shares.Take(count).ToList(),
            ToMoney(others),
            total > 0 ? (long)RoundedDivision.Divide(others * 1000, total) : null,
            shares.Count - count);
    }

    /// <summary>Les revenus effectifs de la période par catégorie (virements et ajustements exclus), du plus grand au plus petit, avec leur part.</summary>
    public static IReadOnlyList<CategoryShare> IncomeBreakdown(IEnumerable<Operation> operations, DatePeriod period, DateOnly today, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var lines = operations
            .Where(o => o.Type == OperationType.Income && o.Date <= today && (accountId is null || o.AccountId == accountId))
            .Select(o => new SpendingLine(o.Date, o.AccountId, o.CategoryId, o.Amount))
            .ToList();
        return CategoryBreakdown(lines, period, accountId);
    }

    /// <summary>Taux d'épargne de la période : (revenus − dépenses) / revenus, en dixièmes de pour cent (peut être négatif) ; <c>null</c> sans revenu.</summary>
    public static long? SavingsRateTenths(Money income, Money expense) =>
        income.Cents > 0 ? (long)RoundedDivision.Divide(((Int128)income.Cents - expense.Cents) * 1000, income.Cents) : null;

    /// <summary>
    /// Compare les dépenses par catégorie de deux périodes (sous-opérations comprises) : une ligne par catégorie présente dans l'une ou l'autre,
    /// triées par montant courant décroissant. La variation est <c>null</c> quand la période précédente est nulle.
    /// </summary>
    public static IReadOnlyList<CategoryChange> Compare(IReadOnlyList<SpendingLine> lines, DatePeriod current, DatePeriod previous, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var now = CategoryBreakdown(lines, current, accountId).ToDictionary(s => s.CategoryId ?? long.MinValue, s => s.Amount.Cents);
        var before = CategoryBreakdown(lines, previous, accountId).ToDictionary(s => s.CategoryId ?? long.MinValue, s => s.Amount.Cents);
        return now.Keys.Union(before.Keys)
            .Select(key =>
            {
                var a = now.GetValueOrDefault(key);
                var b = before.GetValueOrDefault(key);
                return new CategoryChange(
                    key == long.MinValue ? null : key,
                    Money.FromCents(a),
                    Money.FromCents(b),
                    ToMoney((Int128)a - b),
                    b > 0 ? (long)RoundedDivision.Divide(((Int128)a - b) * 1000, b) : null);
            })
            .OrderByDescending(c => c.Current.Cents)
            .ThenByDescending(c => c.Previous.Cents)
            .ToList();
    }

    private static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Une statistique dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}
