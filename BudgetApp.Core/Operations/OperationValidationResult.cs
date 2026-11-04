namespace BudgetApp.Core.Operations;

/// <summary>Résultat de la validation d'une saisie d'opération.</summary>
/// <param name="Errors">Toutes les erreurs trouvées, dans un ordre stable ; vide si la saisie est valide.</param>
/// <param name="Valid">La saisie avec ses textes normalisés ; <c>null</c> s'il y a au moins une erreur.</param>
public sealed record OperationValidationResult(IReadOnlyList<OperationError> Errors, OperationInput? Valid)
{
    public bool IsValid => Errors.Count == 0;
}
