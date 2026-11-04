namespace BudgetApp.Core.Operations;

/// <summary>Effet de la suppression d'un compte sur une opération.</summary>
public enum AccountDeletionEffect
{
    /// <summary>L'opération ne concerne pas le compte supprimé : rien ne change.</summary>
    Unaffected,

    /// <summary>L'opération est supprimée avec le compte.</summary>
    Delete,

    /// <summary>L'opération est conservée sur le compte restant, avec la mention « compte supprimé » et sans le nom de l'ancien compte.</summary>
    Keep,
}

/// <summary>
/// Suppression définitive d'un compte et opérations (§7.4, point 30 du §28, versions 2.6 et 2.9) : les dépenses, revenus et ajustements du compte
/// sont supprimés avec lui ; un virement est conservé sur le compte restant, avec une mention explicite (« compte d'origine supprimé » pour un virement reçu,
/// « compte destinataire supprimé » pour un virement envoyé, dont le débit est maintenu) ; le nom de l'ancien compte n'est jamais conservé.
/// Si les deux comptes d'un virement sont supprimés l'un après l'autre, le virement ne relie plus rien et disparaît.
/// </summary>
public static class AccountDeletionRule
{
    public static AccountDeletionEffect EffectOn(Operation operation, long deletedAccountId)
    {
        ArgumentNullException.ThrowIfNull(operation);

        if (operation.Type != OperationType.Transfer)
            return operation.AccountId == deletedAccountId ? AccountDeletionEffect.Delete : AccountDeletionEffect.Unaffected;

        var touchesSource = operation.AccountId == deletedAccountId;
        var touchesDestination = operation.DestinationAccountId == deletedAccountId;
        if (!touchesSource && !touchesDestination)
            return AccountDeletionEffect.Unaffected;

        var remainingSource = touchesSource ? null : operation.AccountId;
        var remainingDestination = touchesDestination ? null : operation.DestinationAccountId;
        return remainingSource is null && remainingDestination is null ? AccountDeletionEffect.Delete : AccountDeletionEffect.Keep;
    }

    /// <summary>
    /// L'opération telle qu'elle est après la suppression du compte : inchangée, conservée avec la mention, ou <c>null</c> si elle est supprimée.
    /// </summary>
    public static Operation? Apply(Operation operation, long deletedAccountId)
    {
        switch (EffectOn(operation, deletedAccountId))
        {
            case AccountDeletionEffect.Delete:
                return null;
            case AccountDeletionEffect.Keep:
                return operation.AccountId == deletedAccountId
                    ? operation with { AccountId = null, DeletedMark = DeletedAccountMark.SourceDeleted }
                    : operation with { DestinationAccountId = null, DeletedMark = DeletedAccountMark.DestinationDeleted };
            default:
                return operation;
        }
    }
}
