using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Budgets;

/// <summary>Une dépense (ou une part de dépense) rattachée à une date, un compte et une catégorie éventuelle.</summary>
public sealed record SpendingLine(DateOnly Date, long? AccountId, long? CategoryId, Money Amount);

/// <summary>
/// Dépenses réelles servant aux budgets et au suivi des dépenses (§11.3, §12) : seules les dépenses <b>effectives</b> comptent (date au plus tard
/// aujourd'hui, point 12) ; revenus, virements et ajustements sont exclus (§8.3, point 23). Une dépense découpée en sous-opérations compte par
/// les catégories de ses parts (phase 13), sans double comptabilisation.
/// </summary>
public static class SpendingLines
{
    /// <summary>Les lignes de dépense effectives : une ligne par dépense, ou une ligne par part si elle a des sous-opérations.</summary>
    /// <param name="splits">Parts des dépenses découpées, par identifiant d'opération ; une dépense absente n'est pas découpée.</param>
    public static IReadOnlyList<SpendingLine> From(
        IEnumerable<Operation> operations,
        DateOnly today,
        IReadOnlyDictionary<long, IReadOnlyList<SplitPart>>? splits = null)
    {
        ArgumentNullException.ThrowIfNull(operations);

        var lines = new List<SpendingLine>();
        foreach (var operation in operations)
        {
            if (operation.Type != OperationType.Expense || operation.Date > today)
                continue;

            if (splits is not null && splits.TryGetValue(operation.Id, out var parts) && parts.Count > 0)
            {
                foreach (var line in SplitRules.Lines(operation, parts))
                    lines.Add(new SpendingLine(operation.Date, operation.AccountId, line.CategoryId, line.Amount));
            }
            else
            {
                lines.Add(new SpendingLine(operation.Date, operation.AccountId, operation.CategoryId, operation.Amount));
            }
        }

        return lines;
    }

    /// <summary>Total des dépenses d'une catégorie (ou de toutes si <paramref name="categoryId"/> est <c>null</c>) sur une période.</summary>
    /// <exception cref="OverflowException">Le total dépasse la capacité de l'entier 64 bits.</exception>
    public static Money Total(IEnumerable<SpendingLine> lines, DatePeriod period, long? categoryId = null, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(lines);

        Int128 sum = 0;
        foreach (var line in lines)
        {
            if (!period.Contains(line.Date))
                continue;
            if (categoryId is { } category && line.CategoryId != category)
                continue;
            if (accountId is { } account && line.AccountId != account)
                continue;
            sum += line.Amount.Cents;
        }

        if (sum > long.MaxValue || sum < long.MinValue)
            throw new OverflowException("Le total des dépenses dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)sum);
    }
}
