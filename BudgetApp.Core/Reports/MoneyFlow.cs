using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Reports;

/// <summary>Outils du flux de l'argent (le flux lui-même est construit par <see cref="MoneyFlowTree"/> depuis le 2026-12-04).</summary>
public static class MoneyFlow
{
    /// <summary>Part d'un nœud dans le total, en dixièmes de pour cent arrondis (null si le total est nul).</summary>
    public static long? ShareTenths(Money part, Money total) =>
        total.Sign > 0 ? (long)RoundedDivision.Divide((Int128)part.Cents * 1000, total.Cents) : null;
}
