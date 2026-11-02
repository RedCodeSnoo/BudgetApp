using System.Text;

namespace BudgetApp.Core.Monetary;

/// <summary>
/// Affichage français d'un montant : « 1 234,50 € » (cahier des charges §28, point 21).
/// Aucune donnée de culture de la machine n'est utilisée : les caractères sont écrits explicitement ci-dessous.
/// </summary>
public static class MoneyFormatter
{
    // Ces caractères sont partagés avec le futur analyseur de saisie, du même assemblage.
    internal const char ThousandsSeparator = '\u202F'; // espace fine insécable
    internal const char DecimalSeparator = ',';
    internal const char MinusSign = '\u2212';          // signe moins typographique, pas le tiret du clavier
    internal const char NonBreakingSpace = '\u00A0';   // espace insécable entre le montant et le symbole
    internal const char EuroSign = '\u20AC';

    private const int GroupSize = 3;
    private const ulong CentsPerEuro = 100;

    /// <summary>
    /// Texte du montant : groupes de milliers, virgule, toujours deux décimales, symbole « € ».
    /// Un montant négatif commence par le signe moins collé au premier chiffre ; zéro n'a jamais de signe.
    /// </summary>
    public static string Format(Money amount)
    {
        var cents = amount.Cents;

        // Valeur absolue sans négation de l'entier signé : l'opposé du plus petit montant n'existe pas dans cet entier.
        // Pour une valeur négative, le complément à un puis plus un donne la valeur absolue dans un entier non signé.
        var magnitude = cents < 0 ? (ulong)~cents + 1UL : (ulong)cents;

        var euros = magnitude / CentsPerEuro;
        var remainder = (int)(magnitude % CentsPerEuro);

        // Un entier 64 bits compte au plus 20 chiffres.
        Span<char> digits = stackalloc char[20];
        var position = digits.Length;
        do
        {
            digits[--position] = (char)('0' + (int)(euros % 10));
            euros /= 10;
        }
        while (euros != 0);

        var integerPart = digits[position..];
        var builder = new StringBuilder(32);

        if (cents < 0)
            builder.Append(MinusSign);

        for (var index = 0; index < integerPart.Length; index++)
        {
            if (index > 0 && (integerPart.Length - index) % GroupSize == 0)
                builder.Append(ThousandsSeparator);

            builder.Append(integerPart[index]);
        }

        builder.Append(DecimalSeparator);
        builder.Append((char)('0' + remainder / 10));
        builder.Append((char)('0' + remainder % 10));
        builder.Append(NonBreakingSpace);
        builder.Append(EuroSign);

        return builder.ToString();
    }
}
