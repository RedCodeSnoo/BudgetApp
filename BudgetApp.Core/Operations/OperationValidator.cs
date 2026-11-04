using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Valide la saisie d'une opération (§8.1 à §8.4, points 22, 25, 32 et 37 du §28) : description obligatoire, note et motif facultatifs,
/// montant, comptes (existants, non archivés, deux comptes différents pour un virement), catégorie (seulement pour une dépense ou un revenu,
/// de même type), solde constaté d'un ajustement et date d'un ajustement. L'unicité n'est pas en jeu : une opération n'a pas de nom unique.
/// Les erreurs sont toutes rapportées, dans l'ordre : textes, type, montant, comptes, catégorie, ajustement.
/// </summary>
public static class OperationValidator
{
    public static OperationValidationResult Validate(OperationInput input, OperationContext context)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(context);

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

        var reason = ValidateReason(input, errors);

        if (!Enum.IsDefined(input.Type))
        {
            errors.Add(OperationError.TypeInvalid);
        }
        else
        {
            ValidateAmount(input, errors);
            ValidateAccounts(input, context, errors);
            ValidateCategory(input, context, errors);
            ValidateAdjustment(input, context, errors);
        }

        return errors.Count == 0
            ? new OperationValidationResult(errors, input with { Description = description.Name, Note = note.Text, Reason = reason })
            : new OperationValidationResult(errors, null);
    }

    private static string? ValidateReason(OperationInput input, List<OperationError> errors)
    {
        if (string.IsNullOrWhiteSpace(input.Reason))
            return null;

        if (input.Type != OperationType.Adjustment)
        {
            if (Enum.IsDefined(input.Type))
                errors.Add(OperationError.ReasonNotAllowed);
            return null;
        }

        var reason = NameRules.Validate(input.Reason, OperationLimits.ReasonMaxLength);
        switch (reason.Error)
        {
            case NameError.InvalidText:
                errors.Add(OperationError.ReasonInvalidText);
                return null;
            case NameError.ControlCharacter:
                errors.Add(OperationError.ReasonHasControlCharacter);
                return null;
            case NameError.TooLong:
                errors.Add(OperationError.ReasonTooLong);
                return null;
            default:
                return reason.Name;
        }
    }

    private static void ValidateAmount(OperationInput input, List<OperationError> errors)
    {
        if (input.Type == OperationType.Adjustment)
        {
            if (input.Amount.Sign == 0)
                errors.Add(OperationError.AdjustmentAmountZero);
        }
        else if (input.Amount.Sign <= 0)
        {
            errors.Add(OperationError.AmountNotPositive);
        }
    }

    private static void ValidateAccounts(OperationInput input, OperationContext context, List<OperationError> errors)
    {
        if (!context.Accounts.TryGetValue(input.AccountId, out var state))
            errors.Add(OperationError.AccountMissing);
        else if (state == AccountState.Archived)
            errors.Add(OperationError.AccountArchived);

        if (input.Type != OperationType.Transfer)
        {
            if (input.DestinationAccountId is not null)
                errors.Add(OperationError.DestinationNotAllowed);
            return;
        }

        if (input.DestinationAccountId is not { } destination)
        {
            errors.Add(OperationError.DestinationRequired);
            return;
        }

        if (destination == input.AccountId)
            errors.Add(OperationError.SameAccount);
        else if (!context.Accounts.TryGetValue(destination, out var destinationState))
            errors.Add(OperationError.DestinationMissing);
        else if (destinationState == AccountState.Archived)
            errors.Add(OperationError.DestinationArchived);
    }

    private static void ValidateCategory(OperationInput input, OperationContext context, List<OperationError> errors)
    {
        if (input.CategoryId is not { } categoryId)
            return;

        if (input.Type is OperationType.Transfer or OperationType.Adjustment)
        {
            errors.Add(OperationError.CategoryNotAllowed);
            return;
        }

        if (!context.Categories.TryGetValue(categoryId, out var kind))
        {
            errors.Add(OperationError.CategoryMissing);
            return;
        }

        var expected = input.Type == OperationType.Expense ? CategoryKind.Expense : CategoryKind.Income;
        if (kind != expected)
            errors.Add(OperationError.CategoryKindMismatch);
    }

    private static void ValidateAdjustment(OperationInput input, OperationContext context, List<OperationError> errors)
    {
        if (input.Type != OperationType.Adjustment)
        {
            if (input.ObservedBalance is not null)
                errors.Add(OperationError.ObservedBalanceNotAllowed);
            return;
        }

        if (input.ObservedBalance is null)
            errors.Add(OperationError.ObservedBalanceRequired);

        if (input.Date > context.Today)
            errors.Add(OperationError.AdjustmentDateInFuture);
    }
}
