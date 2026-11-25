using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Savings;

namespace BudgetApp.Core.Reports;

public enum FlowNodeKind
{
    /// <summary>Revenus d'une catégorie (ou sans catégorie).</summary>
    Income,

    /// <summary>Argent retiré de l'épargne (virements des comptes d'épargne vers les autres comptes, nets des versements).</summary>
    SavingsWithdrawal,

    /// <summary>Dépenses supérieures aux ressources : la différence a été prise sur les soldes des comptes.</summary>
    Shortfall,

    /// <summary>Dépenses d'une catégorie (ou sans catégorie).</summary>
    Expense,

    /// <summary>Dépenses des catégories regroupées en « Autres ».</summary>
    OtherExpenses,

    /// <summary>Argent mis de côté : virements vers les comptes d'épargne, nets des retraits.</summary>
    Savings,

    /// <summary>Ressources non dépensées ni épargnées : restées sur les comptes.</summary>
    Remainder,
}

/// <summary>Un nœud du diagramme : nature, catégorie éventuelle, montant positif, nombre de catégories regroupées (pour « Autres »).</summary>
public sealed record FlowNode(FlowNodeKind Kind, long? CategoryId, Money Amount, int GroupedCount = 0);

/// <summary>
/// Diagramme de flux de l'argent d'une période : à gauche d'où vient l'argent, au centre le total, à droite où il va. La somme des sources est
/// toujours égale à la somme des destinations (des nœuds d'équilibre « Pris sur les soldes » ou « Non dépensé » le garantissent).
/// </summary>
public sealed record MoneyFlowResult(IReadOnlyList<FlowNode> Sources, Money Total, IReadOnlyList<FlowNode> Uses)
{
    public bool IsEmpty => Total.Sign == 0;
}

public static class MoneyFlow
{
    /// <summary>
    /// Construit le flux d'une période (opérations effectives seulement). Les virements internes ne sont ni des revenus ni des dépenses ; sur la vue
    /// globale, les virements nets vers les comptes d'épargne apparaissent comme « Épargne » (ou comme « Retraits d'épargne » s'ils sont négatifs).
    /// Sur un seul compte, les virements sont ignorés. Les dépenses sont détaillées par catégorie (sous-opérations comprises) : les
    /// <paramref name="maxExpenseNodes"/> plus grosses, le reste dans « Autres ».
    /// </summary>
    public static MoneyFlowResult Build(
        IReadOnlyList<Operation> operations,
        IReadOnlyDictionary<long, IReadOnlyList<SplitPart>>? splits,
        DatePeriod period,
        DateOnly today,
        IReadOnlySet<long> savingsAccountIds,
        long? accountId = null,
        int maxExpenseNodes = 6)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(savingsAccountIds);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxExpenseNodes, 1);

        var sources = Statistics.IncomeBreakdown(operations, period, today, accountId)
            .Where(share => share.Amount.Sign > 0)
            .Select(share => new FlowNode(FlowNodeKind.Income, share.CategoryId, share.Amount))
            .ToList();

        var expenseShares = Statistics.CategoryBreakdown(SpendingLines.From(operations, today, splits), period, accountId)
            .Where(share => share.Amount.Sign > 0)
            .ToList();
        var groups = Statistics.Group(expenseShares, maxExpenseNodes);
        var uses = groups.Top.Select(share => new FlowNode(FlowNodeKind.Expense, share.CategoryId, share.Amount)).ToList();
        if (groups.OthersCount > 0)
            uses.Add(new FlowNode(FlowNodeKind.OtherExpenses, null, groups.Others, groups.OthersCount));

        if (accountId is null)
        {
            var flows = SavingsOverview.Flows(operations, savingsAccountIds, period, today);
            var netSaved = flows.Deposits - flows.Withdrawals;
            if (netSaved.Sign > 0)
                uses.Add(new FlowNode(FlowNodeKind.Savings, null, netSaved));
            else if (netSaved.Sign < 0)
                sources.Add(new FlowNode(FlowNodeKind.SavingsWithdrawal, null, -netSaved));
        }

        var sourceTotal = Sum(sources);
        var useTotal = Sum(uses);
        if (useTotal > sourceTotal)
            sources.Add(new FlowNode(FlowNodeKind.Shortfall, null, useTotal - sourceTotal));
        else if (sourceTotal > useTotal)
            uses.Add(new FlowNode(FlowNodeKind.Remainder, null, sourceTotal - useTotal));

        return new MoneyFlowResult(sources, useTotal > sourceTotal ? useTotal : sourceTotal, uses);
    }

    /// <summary>Part d'un nœud dans le total, en dixièmes de pour cent arrondis (null si le total est nul).</summary>
    public static long? ShareTenths(Money part, Money total) =>
        total.Sign > 0 ? (long)RoundedDivision.Divide((Int128)part.Cents * 1000, total.Cents) : null;

    private static Money Sum(IEnumerable<FlowNode> nodes)
    {
        var total = Money.Zero;
        foreach (var node in nodes)
            total += node.Amount;
        return total;
    }
}
