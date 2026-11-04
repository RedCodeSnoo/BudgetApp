namespace BudgetApp.Core.Categories;

/// <summary>
/// Type d'une catégorie (§9) : elle sert à classer des dépenses ou des revenus, jamais les deux.
/// Une dépense n'accepte que des catégories de dépense et un revenu que des catégories de revenu (point 25 du §28, validé).
/// Un virement et un ajustement n'ont pas de catégorie.
/// </summary>
public enum CategoryKind
{
    Expense,
    Income,
}
