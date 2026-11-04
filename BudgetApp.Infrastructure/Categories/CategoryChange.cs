namespace BudgetApp.Infrastructure.Categories;

/// <summary>Issue d'une désactivation ou d'une réactivation de catégorie.</summary>
public enum CategoryChange
{
    /// <summary>L'état de la catégorie a changé.</summary>
    Changed,

    /// <summary>La catégorie était déjà dans l'état demandé : rien n'est écrit.</summary>
    Unchanged,

    /// <summary>La catégorie n'existe pas.</summary>
    NotFound,
}
