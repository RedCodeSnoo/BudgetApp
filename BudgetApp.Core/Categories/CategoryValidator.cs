using BudgetApp.Core.Accounts;

namespace BudgetApp.Core.Categories;

/// <summary>
/// Valide la saisie d'une catégorie : nom (mêmes règles que les comptes), type obligatoire, couleur et icône facultatives.
/// La couleur reprend la palette de dix couleurs des comptes.
/// </summary>
public static class CategoryValidator
{
    public static CategoryValidationResult Validate(CategoryInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var errors = new List<CategoryError>();

        var name = NameRules.Validate(input.Name);
        switch (name.Error)
        {
            case NameError.InvalidText:
                errors.Add(CategoryError.NameInvalidText);
                break;
            case NameError.ControlCharacter:
                errors.Add(CategoryError.NameHasControlCharacter);
                break;
            case NameError.Empty:
                errors.Add(CategoryError.NameEmpty);
                break;
            case NameError.TooLong:
                errors.Add(CategoryError.NameTooLong);
                break;
        }

        if (!Enum.IsDefined(input.Kind))
            errors.Add(CategoryError.KindInvalid);

        if (input.ColorKey is not null && !AccountColors.IsValid(input.ColorKey))
            errors.Add(CategoryError.ColorInvalid);

        if (input.IconKey is not null && !CategoryIcons.IsValid(input.IconKey))
            errors.Add(CategoryError.IconInvalid);

        return errors.Count == 0
            ? new CategoryValidationResult(errors, input with { Name = name.Name })
            : new CategoryValidationResult(errors, null);
    }
}
