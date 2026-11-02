namespace BudgetApp.Core.Monetary;

/// <summary>
/// Analyse d'un montant saisi (cahier des charges §28, point 21). Règles :
/// chiffres ASCII uniquement ; espaces U+0020, U+00A0 et U+202F ; signe « - » ou « − » collé aux chiffres ;
/// virgule ou point comme séparateur décimal (jamais comme séparateur de milliers), une ou deux décimales ;
/// milliers groupés par trois (premier groupe de 1 à 3 chiffres) ; pas de zéro de tête ; « € » facultatif en fin de saisie.
/// L'analyse ne dépend pas de la culture de la machine et ne lève aucune exception pour une saisie, quelle qu'elle soit.
/// </summary>
public static class MoneyParser
{
    private const char HyphenMinus = '-';
    private const char FullStop = '.';
    private const char OrdinarySpace = ' ';

    private const int GroupSize = 3;
    private const int MaxFirstGroupSize = 3;
    private const int MaxDecimals = 2;

    // La plus grande partie entière possible en centimes est 92 233 720 368 547 758 : 17 chiffres.
    // Avec au plus 17 chiffres, euros x 100 + centimes reste sous 10^19, donc dans un entier non signé 64 bits.
    private const int MaxIntegerDigits = 17;
    private const ulong CentsPerEuro = 100;
    private const ulong MaxPositiveCents = long.MaxValue;
    private const ulong MaxNegativeCents = (ulong)long.MaxValue + 1;

    /// <summary>
    /// Convertit le texte en montant. Ordre de contrôle, la première erreur trouvée est retournée :
    /// vide, caractère interdit, deux séparateurs ou plus, structure, plus de deux décimales, capacité.
    /// </summary>
    public static MoneyParseResult Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return MoneyParseResult.Failure(MoneyParseError.Empty);

        var span = text.AsSpan();

        // 1. Caractères : tout caractère hors de l'alphabet autorisé (y compris nul ou moitié de paire de substitution) est refusé.
        var hasContent = false;
        var separatorCount = 0;
        foreach (var character in span)
        {
            if (IsSpace(character))
                continue;

            hasContent = true;

            if (IsAsciiDigit(character) || IsMinus(character) || character == MoneyFormatter.EuroSign)
                continue;

            if (IsDecimalSeparator(character))
            {
                separatorCount++;
                continue;
            }

            return MoneyParseResult.Failure(MoneyParseError.InvalidFormat);
        }

        if (!hasContent)
            return MoneyParseResult.Failure(MoneyParseError.Empty);

        // 2. Séparateurs : deux ou plus, de n'importe quel type, rendent la saisie ambiguë.
        if (separatorCount >= 2)
            return MoneyParseResult.Failure(MoneyParseError.AmbiguousSeparator);

        // 3. Structure, sans aucun calcul.
        var index = 0;
        SkipSpaces(span, ref index);

        var negative = false;
        if (index < span.Length && IsMinus(span[index]))
        {
            negative = true;
            index++;
        }

        if (index >= span.Length || !IsAsciiDigit(span[index]))
            return MoneyParseResult.Failure(MoneyParseError.InvalidFormat);

        var integerStart = index;
        if (span[index] == '0')
        {
            // Zéro seul : un zéro de tête suivi d'un autre chiffre ou d'un groupe est refusé par la suite du contrôle.
            index++;
        }
        else
        {
            var firstGroupLength = CountDigits(span, index);
            index += firstGroupLength;

            while (index + 1 < span.Length && IsSpace(span[index]) && IsAsciiDigit(span[index + 1]))
            {
                // Un entier non groupé (plus de 3 chiffres) ne se mélange pas avec des groupes de milliers.
                if (firstGroupLength > MaxFirstGroupSize)
                    return MoneyParseResult.Failure(MoneyParseError.InvalidFormat);

                var groupLength = CountDigits(span, index + 1);
                if (groupLength != GroupSize)
                    return MoneyParseResult.Failure(MoneyParseError.InvalidFormat);

                index += 1 + groupLength;
            }
        }

        var integerEnd = index;

        var decimalStart = 0;
        var decimalLength = 0;
        if (index < span.Length && IsDecimalSeparator(span[index]))
        {
            index++;
            decimalStart = index;
            decimalLength = CountDigits(span, index);
            if (decimalLength == 0)
                return MoneyParseResult.Failure(MoneyParseError.InvalidFormat);

            index += decimalLength;
        }

        SkipSpaces(span, ref index);
        if (index < span.Length && span[index] == MoneyFormatter.EuroSign)
        {
            index++;
            SkipSpaces(span, ref index);
        }

        if (index != span.Length)
            return MoneyParseResult.Failure(MoneyParseError.InvalidFormat);

        // 4. Décimales en trop : refusées, jamais arrondies.
        if (decimalLength > MaxDecimals)
            return MoneyParseResult.Failure(MoneyParseError.TooManyDecimals);

        // 5. Capacité. Au-delà de 17 chiffres, le montant dépasse forcément le plus grand possible : aucun calcul n'est fait.
        if (CountDigitsIgnoringSpaces(span, integerStart, integerEnd) > MaxIntegerDigits)
            return MoneyParseResult.Failure(MoneyParseError.OutOfRange);

        ulong euros = 0;
        for (var position = integerStart; position < integerEnd; position++)
        {
            if (IsAsciiDigit(span[position]))
                euros = checked(euros * 10 + (ulong)(span[position] - '0'));
        }

        ulong decimalCents = 0;
        if (decimalLength >= 1)
            decimalCents = (ulong)(span[decimalStart] - '0') * 10;

        if (decimalLength == 2)
            decimalCents += (ulong)(span[decimalStart + 1] - '0');

        var cents = checked(euros * CentsPerEuro + decimalCents);

        // La borne négative est la valeur absolue de long.MinValue, qui ne peut pas s'obtenir par négation d'un long.
        var limit = negative ? MaxNegativeCents : MaxPositiveCents;
        if (cents > limit)
            return MoneyParseResult.Failure(MoneyParseError.OutOfRange);

        long signedCents;
        if (!negative)
            signedCents = (long)cents;
        else if (cents == MaxNegativeCents)
            signedCents = long.MinValue;
        else
            signedCents = -(long)cents;

        return MoneyParseResult.Success(Money.FromCents(signedCents));
    }

    private static bool IsSpace(char character) =>
        character == OrdinarySpace || character == MoneyFormatter.NonBreakingSpace || character == MoneyFormatter.ThousandsSeparator;

    private static bool IsMinus(char character) =>
        character == HyphenMinus || character == MoneyFormatter.MinusSign;

    private static bool IsDecimalSeparator(char character) =>
        character == MoneyFormatter.DecimalSeparator || character == FullStop;

    private static bool IsAsciiDigit(char character) => character >= '0' && character <= '9';

    private static void SkipSpaces(ReadOnlySpan<char> span, ref int index)
    {
        while (index < span.Length && IsSpace(span[index]))
            index++;
    }

    private static int CountDigits(ReadOnlySpan<char> span, int start)
    {
        var count = 0;
        while (start + count < span.Length && IsAsciiDigit(span[start + count]))
            count++;

        return count;
    }

    private static int CountDigitsIgnoringSpaces(ReadOnlySpan<char> span, int start, int end)
    {
        var count = 0;
        for (var position = start; position < end; position++)
        {
            if (IsAsciiDigit(span[position]))
                count++;
        }

        return count;
    }
}
