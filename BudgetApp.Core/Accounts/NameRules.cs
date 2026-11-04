using System.Globalization;
using System.Text;

namespace BudgetApp.Core.Accounts;

/// <summary>
/// Règles communes aux noms de comptes et de types de comptes (cahier des charges §7, version 2.7) :
/// nom obligatoire, normalisation Unicode NFC, espaces extérieurs supprimés (espaces intérieurs conservés),
/// 50 caractères visibles au maximum (éléments de texte), caractères de contrôle refusés,
/// unicité sans distinction de casse mais accents significatifs.
/// Rien ici ne dépend de la culture de la machine : les résultats sont identiques partout.
/// </summary>
public static class NameRules
{
    /// <summary>Longueur maximale d'un nom, en caractères visibles (éléments de texte Unicode).</summary>
    public const int MaxLength = 50;

    /// <summary>
    /// Valide et normalise un nom saisi. Ordre de priorité des refus : texte invalide, caractère de contrôle,
    /// nom vide, nom trop long. Le contrôle des caractères de contrôle porte sur le texte entier, extrémités comprises :
    /// une tabulation ou un saut de ligne en bout de saisie est refusé, pas supprimé en silence.
    /// </summary>
    public static NameValidation Validate(string? input) => Validate(input, MaxLength);

    /// <summary>
    /// Même validation avec une longueur maximale différente (par exemple 100 caractères visibles pour la description d'une opération,
    /// cahier des charges §28, point 37). Les autres règles (NFC, espaces extérieurs, caractères de contrôle) sont identiques.
    /// </summary>
    /// <param name="maxLength">Longueur maximale en caractères visibles ; doit être strictement positive.</param>
    public static NameValidation Validate(string? input, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLength, 1);

        if (input is null)
            return new NameValidation(NameError.Empty, string.Empty);

        string normalized;
        try
        {
            normalized = input.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return new NameValidation(NameError.InvalidText, string.Empty);
        }

        foreach (var c in normalized)
        {
            if (IsForbiddenCharacter(c))
                return new NameValidation(NameError.ControlCharacter, string.Empty);
        }

        var trimmed = TrimSpaces(normalized);
        if (trimmed.Length == 0)
            return new NameValidation(NameError.Empty, string.Empty);

        if (new StringInfo(trimmed).LengthInTextElements > maxLength)
            return new NameValidation(NameError.TooLong, string.Empty);

        return new NameValidation(NameError.None, trimmed);
    }

    /// <summary>
    /// Clé d'unicité d'un nom déjà validé : majuscules invariantes, forme NFC. Deux noms sont le même nom si leurs clés sont égales ;
    /// les accents restent significatifs (« Epargne » et « Épargne » ont deux clés différentes).
    /// </summary>
    public static string ComparisonKey(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Normalize(NormalizationForm.FormC).ToUpperInvariant().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Indique si deux noms déjà validés sont le même nom (casse ignorée, accents significatifs).</summary>
    public static bool AreSameName(string left, string right) =>
        string.Equals(ComparisonKey(left), ComparisonKey(right), StringComparison.Ordinal);

    /// <summary>
    /// Clé de tri d'un nom déjà validé : normalisation, décomposition, retrait des marques diacritiques (accents), majuscules invariantes.
    /// Se compare avec une comparaison ordinale.
    /// </summary>
    public static string SortKey(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        var decomposed = name.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(c);
        }

        return builder.ToString().ToUpperInvariant();
    }

    /// <summary>Indique si le nom contient au moins une marque diacritique (c'est une « forme accentuée »).</summary>
    public static bool HasAccents(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                return true;
        }

        return false;
    }

    /// <summary>
    /// Compare deux noms pour le tri : clé de tri (ordinale), puis forme sans accent avant forme accentuée.
    /// Renvoie 0 si les deux noms sont indiscernables pour le tri : l'appelant départage alors par l'identifiant.
    /// </summary>
    public static int CompareForSort(string left, string right)
    {
        var byKey = string.CompareOrdinal(SortKey(left), SortKey(right));
        if (byKey != 0)
            return byKey;

        return HasAccents(left).CompareTo(HasAccents(right));
    }

    // Un caractère de contrôle ou un séparateur de ligne ou de paragraphe : tabulation, retour à la ligne, U+2028, U+2029…
    private static bool IsForbiddenCharacter(char c) =>
        CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    // Supprime uniquement les espaces (séparateurs d'espace Unicode) au début et à la fin.
    private static string TrimSpaces(string text)
    {
        var start = 0;
        var end = text.Length;

        while (start < end && IsSpace(text[start]))
            start++;

        while (end > start && IsSpace(text[end - 1]))
            end--;

        return text.Substring(start, end - start);
    }

    private static bool IsSpace(char c) => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;
}
