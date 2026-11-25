using System.Globalization;
using System.Text;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Import;

/// <summary>
/// Correspondance entre les colonnes d'un relevé CSV et les informations attendues (index à partir de zéro). Le montant vient soit d'une colonne
/// « Montant » signée, soit des colonnes « Débit » et « Crédit » (un débit est toujours une sortie d'argent, quel que soit son signe écrit).
/// </summary>
public sealed record CsvColumnMap(int Date, int Description, int? Amount, int? Debit, int? Credit)
{
    public bool IsComplete => Date >= 0 && Description >= 0 && (Amount is >= 0 || Debit is >= 0 || Credit is >= 0);
}

/// <summary>Analyse d'un fichier CSV : séparateur, lignes découpées, ligne d'en-tête trouvée (ou -1) et correspondance proposée (ou null).</summary>
public sealed record CsvAnalysis(char Separator, IReadOnlyList<IReadOnlyList<string>> Rows, int HeaderIndex, CsvColumnMap? SuggestedMap)
{
    public IReadOnlyList<string> Headers => HeaderIndex >= 0 ? Rows[HeaderIndex] : [];
}

/// <summary>
/// Lecture des relevés CSV des banques : séparateur deviné (point-virgule, virgule, tabulation, barre verticale), champs entre guillemets,
/// lignes d'introduction avant l'en-tête ignorées, colonnes reconnues par leur nom (« Date », « Libellé », « Montant », « Débit », « Crédit »…).
/// </summary>
public static class CsvStatement
{
    private static readonly char[] Separators = [';', ',', '\t', '|'];

    private static readonly string[] DateNames = ["date operation", "date de l'operation", "date op", "date comptable", "date", "date valeur", "date de valeur"];
    private static readonly string[] DescriptionNames = ["libelle", "libelle operation", "libelle simplifie", "description", "intitule", "label", "detail", "operation", "nature", "motif"];
    private static readonly string[] AmountNames = ["montant", "montant eur", "montant (eur)", "montant en euros", "amount", "valeur", "somme"];
    private static readonly string[] DebitNames = ["debit", "debit eur", "debit (eur)", "debits", "sortie", "depense"];
    private static readonly string[] CreditNames = ["credit", "credit eur", "credit (eur)", "credits", "entree", "recette"];

    public static CsvAnalysis Analyze(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = SplitLines(text);
        var separator = GuessSeparator(lines);
        var rows = lines.Select(line => (IReadOnlyList<string>)SplitFields(line, separator)).ToList();

        for (var index = 0; index < Math.Min(rows.Count, 30); index++)
        {
            var map = MapHeaders(rows[index]);
            if (map is not null)
                return new CsvAnalysis(separator, rows, index, map);
        }

        return new CsvAnalysis(separator, rows, -1, null);
    }

    /// <summary>Propose une correspondance d'après les noms des colonnes, ou null si la date, le libellé ou le montant manquent.</summary>
    public static CsvColumnMap? MapHeaders(IReadOnlyList<string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var normalized = headers.Select(Normalize).ToList();
        var date = Find(normalized, DateNames);
        var description = Find(normalized, DescriptionNames, exclude: date);
        var amount = Find(normalized, AmountNames);
        var debit = Find(normalized, DebitNames);
        var credit = Find(normalized, CreditNames);
        if (date < 0 || description < 0)
            return null;
        if (amount < 0 && debit < 0 && credit < 0)
            return null;
        return amount >= 0 && (debit < 0 || credit < 0)
            ? new CsvColumnMap(date, description, amount, null, null)
            : new CsvColumnMap(date, description, null, debit >= 0 ? debit : null, credit >= 0 ? credit : null);
    }

    /// <summary>
    /// Lit les lignes de données (après <paramref name="headerIndex"/>) avec la correspondance donnée. Les lignes vides sont passées ; une ligne
    /// dont la date ou le montant est illisible est refusée avec sa raison (jamais ignorée en silence).
    /// </summary>
    public static StatementReadResult Read(IReadOnlyList<IReadOnlyList<string>> rows, int headerIndex, CsvColumnMap map)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(map);
        var lines = new List<StatementLine>();
        var errors = new List<StatementError>();
        for (var index = headerIndex + 1; index < rows.Count; index++)
        {
            var row = rows[index];
            var number = index + 1;
            if (row.All(string.IsNullOrWhiteSpace))
                continue;

            var dateText = Cell(row, map.Date);
            if (!StatementValues.TryParseDate(dateText, out var date))
            {
                errors.Add(new StatementError(number, $"date illisible « {dateText} »"));
                continue;
            }

            if (!TryAmount(row, map, out var amount, out var problem))
            {
                errors.Add(new StatementError(number, problem));
                continue;
            }

            lines.Add(new StatementLine(number, date, Cell(row, map.Description).Trim(), amount));
        }

