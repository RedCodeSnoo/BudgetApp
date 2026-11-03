namespace BudgetApp.Core.Accounts;

/// <summary>
/// Palette fixe de dix couleurs de compte. Seules les clés sont connues de <c>Core</c> et stockées ;
/// les valeurs visuelles (clair et sombre) appartiennent à l'interface.
/// Le catalogue exact sera validé avant son implémentation graphique (cahier des charges §7, version 2.7).
/// </summary>
public static class AccountColors
{
    public static IReadOnlyList<string> Keys { get; } = Array.AsReadOnly(new[]
    {
        "blue", "green", "red", "orange", "yellow", "purple", "pink", "teal", "gray", "brown",
    });

    /// <summary>Couleur sélectionnée automatiquement pour un nouveau compte.</summary>
    public const string Default = "blue";

    public static bool IsValid(string? key) => key is not null && Keys.Contains(key, StringComparer.Ordinal);
}
