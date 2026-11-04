using BudgetApp.Core.Categories;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Catégories proposées dans le formulaire d'une dépense ou d'un revenu (point 25 du §28, versions 2.8 et 2.9) : une dépense n'accepte que des
/// catégories de dépense et un revenu que des catégories de revenu ; une catégorie inactive n'est plus proposée pour une nouvelle saisie,
/// mais une opération existante conserve sa catégorie inactive et reste modifiable sans la changer. Un virement et un ajustement n'ont jamais de catégorie.
/// L'ordre des catégories reçues est conservé.
/// </summary>
public static class OperationCategoryChoices
{
    /// <summary>Le type de catégorie qui convient à un type d'opération, ou <c>null</c> si l'opération n'a jamais de catégorie.</summary>
    public static CategoryKind? KindFor(OperationType type) => type switch
    {
        OperationType.Expense => CategoryKind.Expense,
        OperationType.Income => CategoryKind.Income,
        _ => null,
    };

    /// <param name="currentCategoryId">Catégorie déjà portée par l'opération modifiée ; elle reste proposée même inactive, si son type convient.</param>
    public static IReadOnlyList<Category> For(OperationType type, IEnumerable<Category> categories, long? currentCategoryId)
    {
        ArgumentNullException.ThrowIfNull(categories);

        if (KindFor(type) is not { } kind)
            return [];

        return categories
            .Where(category => category.Kind == kind && (category.State == CategoryState.Active || category.Id == currentCategoryId))
            .ToList();
    }
}
