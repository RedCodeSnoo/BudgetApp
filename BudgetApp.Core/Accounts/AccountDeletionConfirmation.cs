using System.Globalization;
using System.Text;

namespace BudgetApp.Core.Accounts;

/// <summary>Confirmation renforcée de la suppression d'un compte : l'utilisateur doit saisir le nom du compte (§7.4, version 2.7).</summary>
public static class AccountDeletionConfirmation
{
    /// <summary>
    /// Indique si le texte saisi correspond au nom du compte : insensible à la casse, sensible aux accents,
    /// après normalisation NFC et suppression des espaces extérieurs de la saisie. Un texte vide ou invalide ne correspond jamais.
    /// </summary>
    public static bool Matches(string accountName, string? typedText)
    {
        ArgumentNullException.ThrowIfNull(accountName);

        if (typedText is null)
            return false;

        string normalized;
        try
        {
            normalized = typedText.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var trimmed = TrimSpaces(normalized);
        return trimmed.Length > 0 && NameRules.AreSameName(accountName, trimmed);
    }

    private static string TrimSpaces(string text)
    {
        var start = 0;
        var end = text.Length;

        while (start < end && CharUnicodeInfo.GetUnicodeCategory(text[start]) == UnicodeCategory.SpaceSeparator)
            start++;

        while (end > start && CharUnicodeInfo.GetUnicodeCategory(text[end - 1]) == UnicodeCategory.SpaceSeparator)
            end--;

        return text.Substring(start, end - start);
    }
}
