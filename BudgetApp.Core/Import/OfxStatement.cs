namespace BudgetApp.Core.Import;

/// <summary>
/// Lecture des relevés OFX (format « Money » exporté par la plupart des banques françaises), en version SGML (balises non fermées) ou XML.
/// Chaque bloc <c>&lt;STMTTRN&gt;</c> donne une ligne : <c>DTPOSTED</c> (date), <c>TRNAMT</c> (montant signé), <c>NAME</c> et <c>MEMO</c> (libellé).
/// </summary>
public static class OfxStatement
{
    public static bool LooksLikeOfx(string text) =>
        text.Contains("<OFX>", StringComparison.OrdinalIgnoreCase) || text.Contains("OFXHEADER", StringComparison.OrdinalIgnoreCase);

    public static StatementReadResult Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = new List<StatementLine>();
        var errors = new List<StatementError>();
        var position = 0;
        var number = 0;
        while (true)
        {
            var start = text.IndexOf("<STMTTRN>", position, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
                break;
            var end = text.IndexOf("</STMTTRN>", start, StringComparison.OrdinalIgnoreCase);
            var next = text.IndexOf("<STMTTRN>", start + 9, StringComparison.OrdinalIgnoreCase);
            if (end < 0 || (next >= 0 && next < end))
                end = next >= 0 ? next : text.Length;
            var block = text[start..end];
            position = end;
            number++;

            var dateText = Tag(block, "DTPOSTED") ?? Tag(block, "DTUSER");
            var amountText = Tag(block, "TRNAMT");
            if (!StatementValues.TryParseDate(dateText, out var date))
            {
                errors.Add(new StatementError(number, $"date illisible « {StatementValues.Preview(dateText)} »"));
                continue;
            }

            if (!StatementValues.TryParseAmount(amountText, out var amount))
            {
                errors.Add(new StatementError(number, $"montant illisible « {StatementValues.Preview(amountText)} »"));
                continue;
            }

            var name = Tag(block, "NAME")?.Trim() ?? string.Empty;
            var memo = Tag(block, "MEMO")?.Trim() ?? string.Empty;
            var description = name.Length == 0 ? memo
                : memo.Length == 0 || name.Contains(memo, StringComparison.OrdinalIgnoreCase) ? name
                : $"{name} {memo}";
            lines.Add(new StatementLine(number, date, Unescape(description), amount));
        }

        return new StatementReadResult(lines, errors);
    }

    private static string? Tag(string block, string name)
    {
        var open = $"<{name}>";
        var index = block.IndexOf(open, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            return null;
        var start = index + open.Length;
        var stop = block.IndexOfAny(['<', '\r', '\n'], start);
        return (stop < 0 ? block[start..] : block[start..stop]).Trim();
    }

    private static string Unescape(string text) =>
        text.Replace("&amp;", "&", StringComparison.Ordinal).Replace("&lt;", "<", StringComparison.Ordinal)
            .Replace("&gt;", ">", StringComparison.Ordinal).Replace("&apos;", "'", StringComparison.Ordinal).Replace("&quot;", "\"", StringComparison.Ordinal);
}

/// <summary>
/// Lecture des relevés QIF : un enregistrement par opération, terminé par « ^ » ; <c>D</c> date (jour/mois/année, convention française),
/// <c>T</c> ou <c>U</c> montant signé, <c>P</c> bénéficiaire, <c>M</c> mémo. Les lignes d'en-tête « ! » sont passées.
/// </summary>
public static class QifStatement
{
    public static bool LooksLikeQif(string text) => text.TrimStart('﻿', ' ', '\r', '\n').StartsWith("!Type:", StringComparison.OrdinalIgnoreCase);

    public static StatementReadResult Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = new List<StatementLine>();
        var errors = new List<StatementError>();
        string? date = null, amount = null, payee = null, memo = null;
        var number = 0;
        var any = false;

        void Flush()
        {
            if (!any)
                return;
            number++;
            if (!StatementValues.TryParseDate(date?.Replace('\'', '/').Replace(' ', '0'), out var parsedDate))
                errors.Add(new StatementError(number, $"date illisible « {StatementValues.Preview(date)} »"));
            else if (!StatementValues.TryParseAmount(amount, out var parsedAmount))
                errors.Add(new StatementError(number, $"montant illisible « {StatementValues.Preview(amount)} »"));
            else
            {
                var description = string.IsNullOrWhiteSpace(payee) ? memo ?? string.Empty
                    : string.IsNullOrWhiteSpace(memo) || payee.Contains(memo, StringComparison.OrdinalIgnoreCase) ? payee
                    : $"{payee} {memo}";
                lines.Add(new StatementLine(number, parsedDate, description.Trim(), parsedAmount));
            }

            date = amount = payee = memo = null;
            any = false;
        }

        foreach (var raw in text.TrimStart('﻿').Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0 || line[0] == '!')
                continue;
            var value = line[1..].Trim();
            switch (line[0])
            {
                case '^':
                    Flush();
                    break;
                case 'D':
                    date = value;
                    any = true;
                    break;
                case 'T':
                case 'U':
                    amount ??= value;
                    any = true;
                    break;
                case 'P':
                    payee = value;
                    any = true;
                    break;
                case 'M':
                    memo = value;
                    any = true;
                    break;
            }
        }

        Flush();
        return new StatementReadResult(lines, errors);
    }
}
