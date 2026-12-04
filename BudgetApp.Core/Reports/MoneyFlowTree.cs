using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Reports;

/// <summary>D'où vient l'argent : revenus d'une catégorie, virement reçu d'un autre compte (vue d'un seul compte), ou argent pris sur les soldes.</summary>
public enum FlowSourceKind
{
    Income,
    TransferIn,
    Shortfall,
}

/// <summary>Où va l'argent : dépenses d'une catégorie, catégories regroupées, virement vers un autre compte (vue d'un seul compte), ou non dépensé.</summary>
public enum FlowUseKind
{
    Expense,
    OtherExpenses,
    TransferOut,
    Remainder,
}

/// <summary>
/// Une source. <paramref name="AccountId"/> : l'autre compte d'un virement reçu (<c>null</c> s'il a été supprimé).
/// </summary>
public sealed record FlowSource(FlowSourceKind Kind, long? CategoryId, long? AccountId, Money Amount);

/// <summary>
/// Le détail d'une destination (demande de l'utilisateur du 2026-12-04) : les opérations de même libellé additionnées (<paramref name="Count"/>
/// opérations), ou, pour « Autres », une catégorie regroupée (<paramref name="CategoryId"/>). <paramref name="IsRest"/> : les plus petites
/// regroupées en une ligne « Autres ».
/// </summary>
public sealed record FlowLeaf(string? Label, long? CategoryId, Money Amount, int Count, bool IsRest = false);

/// <summary>Une destination et son détail. <paramref name="AccountId"/> : l'autre compte d'un virement envoyé.</summary>
public sealed record FlowBranch(FlowUseKind Kind, long? CategoryId, long? AccountId, Money Amount, IReadOnlyList<FlowLeaf> Leaves, int GroupedCount = 0);

/// <summary>Le flux de l'argent d'une période sur quatre niveaux : sources → total → destinations → détail des opérations.</summary>
public sealed record MoneyFlowTreeResult(IReadOnlyList<FlowSource> Sources, Money Total, IReadOnlyList<FlowBranch> Uses)
{
    public bool IsEmpty => Total.Sign == 0;
}

