namespace BudgetApp.Core.Accounts;

/// <summary>
/// Bibliothèque fixe de douze icônes de compte. Seules les clés sont connues de <c>Core</c> et stockées ;
/// les dessins appartiennent à l'interface.
/// Le catalogue exact sera validé avant son implémentation graphique (cahier des charges §7, version 2.7).
/// </summary>
public static class AccountIcons
{
    public static IReadOnlyList<string> Keys { get; } = Array.AsReadOnly(new[]
    {
        "wallet", "piggy-bank", "bank", "card", "cash", "coins", "safe", "house", "car", "travel", "work", "studies",
    });

    public static bool IsValid(string? key) => key is not null && Keys.Contains(key, StringComparer.Ordinal);
}
