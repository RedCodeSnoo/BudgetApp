namespace BudgetApp.Core.Categories;

/// <summary>
/// Règle de modification du type d'une catégorie (point 25 du §28, validé) : le type n'est modifiable que tant qu'aucune opération
/// n'utilise la catégorie. En phase 6 aucune opération n'existe ; la vérification en base se fera en phase 7, dans la même
/// transaction que la modification. L'état actif ou inactif n'y change rien.
/// </summary>
public static class CategoryKindRule
{
    public static bool CanChange(bool isUsedByOperations) => !isUsedByOperations;
}
