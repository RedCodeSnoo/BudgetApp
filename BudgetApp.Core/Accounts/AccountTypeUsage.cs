namespace BudgetApp.Core.Accounts;

/// <summary>Utilisation d'un type de compte : un type utilisé par un compte, actif ou archivé, ne peut pas être supprimé (§7.3, version 2.7).</summary>
public static class AccountTypeUsage
{
    /// <summary>Les comptes (actifs et archivés) qui utilisent le type, à présenter à l'utilisateur quand la suppression est refusée.</summary>
    public static IReadOnlyList<Account> GetBlockingAccounts(long typeId, IEnumerable<Account> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        return accounts.Where(account => account.TypeId == typeId).ToList();
    }

    /// <summary>Un type peut être supprimé seulement si aucun compte ne l'utilise.</summary>
    public static bool CanDelete(long typeId, IEnumerable<Account> accounts) => GetBlockingAccounts(typeId, accounts).Count == 0;
}
