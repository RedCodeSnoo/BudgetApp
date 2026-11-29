using System.Globalization;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Import;

/// <summary>
/// Lecture tolérante des dates et des montants des relevés bancaires, sans nombre à virgule : « 1 234,56 », « -12.50 », « 1.234,56 », « (12,00) »,
/// « 12,5 € ». Le séparateur décimal est le dernier point ou la dernière virgule suivi d'un ou deux chiffres ; les autres sont des séparateurs de
/// milliers. Plus de deux décimales est refusé (pas d'arrondi silencieux).
/// </summary>
public static class StatementValues
{
    /// <summary>Longueur maximale d'un texte de cellule cité dans un message d'erreur.</summary>
    public const int PreviewLength = 40;

    /// <summary>
    /// Le texte d'une cellule tel qu'on peut le citer dans un message : retours à la ligne et espaces répétés ramenés à une espace, raccourci à
    /// <see cref="PreviewLength"/> caractères (correction du 2026-11-29 : un libellé de plusieurs lignes cité en entier remplissait la fenêtre).
    /// </summary>
    public static string Preview(string? text)
    {
        var single = System.Text.RegularExpressions.Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim();
        return single.Length <= PreviewLength ? single : single[..(PreviewLength - 1)].TrimEnd() + "…";
    }

    private const string EuroSign = "€";
    private const char MinusSign = '−';
    private const char Apostrophe = (char)0x27; // séparateur de milliers suisse

    private static readonly string[] DateFormats =
        ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yy", "d/M/yy", "yyyy-MM-dd", "dd-MM-yyyy", "dd.MM.yyyy", "yyyyMMdd", "dd-MM-yy", "dd.MM.yy"];

    public static bool TryParseDate(string? text, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var value = text.Trim();
        // OFX : « 20261103 », « 20261103120000 », « 20261103120000[+1:CET] » : seuls les huit premiers chiffres comptent.
        if (value.Length >= 8 && value[..8].All(char.IsAsciiDigit) && (value.Length == 8 || !char.IsAsciiDigit(value[8]) || value.Length >= 14))
            value = value[..8];
        return DateOnly.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
            && date.Year is >= 1900 and <= 2200;
    }

    /// <summary>
    /// Lit un montant signé. Refuse plus de deux décimales et le cas ambigu d'un seul séparateur suivi de trois chiffres (« 1.234 » ou « 1,234 » :
    /// mille deux cent trente-quatre euros ou un euro vingt-trois ?) : rien n'est deviné.
    /// </summary>
    public static bool TryParseAmount(string? text, out Money amount)
    {
        amount = Money.Zero;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var value = text.Trim().Replace(EuroSign, string.Empty, StringComparison.Ordinal).Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase);
        value = new string(value.Where(c => !char.IsWhiteSpace(c) && c != Apostrophe).ToArray());
        var negative = false;
        if (value.Length >= 2 && value[0] == '(' && value[^1] == ')')
        {
            negative = true;
            value = value[1..^1];
        }

        if (value.Length > 0 && (value[0] == '-' || value[0] == MinusSign))
        {
            negative = !negative;
            value = value[1..];
        }
        else if (value.Length > 0 && value[0] == '+')
        {
            value = value[1..];
        }
        else if (value.Length > 0 && value[^1] == '-')
        {
            negative = !negative;
            value = value[..^1];
        }

        if (value.Length == 0 || !value.All(c => char.IsAsciiDigit(c) || c is ',' or '.') || !char.IsAsciiDigit(value[^1]))
            return false;

        var last = value.LastIndexOfAny([',', '.']);
        var integerPart = value;
        var decimalPart = string.Empty;
        if (last >= 0)
        {
            var digitsAfter = value.Length - last - 1;
            var separators = value.Count(c => c is ',' or '.');
            if (digitsAfter is 1 or 2)
            {
                integerPart = value[..last];
                decimalPart = value[(last + 1)..];
            }
            else if (digitsAfter != 3 || separators == 1)
            {
                return false;
            }

            // Les séparateurs restants sont des séparateurs de milliers : groupes de trois chiffres, un seul caractère, différent du décimal.
            if (!ValidThousands(integerPart, decimalPart.Length > 0 ? value[last] : null))
                return false;
            integerPart = integerPart.Replace(".", string.Empty, StringComparison.Ordinal).Replace(",", string.Empty, StringComparison.Ordinal);
        }

        if (integerPart.Length == 0)
            integerPart = "0";
        if (integerPart.Length > 17)
            return false;

        var cents = long.Parse(integerPart, CultureInfo.InvariantCulture) * 100
            + (decimalPart.Length == 0 ? 0 : long.Parse(decimalPart.PadRight(2, '0'), CultureInfo.InvariantCulture));
        amount = Money.FromCents(negative ? -cents : cents);
        return true;
    }

    private static bool ValidThousands(string integerPart, char? decimalSeparator)
    {
        var separators = integerPart.Where(c => c is ',' or '.').Distinct().ToList();
        if (separators.Count == 0)
            return true;
        if (separators.Count > 1 || separators[0] == decimalSeparator)
            return false;
        var groups = integerPart.Split(separators[0]);
        return groups[0].Length is >= 1 and <= 3 && groups.Skip(1).All(g => g.Length == 3);
    }
}
