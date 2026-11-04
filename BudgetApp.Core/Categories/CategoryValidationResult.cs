namespace BudgetApp.Core.Categories;

/// <summary>Résultat de la validation d'une saisie de catégorie.</summary>
/// <param name="Errors">Toutes les erreurs trouvées ; vide si la saisie est valide.</param>
/// <param name="Valid">La saisie avec son nom normalisé ; <c>null</c> s'il y a au moins une erreur.</param>
public sealed record CategoryValidationResult(IReadOnlyList<CategoryError> Errors, CategoryInput? Valid)
{
    public bool IsValid => Errors.Count == 0;
}
