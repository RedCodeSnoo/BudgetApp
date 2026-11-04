namespace BudgetApp.Core.Categories;

/// <summary>
/// État d'une catégorie : active, ou inactive (§9). Une catégorie inactive n'est plus proposée par défaut pour les nouvelles opérations,
/// mais les anciennes opérations qui l'utilisent sont conservées, affichées et filtrables.
/// </summary>
public enum CategoryState
{
    Active,
    Inactive,
}
