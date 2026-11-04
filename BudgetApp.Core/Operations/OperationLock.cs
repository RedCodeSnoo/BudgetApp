using BudgetApp.Core.Accounts;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Verrou d'une opération par un compte archivé (§7.4) : les opérations d'un compte archivé ne peuvent être ni modifiées ni supprimées tant qu'il est archivé ;
/// elles redeviennent modifiables après la réactivation. Un virement est verrouillé dès que l'un de ses deux comptes est archivé.
/// Un compte absent de la liste (par exemple un compte supprimé) ne verrouille rien.
/// </summary>
public static class OperationLock
{
    public static bool IsLockedByArchivedAccount(Operation operation, IReadOnlyDictionary<long, AccountState> accounts)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(accounts);

        return IsArchived(operation.AccountId, accounts) || IsArchived(operation.DestinationAccountId, accounts);
    }

    private static bool IsArchived(long? accountId, IReadOnlyDictionary<long, AccountState> accounts) =>
        accountId is { } id && accounts.TryGetValue(id, out var state) && state == AccountState.Archived;
}
