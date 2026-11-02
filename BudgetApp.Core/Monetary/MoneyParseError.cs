namespace BudgetApp.Core.Monetary;

/// <summary>
/// Raison pour laquelle un texte saisi n'a pas pu être converti en montant.
/// Quand plusieurs raisons s'appliquent, la première rencontrée dans l'ordre de contrôle de <see cref="MoneyParser"/> est retenue.
/// Les messages destinés à l'utilisateur sont écrits dans l'interface, pas ici.
/// </summary>
public enum MoneyParseError
{
    /// <summary>Texte absent, vide ou composé uniquement d'espaces autorisés.</summary>
    Empty,

    /// <summary>Caractère interdit ou structure incorrecte (signe, espaces, zéros de tête, séparateur mal placé…).</summary>
    InvalidFormat,

    /// <summary>Deux séparateurs (virgule ou point) ou plus : le sens de la saisie est ambigu.</summary>
    AmbiguousSeparator,

    /// <summary>Plus de deux chiffres après le séparateur décimal : refusé, jamais arrondi.</summary>
    TooManyDecimals,

    /// <summary>Montant en dehors de la capacité de l'entier 64 bits en centimes.</summary>
    OutOfRange,
}
