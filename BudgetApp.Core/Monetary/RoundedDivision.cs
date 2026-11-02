namespace BudgetApp.Core.Monetary;

/// <summary>
/// Division entière arrondie à l'entier le plus proche, calculée exactement (cahier des charges §28, points 20 et 28) :
/// la moitié exacte est arrondie en s'éloignant de zéro, et l'arrondi n'a lieu qu'une seule fois, sur le résultat final.
/// Aucun nombre à virgule n'intervient, et le résultat ne dépend ni de la culture ni de l'heure.
/// </summary>
public static class RoundedDivision
{
    private static readonly UInt128 MaxPositiveMagnitude = (UInt128)Int128.MaxValue;

    // Valeur absolue du plus petit entier : 2^127, qui n'existe pas en positif.
    private static readonly UInt128 MaxNegativeMagnitude = (UInt128)Int128.MaxValue + UInt128.One;

    /// <summary>
    /// Quotient arrondi à l'entier le plus proche ; une moitié exacte est arrondie en s'éloignant de zéro.
    /// Lève une <see cref="DivideByZeroException"/> si le dénominateur est nul,
    /// et une <see cref="OverflowException"/> si le résultat ne tient pas dans l'entier (seul cas : le plus petit entier divisé par -1).
    /// </summary>
    public static Int128 Divide(Int128 numerator, Int128 denominator)
    {
        if (denominator == Int128.Zero)
            throw new DivideByZeroException("Le dénominateur ne peut pas être nul.");

        // Le résultat est négatif si et seulement si les deux signes diffèrent.
        var negative = (numerator < Int128.Zero) != (denominator < Int128.Zero);

        var numeratorMagnitude = Magnitude(numerator);
        var denominatorMagnitude = Magnitude(denominator);

        var quotient = numeratorMagnitude / denominatorMagnitude;
        var remainder = numeratorMagnitude % denominatorMagnitude;

        // Le reste est strictement inférieur au dénominateur : la soustraction ne descend jamais sous zéro, et rien n'est doublé.
        // Un reste au moins égal à la moitié (donc la moitié exacte aussi) augmente la valeur absolue du quotient.
        // Cette augmentation n'a lieu que pour un dénominateur d'au moins 2, donc le quotient reste très en dessous de la capacité.
        if (remainder >= denominatorMagnitude - remainder)
            quotient += UInt128.One;

        if (negative)
        {
            if (quotient > MaxNegativeMagnitude)
                throw new OverflowException("Le résultat dépasse la capacité de l'entier utilisé.");

            // Le plus petit entier n'a pas d'opposé : il est retourné directement, sans négation.
            return quotient == MaxNegativeMagnitude ? Int128.MinValue : -(Int128)quotient;
        }

        if (quotient > MaxPositiveMagnitude)
            throw new OverflowException("Le résultat dépasse la capacité de l'entier utilisé.");

        return (Int128)quotient;
    }

    // Valeur absolue dans un entier non signé : pour un négatif, complément à un puis plus un (valable pour le plus petit entier).
    private static UInt128 Magnitude(Int128 value) =>
        value < Int128.Zero ? (UInt128)(~value) + UInt128.One : (UInt128)value;
}
