namespace BudgetApp.Core.Operations;

/// <summary>État d'une opération (§6.3) : effective (comptabilisée) ou prévue (datée dans le futur).</summary>
public enum OperationState
{
    Effective,
    Planned,
}

/// <summary>
/// L'état d'une opération se déduit de sa date, sans statut saisi (point 12 du §28, version 2.9) : datée dans le futur, elle est prévue
/// et n'affecte ni le solde réel, ni les budgets, ni les statistiques ; à partir de sa date (jour inclus), elle est effective.
/// La date du jour est fournie par l'appelant (horloge injectée).
/// </summary>
public static class OperationStatus
{
    public static OperationState StateOn(DateOnly operationDate, DateOnly today) =>
        operationDate <= today ? OperationState.Effective : OperationState.Planned;
}
