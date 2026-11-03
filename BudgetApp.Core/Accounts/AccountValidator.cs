namespace BudgetApp.Core.Accounts;

/// <summary>Valide la saisie d'un compte : nom, couleur, icône et limite de découvert.</summary>
public static class AccountValidator
{
    public static AccountValidationResult Validate(AccountInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var errors = new List<AccountError>();

        var name = NameRules.Validate(input.Name);
        switch (name.Error)
        {
            case NameError.InvalidText:
                errors.Add(AccountError.NameInvalidText);
                break;
            case NameError.ControlCharacter:
                errors.Add(AccountError.NameHasControlCharacter);
                break;
            case NameError.Empty:
                errors.Add(AccountError.NameEmpty);
                break;
            case NameError.TooLong:
                errors.Add(AccountError.NameTooLong);
                break;
        }

        if (!AccountColors.IsValid(input.ColorKey))
            errors.Add(AccountError.ColorInvalid);

        if (input.IconKey is not null && !AccountIcons.IsValid(input.IconKey))
            errors.Add(AccountError.IconInvalid);

        if (input.OverdraftLimit is { Sign: < 0 })
            errors.Add(AccountError.OverdraftLimitNegative);

        return errors.Count == 0
            ? new AccountValidationResult(errors, input with { Name = name.Name })
            : new AccountValidationResult(errors, null);
    }
}
