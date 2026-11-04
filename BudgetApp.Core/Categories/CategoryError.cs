namespace BudgetApp.Core.Categories;

/// <summary>Une raison pour laquelle la saisie d'une catégorie est refusée.</summary>
public enum CategoryError
{
    NameInvalidText,
    NameHasControlCharacter,
    NameEmpty,
    NameTooLong,

    /// <summary>Le type n'est ni « dépense » ni « revenu ».</summary>
    KindInvalid,

    /// <summary>La couleur est renseignée mais ne fait pas partie de la palette (elle est facultative).</summary>
    ColorInvalid,

    /// <summary>L'icône est renseignée mais ne fait pas partie de la bibliothèque (elle est facultative).</summary>
    IconInvalid,
}
