namespace BudgetApp.Core.Operations;

/// <summary>
/// Ce que la suppression d'un compte fait à ses opérations, en nombres, pour la fenêtre de confirmation (§7.4, point 30 du §28) :
/// combien d'opérations seront supprimées avec le compte et combien de virements seront conservés avec la mention « compte supprimé ».
/// Les nombres viennent de <see cref="AccountDeletionRule"/> : le résumé ne décide rien lui-même.
/// </summary>
/// <param name="DeletedCount">Opérations supprimées avec le compte (dépenses, revenus, ajustements, virement qui ne relierait plus aucun compte).</param>
/// <param name="KeptTransferCount">Virements conservés sur le compte restant, avec la mention.</param>
public sealed record AccountDeletionSummary(int DeletedCount, int KeptTransferCount)
{
    public bool HasOperations => DeletedCount > 0 || KeptTransferCount > 0;

    public static AccountDeletionSummary Of(long accountId, IEnumerable<Operation> operations)
    {
        ArgumentNullException.ThrowIfNull(operations);

        var deleted = 0;
        var kept = 0;
        foreach (var operation in operations)
        {
            switch (AccountDeletionRule.EffectOn(operation, accountId))
            {
                case AccountDeletionEffect.Delete:
                    deleted++;
                    break;
                case AccountDeletionEffect.Keep:
                    kept++;
                    break;
            }
        }

        return new AccountDeletionSummary(deleted, kept);
    }
}
