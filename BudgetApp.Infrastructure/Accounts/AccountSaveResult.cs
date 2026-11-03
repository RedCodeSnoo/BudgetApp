using BudgetApp.Core.Accounts;

namespace BudgetApp.Infrastructure.Accounts;

public enum AccountSaveStatus
{
    /// <summary>Le compte est enregistré.</summary>
    Saved,

    /// <summary>La saisie est refusée par les règles de <c>Core</c> (voir <see cref="AccountSaveResult.Errors"/>) ; rien n'est écrit.</summary>
    Invalid,

    /// <summary>Un autre compte, actif ou archivé, porte déjà ce nom (casse ignorée, accents significatifs) ; rien n'est écrit.</summary>
    DuplicateName,

    /// <summary>Le type de compte demandé n'existe pas ; rien n'est écrit.</summary>
    TypeNotFound,

    /// <summary>Le compte à modifier n'existe pas.</summary>
    AccountNotFound,

    /// <summary>Le solde initial d'un compte archivé ne peut pas être modifié ; rien n'est écrit.</summary>
    InitialBalanceLocked,

    /// <summary>Le nom du nouveau type est refusé (voir <see cref="AccountSaveResult.NewTypeNameError"/>) ; ni le type ni le compte ne sont écrits.</summary>
    NewTypeInvalid,

    /// <summary>Un type porte déjà le nom du nouveau type ; ni le type ni le compte ne sont écrits.</summary>
    NewTypeDuplicateName,
}

/// <summary>Résultat de la création ou de la modification d'un compte.</summary>
/// <param name="Status">Issue de l'opération.</param>
/// <param name="Account">Le compte enregistré (nom normalisé) si l'opération a réussi, sinon <c>null</c>.</param>
/// <param name="Errors">Les erreurs de saisie si <paramref name="Status"/> vaut <see cref="AccountSaveStatus.Invalid"/> ; sinon vide.</param>
/// <param name="NewTypeNameError">Raison du refus du nom du nouveau type si <paramref name="Status"/> vaut <see cref="AccountSaveStatus.NewTypeInvalid"/>.</param>
public sealed record AccountSaveResult(
    AccountSaveStatus Status,
    Account? Account,
    IReadOnlyList<AccountError> Errors,
    NameError NewTypeNameError)
{
    public bool IsSaved => Status == AccountSaveStatus.Saved;

    internal static AccountSaveResult Saved(Account account) => new(AccountSaveStatus.Saved, account, [], NameError.None);

    internal static AccountSaveResult Failed(AccountSaveStatus status) => new(status, null, [], NameError.None);

    internal static AccountSaveResult Invalid(IReadOnlyList<AccountError> errors) => new(AccountSaveStatus.Invalid, null, errors, NameError.None);

    internal static AccountSaveResult NewTypeInvalid(NameError error) => new(AccountSaveStatus.NewTypeInvalid, null, [], error);
}