/// <summary>
/// Flux de l'argent (refonte demandée par l'utilisateur le 2026-12-04) : à gauche d'où vient l'argent, puis le total, puis où il va par catégorie,
/// puis le détail des opérations de chaque catégorie avec leur montant. Opérations effectives seulement. Sur la vue de tous les comptes, les
/// virements entre comptes n'apparaissent pas (ils ne font ni entrer ni sortir d'argent) ; sur un seul compte, l'argent reçu par virement est une
/// source et l'argent envoyé par virement une destination. Les sous-opérations comptent dans leur propre catégorie, sous leur propre nom. La somme
/// des sources est toujours égale à la somme des destinations (« Pris sur les soldes » ou « Non dépensé » équilibrent).
/// </summary>
public static class MoneyFlowTree
{
    public static MoneyFlowTreeResult Build(
        IReadOnlyList<Operation> operations,
        IReadOnlyDictionary<long, IReadOnlyList<SplitPart>>? splits,
        DatePeriod period,
        DateOnly today,
        long? accountId = null,
        int maxBranches = 8,
        int maxLeaves = 5)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBranches, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLeaves, 1);

        var sources = Statistics.IncomeBreakdown(operations, period, today, accountId)
            .Where(share => share.Amount.Sign > 0)
            .Select(share => new FlowSource(FlowSourceKind.Income, share.CategoryId, null, share.Amount))
            .ToList();

        var expenses = new List<(long? CategoryId, string Label, Money Amount)>();
        var transfersIn = new List<(long? Other, string Label, Money Amount)>();
        var transfersOut = new List<(long? Other, string Label, Money Amount)>();
        foreach (var operation in operations)
        {
            if (operation.Date > today || !period.Contains(operation.Date))
                continue;
            if (operation.Type == OperationType.Expense && (accountId is null || operation.AccountId == accountId))
            {
                if (splits is not null && splits.TryGetValue(operation.Id, out var parts) && parts.Count > 0)
                {
                    Int128 detailed = 0;
                    foreach (var part in parts)
                    {
                        expenses.Add((part.CategoryId, part.Name, part.Amount));
                        detailed += part.Amount.Cents;
                    }

                    if (operation.Amount.Cents - detailed > 0)
                        expenses.Add((operation.CategoryId, operation.Description, Money.FromCents((long)(operation.Amount.Cents - detailed))));
                }
                else
                {
                    expenses.Add((operation.CategoryId, operation.Description, operation.Amount));
                }
            }
            else if (operation.Type == OperationType.Transfer && accountId is { } id && operation.AccountId != operation.DestinationAccountId)
            {
                if (operation.DestinationAccountId == id)
                    transfersIn.Add((operation.AccountId, operation.Description, operation.Amount));
                else if (operation.AccountId == id)
                    transfersOut.Add((operation.DestinationAccountId, operation.Description, operation.Amount));
            }
        }

        foreach (var group in transfersIn.GroupBy(t => t.Other).Select(g => (g.Key, Sum(g.Select(t => t.Amount)))).OrderByDescending(g => g.Item2.Cents))
            sources.Add(new FlowSource(FlowSourceKind.TransferIn, null, group.Key, group.Item2));

        // Dépenses par catégorie, de la plus grosse à la plus petite ; au-delà de maxBranches, les catégories sont regroupées dans « Autres ».
        var byCategory = expenses
            .GroupBy(e => e.CategoryId)
            .Select(g => (CategoryId: g.Key, Items: g.ToList(), Amount: Sum(g.Select(e => e.Amount))))
            .Where(g => g.Amount.Sign > 0)
            .OrderByDescending(g => g.Amount.Cents)
            .ThenBy(g => g.CategoryId ?? long.MaxValue)
            .ToList();
        var keep = byCategory.Count > maxBranches ? maxBranches - 1 : byCategory.Count;
        var uses = byCategory.Take(keep)
            .Select(g => new FlowBranch(FlowUseKind.Expense, g.CategoryId, null, g.Amount, Leaves(g.Items.Select(e => (e.Label, e.Amount)), maxLeaves)))
            .ToList();
        var rest = byCategory.Skip(keep).ToList();
        if (rest.Count > 0)
        {
            var shown = rest.Count > maxLeaves ? maxLeaves - 1 : rest.Count;
            var leaves = rest.Take(shown).Select(g => new FlowLeaf(null, g.CategoryId, g.Amount, g.Items.Count)).ToList();
            if (rest.Count > shown)
                leaves.Add(new FlowLeaf(null, null, Sum(rest.Skip(shown).Select(g => g.Amount)), rest.Skip(shown).Sum(g => g.Items.Count), IsRest: true));
            uses.Add(new FlowBranch(FlowUseKind.OtherExpenses, null, null, Sum(rest.Select(g => g.Amount)), leaves, rest.Count));
        }

        foreach (var group in transfersOut.GroupBy(t => t.Other).OrderByDescending(g => Sum(g.Select(t => t.Amount)).Cents))
        {
            uses.Add(new FlowBranch(FlowUseKind.TransferOut, null, group.Key, Sum(group.Select(t => t.Amount)),
                Leaves(group.Select(t => (t.Label, t.Amount)), maxLeaves)));
        }

        var sourceTotal = Sum(sources.Select(s => s.Amount));
        var useTotal = Sum(uses.Select(u => u.Amount));
        if (useTotal > sourceTotal)
            sources.Add(new FlowSource(FlowSourceKind.Shortfall, null, null, useTotal - sourceTotal));
        else if (sourceTotal > useTotal)
            uses.Add(new FlowBranch(FlowUseKind.Remainder, null, null, sourceTotal - useTotal, []));

        return new MoneyFlowTreeResult(sources, useTotal > sourceTotal ? useTotal : sourceTotal, uses);
    }

    /// <summary>
    /// Détail d'une destination : opérations de même libellé (sans tenir compte de la casse ni des espaces autour) additionnées, de la plus grosse
    /// à la plus petite ; au-delà de <paramref name="maxLeaves"/>, les plus petites forment une ligne « Autres ».
    /// </summary>
    public static IReadOnlyList<FlowLeaf> Leaves(IEnumerable<(string Label, Money Amount)> items, int maxLeaves)
    {
        ArgumentNullException.ThrowIfNull(items);
        var grouped = items
            .GroupBy(i => i.Label.Trim().ToUpperInvariant())
            .Select(g => new FlowLeaf(g.First().Label.Trim(), null, Sum(g.Select(i => i.Amount)), g.Count()))
            .OrderByDescending(l => l.Amount.Cents)
            .ThenBy(l => l.Label, StringComparer.CurrentCulture)
            .ToList();
        if (grouped.Count <= maxLeaves)
            return grouped;
        var kept = grouped.Take(maxLeaves - 1).ToList();
        var others = grouped.Skip(maxLeaves - 1).ToList();
        kept.Add(new FlowLeaf(null, null, Sum(others.Select(l => l.Amount)), others.Sum(l => l.Count), IsRest: true));
        return kept;
    }

    private static Money Sum(IEnumerable<Money> amounts)
    {
        Int128 total = 0;
        foreach (var amount in amounts)
            total += amount.Cents;
        return CashFlow.ToMoney(total);
    }
}
