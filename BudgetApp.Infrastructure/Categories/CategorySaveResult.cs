using BudgetApp.Core.Categories;

namespace BudgetApp.Infrastructure.Categories;

public enum CategorySaveStatus
{
    /// <summary>La catégorie est enregistrée.</summary>
    Saved,

    /// <summary>La saisie est refusée par les règles de <c>Core</c> (voir <see cref="CategorySaveResult.Errors"/>) ; rien n'est écrit.</summary>
    Invalid,

    /// <summary>Une autre catégorie du même type, active ou inactive, porte déjà ce nom (casse ignorée, accents significatifs) ; rien n'est écrit.</summary>
    DuplicateName,

    /// <summary>La catégorie à modifier n'existe pas.</summary>
    NotFound,

    /// <summary>Le type d'une catégorie utilisée par au moins une opération n'est plus modifiable (point 25(c) du §28) ; rien n'est écrit.</summary>
    KindLocked,
}

/// <summary>Résultat de la création ou de la modification d'une catégorie.</summary>
/// <param name="Status">Issue de l'opération.</param>
/// <param name="Category">La catégorie enregistrée (nom normalisé) si l'opération a réussi, sinon <c>null</c>.</param>
/// <param name="Errors">Les erreurs de saisie si <paramref name="Status"/> vaut <see cref="CategorySaveStatus.Invalid"/> ; sinon vide.</param>
public sealed record CategorySaveResult(
    CategorySaveStatus Status,
    Category? Category,
    IReadOnlyList<CategoryError> Errors)
{
    public bool IsSaved => Status == CategorySaveStatus.Saved;

    internal static CategorySaveResult Saved(Category category) => new(CategorySaveStatus.Saved, category, []);

    internal static CategorySaveResult Failed(CategorySaveStatus status) => new(status, null, []);

    internal static CategorySaveResult Invalid(IReadOnlyList<CategoryError> errors) => new(CategorySaveStatus.Invalid, null, errors);
}
