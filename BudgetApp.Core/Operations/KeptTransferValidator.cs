using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Données modifiables d'un virement conservé après la suppression de l'un de ses comptes (décision de la version 2.10) :
/// la date, le montant, la description et la note. Les comptes et la mention « compte supprimé » ne changent pas.
/// </summary>
public sealed record KeptTransferInput(DateOnly Date, string? Description, Money Amount, string? Note);

/// <summary>Résultat de la validation d'un <see cref="KeptTransferInput"/>.</summary>
/// <param name="Errors">Toutes les erreurs trouvées, dans un ordre stable ; vide si la saisie est valide.</param>
/// <param name="Valid">La saisie avec ses textes normalisés ; <c>null</c> s'il y a au moins une erreur.</param>
public sealed record KeptTransferValidationResult(IReadOnlyList<OperationError> Errors, KeptTransferInput? Valid)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Valide la modification d'un virement conservé : description obligatoire, note facultative et montant strictement positif,
/// avec les mêmes règles et les mêmes erreurs que pour une saisie ordinaire (<see cref="OperationValidator"/>). Aucun compte n'est examiné :
/// ils ne changent pas. Il n'y a pas de date limite : un virement peut être daté dans le futur (il est alors prévu).
/// </summary>
public static class KeptTransferValidator
{
    public static KeptTransferValidationResult Validate(KeptTransferInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var errors = new List<OperationError>();

        var description = NameRules.Validate(input.Description, OperationLimits.DescriptionMaxLength);
        switch (description.Error)
        {
            case NameError.InvalidText:
                errors.Add(OperationError.DescriptionInvalidText);
                break;
            case NameError.ControlCharacter:
                errors.Add(OperationError.DescriptionHasControlCharacter);
                break;
            case NameError.Empty:
                errors.Add(OperationError.DescriptionEmpty);
                break;
            case NameError.TooLong:
                errors.Add(OperationError.DescriptionTooLong);
                break;
        }

        var note = OperationNote.Validate(input.Note);
        switch (note.Error)
        {
            case NoteError.InvalidText:
                errors.Add(OperationError.NoteInvalidText);
                break;
            case NoteError.ForbiddenCharacter:
                errors.Add(OperationError.NoteHasForbiddenCharacter);
                break;
            case NoteError.TooLong:
                errors.Add(OperationError.NoteTooLong);
                break;
        }

        if (input.Amount.Sign <= 0)
            errors.Add(OperationError.AmountNotPositive);

        return errors.Count == 0
            ? new KeptTransferValidationResult(errors, input with { Description = description.Name, Note = note.Text })
            : new KeptTransferValidationResult(errors, null);
    }
}
