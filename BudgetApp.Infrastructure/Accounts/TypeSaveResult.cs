using BudgetApp.Core.Accounts;

namespace BudgetApp.Infrastructure.Accounts;

public enum TypeSaveStatus
{
    /// <summary>Le type est enregistré.</summary>
    Saved,

    /// <summary>Le nom est refusé (voir <see cref="TypeSaveResult.NameError"/>) ; rien n'est écrit.</summary>
    InvalidName,

    /// <summary>Un autre type porte déjà ce nom (casse ignorée, accents significatifs) ; rien n'est écrit.</summary>
    DuplicateName,

    /// <summary>Le type à renommer n'existe pas.</summary>
    NotFound,
}

/// <summary>Résultat de la création ou du renommage d'un type de compte.</summary>
/// <param name="Status">Issue de l'opération.</param>
/// <param name="Type">Le type enregistré (nom normalisé) si l'opération a réussi, sinon <c>null</c>.</param>
/// <param name="NameError">Raison du refus du nom si <paramref name="Status"/> vaut <see cref="TypeSaveStatus.InvalidName"/>.</param>
public sealed record TypeSaveResult(TypeSaveStatus Status, AccountType? Type, NameError NameError)
{
    public bool IsSaved => Status == TypeSaveStatus.Saved;
}
