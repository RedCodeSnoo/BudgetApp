using BudgetApp.Core.Accounts;

namespace BudgetApp.Infrastructure.Accounts;

public enum TypeDeleteStatus
{
    /// <summary>Le type est supprimé.</summary>
    Deleted,

    /// <summary>Le type n'existe pas.</summary>
    NotFound,

    /// <summary>Au moins un compte, actif ou archivé, utilise le type : rien n'est supprimé.</summary>
    InUse,
}

/// <summary>Résultat de la suppression d'un type de compte.</summary>
/// <param name="Status">Issue de l'opération.</param>
/// <param name="BlockingAccounts">Les comptes (actifs et archivés) qui utilisent le type, à présenter à l'utilisateur ; vide sauf si <see cref="TypeDeleteStatus.InUse"/>.</param>
public sealed record TypeDeleteResult(TypeDeleteStatus Status, IReadOnlyList<Account> BlockingAccounts)
{
    public bool IsDeleted => Status == TypeDeleteStatus.Deleted;
}
