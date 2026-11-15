using BudgetApp.Core.Categories;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Messages en français des refus et des confirmations de la page Catégories. Les règles elles-mêmes sont dans <c>Core</c> et le dépôt ; ici, seulement le texte.</summary>
internal static class CategoryMessages
{
    public const string KindLockedHelp = "Le type n'est plus modifiable : au moins une opération utilise cette catégorie.";

    public const string NotFound = "Cette catégorie n'existe plus. La liste a été actualisée.";

    public static string DuplicateName(CategoryKind kind) => kind == CategoryKind.Income
        ? "Ce nom est déjà utilisé par une autre catégorie de revenu."
        : "Ce nom est déjà utilisé par une autre catégorie de dépense.";

    public static string ForName(CategoryError error) => error switch
    {
        CategoryError.NameInvalidText => "Le nom contient des caractères non valides.",
        CategoryError.NameHasControlCharacter => "Le nom ne peut contenir ni tabulation ni saut de ligne.",
        CategoryError.NameEmpty => "Saisissez un nom.",
        CategoryError.NameTooLong => $"Le nom ne peut pas dépasser {Core.Accounts.NameRules.MaxLength} caractères.",
        CategoryError.KindInvalid => "Choisissez un type.",
        CategoryError.ColorInvalid => "Cette couleur n'existe pas.",
        CategoryError.IconInvalid => "Cette icône n'existe pas.",
        _ => "La saisie n'est pas valide.",
    };

    public static string DeleteMessage(string name) =>
        $"La catégorie « {name} » sera supprimée. Les opérations qui l'utilisent resteront, mais sans catégorie ; ses budgets éventuels, historique compris, seront supprimés.";
}
