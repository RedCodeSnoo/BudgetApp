using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Messages en français des erreurs de saisie d'un compte. Les règles elles-mêmes sont dans <c>Core</c> ; ici, seulement le texte.</summary>
internal static class AccountMessages
{
    public const string DuplicateName = "Ce nom est déjà utilisé par un autre compte.";
    public const string TypeRequired = "Choisissez un type de compte.";
    public const string TypeNotFound = "Ce type n'existe plus. Choisissez-en un autre.";
    public const string NewTypeDuplicate = "Ce type existe déjà : choisissez-le dans la liste.";
    public const string InitialBalanceLocked = "Le solde initial d'un compte archivé ne peut pas être modifié.";
    public const string InitialBalanceLockedByOperations = "Le solde initial ne peut plus être modifié : au moins une opération concerne ce compte.";
    public const string DuplicateTypeName = "Ce nom est déjà utilisé par un autre type.";

    public static string ArchiveMessage(string name) =>
        $"Le compte « {name} » ne comptera plus dans le patrimoine total. Il reste consultable et vous pourrez le réactiver à tout moment.";

    public static string ReactivateMessage(string name) =>
        $"Le compte « {name} » comptera de nouveau dans le patrimoine total.";

    public static string DeleteMessage(string name, AccountDeletionSummary summary)
    {
        var message = $"Cette action est irréversible : le compte « {name} » sera supprimé définitivement, sans copie conservée dans l'application.";
        if (summary.DeletedCount > 0)
            message += $" {Count(summary.DeletedCount, "opération sera supprimée", "opérations seront supprimées")} avec lui.";
        if (summary.KeptTransferCount > 0)
            message += $" {Count(summary.KeptTransferCount, "virement sera conservé", "virements seront conservés")} sur l'autre compte, avec la mention « compte supprimé ».";
        return message;
    }

    private static string Count(int count, string singular, string plural) => $"{count} {(count > 1 ? plural : singular)}";

    public const string AccountGone = "Ce compte n'existe plus. La liste a été mise à jour.";

    /// <summary>Refus du nom dans la fenêtre « Nouveau type » ou « Renommer le type ».</summary>
    public static string ForTypeFormName(NameError error) => error switch
    {
        NameError.InvalidText => "Le nom contient des caractères non valides.",
        NameError.ControlCharacter => "Le nom ne peut contenir ni tabulation ni saut de ligne.",
        NameError.Empty => "Saisissez un nom de type.",
        NameError.TooLong => $"Le nom ne peut pas dépasser {NameRules.MaxLength} caractères.",
        _ => "Le nom n'est pas valide.",
    };

    /// <summary>Message affiché quand la suppression d'un type est refusée parce que des comptes, actifs ou archivés, l'utilisent.</summary>
    public static string TypeInUse(string typeName, IEnumerable<Account> accounts)
    {
        var names = string.Join(", ", accounts
            .OrderBy(account => account, AccountOrdering.Instance)
            .Select(account => account.State == AccountState.Archived ? account.Name + " (archivé)" : account.Name));
        return $"Le type « {typeName} » est utilisé par : {names}. Changez leur type ou supprimez-les avant de supprimer ce type.";
    }

    public static string For(AccountError error) => error switch
    {
        AccountError.NameInvalidText => "Le nom contient des caractères non valides.",
        AccountError.NameHasControlCharacter => "Le nom ne peut contenir ni tabulation ni saut de ligne.",
        AccountError.NameEmpty => "Saisissez un nom.",
        AccountError.NameTooLong => $"Le nom ne peut pas dépasser {NameRules.MaxLength} caractères.",
        AccountError.ColorInvalid => "Choisissez une couleur.",
        AccountError.IconInvalid => "Cette icône n'existe pas.",
        AccountError.OverdraftLimitNegative => "La limite de découvert doit être positive ou nulle.",
        _ => "La saisie n'est pas valide.",
    };

    public static string ForTypeName(NameError error) => error switch
    {
        NameError.InvalidText => "Le nom du type contient des caractères non valides.",
        NameError.ControlCharacter => "Le nom du type ne peut contenir ni tabulation ni saut de ligne.",
        NameError.Empty => "Saisissez le nom du nouveau type.",
        NameError.TooLong => $"Le nom du type ne peut pas dépasser {NameRules.MaxLength} caractères.",
        _ => "Le nom du type n'est pas valide.",
    };

    public static string For(MoneyParseError error) => error switch
    {
        MoneyParseError.Empty => "Saisissez un montant.",
        MoneyParseError.InvalidFormat => "Ce montant n'est pas valide. Exemple : 1\u202F234,50",
        MoneyParseError.AmbiguousSeparator => "Ce montant est ambigu : utilisez la virgule pour les centimes (1234,50).",
        MoneyParseError.TooManyDecimals => "Un montant a au plus deux décimales.",
        MoneyParseError.OutOfRange => "Ce montant est trop grand.",
        _ => "Ce montant n'est pas valide.",
    };
}
