using System.Text;

namespace BudgetApp.Core.Import;

public enum StatementFormat
{
    Csv,
    Ofx,
    Qif,
}

/// <summary>Point d'entrée de la lecture d'un relevé : décodage du texte et reconnaissance du format d'après le contenu.</summary>
public static class StatementReader
{
    /// <summary>Taille maximale d'un relevé accepté (10 Mo) : au-delà, le fichier n'est très probablement pas un relevé.</summary>
    public const int MaxBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Décode le contenu : UTF-8 (avec ou sans marque d'ordre des octets) s'il est valide, sinon Windows-1252, l'encodage des anciens exports
    /// bancaires français (accents et symbole euro).
    /// </summary>
    public static string Decode(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Windows1252(bytes);
        }
    }

    public static StatementFormat Detect(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (OfxStatement.LooksLikeOfx(text))
            return StatementFormat.Ofx;
        if (QifStatement.LooksLikeQif(text))
            return StatementFormat.Qif;
        return StatementFormat.Csv;
    }

    // Table Windows-1252 écrite ici pour ne dépendre d'aucun fournisseur d'encodage : 0x80 à 0x9F diffèrent de Latin-1, le reste est identique.
    private static readonly char[] HighTable =
    [
        '€', '\u0081', '‚', 'ƒ', '„', '…', '†', '‡', 'ˆ', '‰', 'Š', '‹', 'Œ', '\u008D', 'Ž', '\u008F',
        '\u0090', '‘', '’', '“', '”', '•', '–', '—', '˜', '™', 'š', '›', 'œ', '\u009D', 'ž', 'Ÿ',
    ];

    private static string Windows1252(byte[] bytes)
    {
        var chars = new char[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
            chars[i] = bytes[i] is >= 0x80 and <= 0x9F ? HighTable[bytes[i] - 0x80] : (char)bytes[i];
        return new string(chars);
    }
}
