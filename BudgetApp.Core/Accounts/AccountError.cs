namespace BudgetApp.Core.Accounts;

/// <summary>Une raison pour laquelle la saisie d'un compte est refusée.</summary>
public enum AccountError
{
    NameInvalidText,
    NameHasControlCharacter,
    NameEmpty,
    NameTooLong,

    /// <summary>La couleur est absente ou ne fait pas partie de la palette.</summary>
    ColorInvalid,

    /// <summary>L'icône est renseignée mais ne fait pas partie de la bibliothèque.</summary>
    IconInvalid,

    /// <summary>La limite de découvert est négative (elle doit être positive ou nulle).</summary>
    OverdraftLimitNegative,
}
