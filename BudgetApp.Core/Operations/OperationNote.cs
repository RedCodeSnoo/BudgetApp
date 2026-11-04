using System.Globalization;
using System.Text;

namespace BudgetApp.Core.Operations;

/// <summary>Raison pour laquelle une note est refusée.</summary>
public enum NoteError
{
    None,

    /// <summary>Le texte contient des caractères Unicode invalides (par exemple un demi-caractère isolé).</summary>
    InvalidText,

    /// <summary>Le texte contient un caractère de contrôle autre qu'un saut de ligne, ou un séparateur de ligne ou de paragraphe Unicode.</summary>
    ForbiddenCharacter,

    /// <summary>La note dépasse la longueur maximale.</summary>
    TooLong,
}

/// <summary>Résultat de la validation d'une note. <see cref="Text"/> est la note normalisée, ou <c>null</c> si elle est absente ou refusée.</summary>
public readonly record struct NoteValidation(NoteError Error, string? Text)
{
    public bool IsValid => Error == NoteError.None;
}

/// <summary>
/// Règles de la note facultative d'une opération : normalisation NFC, sauts de ligne autorisés (ramenés à un seul saut de ligne),
/// autres caractères de contrôle refusés, espaces et sauts de ligne extérieurs supprimés, 500 caractères visibles au plus.
/// Une note vide ou faite d'espaces est une note absente. Rien ici ne dépend de la culture de la machine.
/// </summary>
public static class OperationNote
{
    /// <summary>Ordre de priorité des refus : texte invalide, caractère interdit, note trop longue.</summary>
    public static NoteValidation Validate(string? input)
    {
        if (input is null)
            return new NoteValidation(NoteError.None, null);

        string normalized;
        try
        {
            normalized = input.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return new NoteValidation(NoteError.InvalidText, null);
        }

        foreach (var c in normalized)
        {
            if (c is '\n' or '\r')
                continue;

            if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
                return new NoteValidation(NoteError.ForbiddenCharacter, null);
        }

        var text = normalized.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        if (text.Length == 0)
            return new NoteValidation(NoteError.None, null);

        if (new StringInfo(text).LengthInTextElements > OperationLimits.NoteMaxLength)
            return new NoteValidation(NoteError.TooLong, null);

        return new NoteValidation(NoteError.None, text);
    }
}
