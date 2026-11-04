namespace BudgetApp.Core.Categories;

/// <summary>
/// Données saisies pour créer ou modifier une catégorie. L'unicité du nom (parmi les catégories du même type) n'y est pas vérifiée :
/// elle dépend des autres catégories et relève de l'enregistrement.
/// </summary>
public sealed record CategoryInput(
    string? Name,
    CategoryKind Kind,
    string? ColorKey,
    string? IconKey);
