namespace BudgetApp.Core.Accounts;

/// <summary>État d'un compte : actif, ou archivé (consultable mais exclu du patrimoine total et verrouillé pour les opérations).</summary>
public enum AccountState
{
    Active,
    Archived,
}
