using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Données saisies pour créer ou modifier une opération. Pour un ajustement, <paramref name="Amount"/> est l'écart déjà calculé
/// (voir <see cref="AdjustmentCalculator"/>) et <paramref name="ObservedBalance"/> le solde constaté saisi.
/// L'existence des comptes et de la catégorie est vérifiée avec le <see cref="OperationContext"/>.
/// </summary>
public sealed record OperationInput(
    OperationType Type,
    DateOnly Date,
    string? Description,
    Money Amount,
    long AccountId,
    long? DestinationAccountId,
    long? CategoryId,
    string? Note,
    Money? ObservedBalance,
    string? Reason);
