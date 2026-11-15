using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Reports;

/// <summary>Revenus, dépenses et différence (revenus − dépenses) d'une période.</summary>
public sealed record CashFlowSummary(Money Income, Money Expense, Money Net);

/// <summary>
/// Cash flow réel d'une période (§13.6, §14) : revenus et dépenses <b>effectifs</b> dont la date est dans la période (et au plus tard aujourd'hui).
/// Les virements internes ne sont ni des revenus ni des dépenses (§8.3) et les ajustements sont neutres (point 23(d)) : ils sont exclus.
/// Avec un compte, seules les opérations de ce compte comptent. Une dépense découpée en sous-opérations compte pour son montant total.
/// </summary>
public static class CashFlow
{
    /// <exception cref="OverflowException">Un total dépasse la capacité de l'entier 64 bits.</exception>
    public static CashFlowSummary Summarize(IEnumerable<Operation> operations, DatePeriod period, DateOnly today, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(operations);

        Int128 income = 0, expense = 0;
        foreach (var operation in operations)
        {
            if (operation.Date > today || !period.Contains(operation.Date))
                continue;
            if (accountId is { } account && operation.AccountId != account)
                continue;

            if (operation.Type == OperationType.Income)
                income += operation.Amount.Cents;
            else if (operation.Type == OperationType.Expense)
                expense += operation.Amount.Cents;
        }

        return new CashFlowSummary(ToMoney(income), ToMoney(expense), ToMoney(income - expense));
    }

    internal static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Le total dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}

/// <summary>Sélections d'opérations pour le tableau de bord (§14) : récentes (déjà effectives) et à venir (prévues).</summary>
public static class OperationSelections
{
    /// <summary>Les dernières opérations effectives, la plus récente d'abord (ordre d'affichage), filtrées par compte si demandé.</summary>
    public static IReadOnlyList<Operation> Recent(IEnumerable<Operation> operations, DateOnly today, int count, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(operations);
        return operations
            .Where(operation => operation.Date <= today && Concerns(operation, accountId))
            .OrderBy(operation => operation, OperationOrdering.Instance)
            .Take(count)
            .ToList();
    }

    /// <summary>Les opérations prévues dans les <paramref name="days"/> prochains jours (après aujourd'hui), la plus proche d'abord.</summary>
    public static IReadOnlyList<Operation> Upcoming(IEnumerable<Operation> operations, DateOnly today, int days, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(operations);
        var limit = today.AddDays(days);
        return operations
            .Where(operation => operation.Date > today && operation.Date <= limit && Concerns(operation, accountId))
            .OrderBy(operation => operation.Date)
            .ThenBy(operation => operation.Id)
            .ToList();
    }

    /// <summary>Une opération concerne un compte si c'est son compte, ou l'un des deux comptes d'un virement.</summary>
    public static bool Concerns(Operation operation, long? accountId) =>
        accountId is not { } account || operation.AccountId == account || operation.DestinationAccountId == account;
}