        return new StatementReadResult(lines, errors);
    }

    private static bool TryAmount(IReadOnlyList<string> row, CsvColumnMap map, out Money amount, out string problem)
    {
        amount = Money.Zero;
        problem = string.Empty;
        if (map.Amount is { } column)
        {
            var text = Cell(row, column);
            if (StatementValues.TryParseAmount(text, out amount))
                return true;
            problem = $"montant illisible « {text} »";
            return false;
        }

        var debitText = map.Debit is { } d ? Cell(row, d) : string.Empty;
        var creditText = map.Credit is { } c ? Cell(row, c) : string.Empty;
        var hasDebit = !string.IsNullOrWhiteSpace(debitText);
        var hasCredit = !string.IsNullOrWhiteSpace(creditText);
        Money debit = Money.Zero, credit = Money.Zero;
        if (hasDebit && !StatementValues.TryParseAmount(debitText, out debit))
        {
            problem = $"débit illisible « {debitText} »";
            return false;
        }

        if (hasCredit && !StatementValues.TryParseAmount(creditText, out credit))
        {
            problem = $"crédit illisible « {creditText} »";
            return false;
        }

        if (!hasDebit && !hasCredit)
        {
            problem = "ni débit ni crédit";
            return false;
        }

        amount = Abs(credit) - Abs(debit);
        return true;
    }

    private static Money Abs(Money value) => value.Sign < 0 ? -value : value;

    private static string Cell(IReadOnlyList<string> row, int index) => index >= 0 && index < row.Count ? row[index] : string.Empty;

    private static int Find(IReadOnlyList<string> headers, string[] names, int exclude = -1)
    {
        // Le premier nom de la liste est le préféré : « Date opération » passe avant « Date valeur ».
        foreach (var name in names)
        {
            for (var i = 0; i < headers.Count; i++)
            {
                if (i != exclude && headers[i] == name)
                    return i;
            }
        }

        return -1;
    }

    /// <summary>Minuscules, sans accents, espaces simples : « Libellé  Opération » devient « libelle operation ».</summary>
    public static string Normalize(string text)
    {
        var decomposed = (text ?? string.Empty).Trim().Trim('"').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder();
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            builder.Append(char.IsWhiteSpace(c) || c == '_' ? ' ' : char.ToLowerInvariant(c));
        }

        return string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Replace("’", "'", StringComparison.Ordinal);
    }

    private static List<string> SplitLines(string text)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        foreach (var c in text.TrimStart('﻿'))
        {
            if (c == '"')
                quoted = !quoted;
            if (!quoted && c == '\r')
                continue;
            if (!quoted && c == '\n')
            {
                lines.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        if (current.Length > 0)
            lines.Add(current.ToString());
        return lines.Where(line => line.Length > 0).ToList();
    }

    private static char GuessSeparator(IReadOnlyList<string> lines)
    {
        // Le séparateur retenu est celui qui découpe le plus de lignes en un même nombre de champs (au moins deux).
        var best = ';';
        var bestScore = -1;
        foreach (var separator in Separators)
        {
            var counts = lines.Take(40).Select(line => SplitFields(line, separator).Count).Where(count => count >= 2).ToList();
            if (counts.Count == 0)
                continue;
            var score = counts.GroupBy(count => count).Max(group => group.Count() * 100 + group.Key);
            if (score > bestScore)
            {
                bestScore = score;
                best = separator;
            }
        }

        return best;
    }

    /// <summary>Découpe une ligne en champs ; un champ entre guillemets peut contenir le séparateur, et « "" » vaut un guillemet.</summary>
    public static IReadOnlyList<string> SplitFields(string line, char separator)
    {
        ArgumentNullException.ThrowIfNull(line);
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == separator)
            {
                fields.Add(current.ToString().Trim());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString().Trim());
        return fields;
    }
}
