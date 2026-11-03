namespace BudgetApp.Core.Accounts;

/// <summary>Raison pour laquelle un nom de compte ou de type est refusé.</summary>
public enum NameError
{
    /// <summary>Le nom est valide.</summary>
    None,

    /// <summary>Le texte contient des caractères Unicode invalides (par exemple un demi-caractère isolé).</summary>
    InvalidText,

    /// <summary>Le nom contient un caractère de contrôle ou un saut de ligne (tabulation, retour à la ligne…).</summary>
    ControlCharacter,

    /// <summary>Le nom est absent ou vide une fois les espaces extérieurs supprimés.</summary>
    Empty,

    /// <summary>Le nom dépasse 50 caractères visibles.</summary>
    TooLong,
}
