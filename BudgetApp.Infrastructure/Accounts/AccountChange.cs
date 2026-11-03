namespace BudgetApp.Infrastructure.Accounts;

/// <summary>Issue d'un archivage ou d'une réactivation.</summary>
public enum AccountChange
{
    /// <summary>L'état du compte a changé.</summary>
    Changed,

    /// <summary>Le compte était déjà dans l'état demandé : rien n'est écrit.</summary>
    Unchanged,

    /// <summary>Le compte n'existe pas.</summary>
    NotFound,
}
