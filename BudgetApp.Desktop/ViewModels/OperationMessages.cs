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
    public const string DestinationRequired = "Choisissez le compte destinataire.";
    public const string TransferNeedsTwoAccounts = "Un virement demande deux comptes actifs : créez-en un second pour l'utiliser.";
    public const string DefaultAdjustmentDescription = "Ajustement de solde";
    public const string AdjustmentDateInFuture = "La date d'un ajustement ne peut pas être postérieure à aujourd'hui.";
    public const string NegativeBalanceTitle = "Solde négatif";
    public const string BalanceOverflow = "Un solde dépasse la capacité de calcul de l'application.";
    public const string BalanceUnreadable = "Le solde du compte n'a pas pu être lu.";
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

    public static string ForDestination(OperationError error) => error switch
    {
        OperationError.DestinationRequired => DestinationRequired,
        OperationError.SameAccount => "Le compte source et le compte destinataire doivent être différents.",
        OperationError.DestinationMissing => "Ce compte n'existe plus. Choisissez-en un autre.",
        OperationError.DestinationArchived => AccountArchived,
        _ => "Le compte destinataire n'est pas valide.",
    };

    public static string KeptTransferNotice(DeletedAccountMark mark) => mark == DeletedAccountMark.SourceDeleted
        ? "Le compte d'origine de ce virement a été supprimé. Vous pouvez corriger la date, le montant, la description et la note ; les comptes ne changent pas."
        : "Le compte destinataire de ce virement a été supprimé. Vous pouvez corriger la date, le montant, la description et la note ; les comptes ne changent pas.";

    public static string CategoryRemovedForNoCategoryType(string categoryName, string typeLabel) =>
        $"La catégorie « {categoryName} » a été retirée : un {typeLabel} n'a pas de catégorie.";

    public static string NegativeBalanceMessage(string accountName, string balanceText) =>
        $"Cet ajustement porte le solde du compte « {accountName} » à {balanceText}. Voulez-vous l'enregistrer quand même ?";

    /// <summary>L'effet d'un ajustement sur le solde : solde à la date, solde constaté, écart enregistré (ou conservé).</summary>
    public static string AdjustmentSummary(string dateText, string balanceBefore, string observed, string amount, bool amountKept) =>
        $"Solde du compte au {dateText} : {balanceBefore}\nSolde constaté : {observed}\n{(amountKept ? "Écart conservé" : "Écart enregistré")} : {amount}";

    /// <summary>Les refus des sous-opérations (§10, décisions D13.1 à D13.3), en une phrase par refus.</summary>
    public static string ForSplits(System.Collections.Generic.IEnumerable<SplitError> errors) => string.Join(" ", System.Linq.Enumerable.Select(errors, error => error switch
    {
        SplitError.NotAllowedForType => "Seules les dépenses et les revenus peuvent être détaillés.",
        SplitError.NameEmpty => "Chaque sous-opération doit avoir un nom.",
        SplitError.NameTooLong => "Le nom d'une sous-opération ne doit pas dépasser 100 caractères.",
        SplitError.NameInvalid => "Le nom d'une sous-opération contient des caractères non autorisés.",
        SplitError.AmountNotPositive => "Le montant d'une sous-opération doit être supérieur à zéro.",
        SplitError.CategoryMissing => "Chaque sous-opération doit avoir une catégorie.",
        SplitError.CategoryKindMismatch => "La catégorie d'une sous-opération doit être du même type que l'opération (dépense ou revenu).",
        SplitError.TotalExceedsParent => "La somme des sous-opérations dépasse le montant de l'opération.",
        _ => "Les sous-opérations ne sont pas valides.",
    }));

    public static string ForCategory(OperationError error) => error switch
    {
        OperationError.CategoryMissing => "Cette catégorie n'existe plus. Choisissez-en une autre ou aucune.",
        OperationError.CategoryKindMismatch or OperationError.CategoryNotAllowed => "Cette catégorie ne correspond pas au type de l'opération.",
        _ => "La catégorie n'est pas valide.",
    };

    public static string ForReason(OperationError error) => error switch
    {
        OperationError.ReasonInvalidText => "Le motif contient des caractères non valides.",
        OperationError.ReasonHasControlCharacter => "Le motif ne peut contenir ni tabulation ni saut de ligne.",
        OperationError.ReasonTooLong => $"Le motif ne peut pas dépasser {OperationLimits.ReasonMaxLength} caractères.",
        _ => "Le motif n'est pas valide.",
    };

    public static string ForAmount(OperationError error) => error switch
    {
        OperationError.AmountNotPositive => "Le montant doit être strictement positif.",
        OperationError.AdjustmentAmountZero => "Le solde constaté est déjà le solde du compte à cette date : il n'y a rien à corriger.",
        OperationError.ObservedBalanceRequired => "Saisissez le solde constaté.",
        _ => "Le montant n'est pas valide.",
    };

    public static string CategoryRemoved(string categoryName, string typeLabel) =>
        $"La catégorie « {categoryName} » ne correspond plus au type {typeLabel} : elle a été retirée. Vous pouvez en choisir une autre.";

    public static string DeleteMessage(string description, string dateText, string amountText) =>
        $"L'opération « {description} » du {dateText} ({amountText}) sera supprimée définitivement et les soldes seront recalculés.";

    public static string DeleteAdjustmentMessage(string description, string dateText, string amountText) =>
        $"L'ajustement « {description} » du {dateText} ({amountText}) sera supprimé définitivement. Le solde du compte sera recalculé ; le solde initial n'est pas modifié.";

    public static string DeleteTransferMessage(string description, string dateText, string amountText, string accountsText) =>
        $"Le virement « {description} » du {dateText} ({accountsText}, {amountText}) sera supprimé définitivement. Les soldes des comptes concernés seront recalculés.";
}
