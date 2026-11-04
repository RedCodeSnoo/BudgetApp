using BudgetApp.Core.Operations;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Messages en français des refus et des confirmations de la saisie d'une opération. Les règles elles-mêmes sont dans <c>Core</c> et le dépôt ; ici, seulement le texte.</summary>
internal static class OperationMessages
{
    public const string DateInvalid = "Saisissez une date au format jj/mm/aaaa.";
    public const string AccountRequired = "Choisissez un compte.";
    public const string AccountArchived = "Ce compte est archivé : aucune opération ne peut l'utiliser.";
    public const string NotFound = "Cette opération n'existe plus. La liste a été actualisée.";
    public const string NoActiveAccount = "Créez d'abord un compte actif (page Comptes) : une opération doit concerner un compte.";
    public const string PlannedNotice = "Date future : l'opération sera prévue et ne comptera dans les soldes qu'à partir de cette date.";

    public static string ForDescription(OperationError error) => error switch
    {
        OperationError.DescriptionInvalidText => "La description contient des caractères non valides.",
        OperationError.DescriptionHasControlCharacter => "La description ne peut contenir ni tabulation ni saut de ligne.",
        OperationError.DescriptionEmpty => "Saisissez une description.",
        OperationError.DescriptionTooLong => $"La description ne peut pas dépasser {OperationLimits.DescriptionMaxLength} caractères.",
        _ => "La description n'est pas valide.",
    };

    public static string ForNote(OperationError error) => error switch
    {
        OperationError.NoteInvalidText => "La note contient des caractères non valides.",
        OperationError.NoteHasForbiddenCharacter => "La note contient un caractère interdit.",
        OperationError.NoteTooLong => $"La note ne peut pas dépasser {OperationLimits.NoteMaxLength} caractères.",
        _ => "La note n'est pas valide.",
    };

    public static string ForAccount(OperationError error) => error switch
    {
        OperationError.AccountMissing => "Ce compte n'existe plus. Choisissez-en un autre.",
        OperationError.AccountArchived => AccountArchived,
        _ => "Le compte n'est pas valide.",
    };

    public static string ForCategory(OperationError error) => error switch
    {
        OperationError.CategoryMissing => "Cette catégorie n'existe plus. Choisissez-en une autre ou aucune.",
        OperationError.CategoryKindMismatch or OperationError.CategoryNotAllowed => "Cette catégorie ne correspond pas au type de l'opération.",
        _ => "La catégorie n'est pas valide.",
    };

    public static string ForAmount(OperationError error) => error switch
    {
        OperationError.AmountNotPositive => "Le montant doit être strictement positif.",
        _ => "Le montant n'est pas valide.",
    };

    public static string CategoryRemoved(string categoryName, string typeLabel) =>
        $"La catégorie « {categoryName} » ne correspond plus au type {typeLabel} : elle a été retirée. Vous pouvez en choisir une autre.";

    public static string DeleteMessage(string description, string dateText, string amountText) =>
        $"L'opération « {description} » du {dateText} ({amountText}) sera supprimée définitivement et les soldes seront recalculés.";
}
