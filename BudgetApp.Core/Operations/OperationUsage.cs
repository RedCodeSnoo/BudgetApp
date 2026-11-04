namespace BudgetApp.Core.Operations;

/// <summary>
/// Ce qui compte comme « une opération sur un compte » pour la règle du solde initial (§7, point 32(f) du §28) : toute opération, effective ou prévue,
/// de n'importe quel type, qui a le compte pour compte concerné ou pour destinataire d'un virement. Le périmètre exact (séries, opérations prévues, virements)
/// reste à préciser ; cette définition est celle de l'implémentation en attendant. Utilisée avec <see cref="Accounts.InitialBalanceRule"/>.
/// </summary>
public static class OperationUsage
{
    public static bool InvolvesAccount(Operation operation, long accountId)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation.AccountId == accountId || operation.DestinationAccountId == accountId;
    }

    public static bool HasOperations(IEnumerable<Operation> operations, long accountId)
    {
        ArgumentNullException.ThrowIfNull(operations);
        return operations.Any(operation => InvolvesAccount(operation, accountId));
    }
}
