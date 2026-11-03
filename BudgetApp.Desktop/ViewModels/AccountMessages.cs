using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Messages en français des erreurs de saisie d'un compte. Les règles elles-mêmes sont dans <c>Core</c> ; ici, seulement le texte.</summary>
internal static class AccountMessages
{
    public const string DuplicateName = "Ce nom est déjà utilisé par un autre compte.";
    public const string TypeRequired = "Choisissez un type de compte.";
    public const string TypeNotFound = "Ce type n'existe plus. Choisissez-en un autre.";
    public const string NewTypeDuplicate = "Ce type existe déjà : choisissez-le dans la liste.";
    public const string InitialBalanceLocked = "Le solde initial d'un compte archivé ne peut pas être modifié.";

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
