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

    private static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Une statistique dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}
