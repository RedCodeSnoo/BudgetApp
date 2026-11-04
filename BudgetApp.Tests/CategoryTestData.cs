using BudgetApp.Core.Categories;

namespace BudgetApp.Tests;

// Fabrique de catégories pour les tests : valeurs par défaut valides, seul ce qui compte pour le test est précisé.
internal static class CategoryTestData
{
    public static Category Category(
        long id,
        string name,
        CategoryKind kind = CategoryKind.Expense,
        CategoryState state = CategoryState.Active)
    {
        return new Category(id, name, kind, state, null, null);
    }
}
