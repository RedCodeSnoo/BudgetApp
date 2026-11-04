namespace BudgetApp.Core.Categories;

/// <summary>
/// Bibliothèque fixe d'icônes de catégorie. Seules les clés sont connues de <c>Core</c> et stockées ;
/// les dessins appartiennent à l'interface. Les clés sont provisoires : le catalogue exact sera validé avec la maquette
/// de la page Catégories (sous-étape 6.3) avant tout usage réel.
/// </summary>
public static class CategoryIcons
{
    public static IReadOnlyList<string> Keys { get; } = Array.AsReadOnly(new[]
    {
        "groceries", "restaurant", "transport", "housing", "health", "leisure", "shopping", "gift",
        "education", "travel", "bills", "salary", "savings", "family", "pets", "other",
    });

    public static bool IsValid(string? key) => key is not null && Keys.Contains(key, StringComparer.Ordinal);
}
