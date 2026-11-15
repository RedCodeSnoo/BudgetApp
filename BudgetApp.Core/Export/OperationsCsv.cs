using System.Globalization;
using System.Text;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;

namespace BudgetApp.Core.Export;

/// <summary>
/// Export CSV des opérations (§17.3, décision D15.1) : une ligne par opération, séparateur point-virgule (tableurs français), dates
/// jj/mm/aaaa, montants au format français sans symbole (« -1234,56 »), montant signé du point de vue du compte (dépense négative, revenu positif,
/// virement sans signe, ajustement avec son signe), état « Effective » ou « Prévue » à la date d'export, sous-opérations résumées dans une colonne.
/// Les champs sont entourés de guillemets si nécessaire (RFC 4180) ; un texte qui commencerait par =, +, -, @ ou une tabulation est précédé d'une
/// apostrophe pour qu'un tableur ne l'exécute pas comme une formule. Fins de ligne CRLF.
/// </summary>
public static class OperationsCsv
{
    public static readonly string[] Header =
    [
        "Date", "Type", "Description", "Montant", "Compte", "Compte destinataire", "Catégorie", "État", "Note", "Motif", "Solde constaté",
        "Mention", "Sous-opérations",
    ];

    public static string Build(
        IEnumerable<Operation> operations,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames,
        IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> splits,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(accountNames);
        ArgumentNullException.ThrowIfNull(categoryNames);
        ArgumentNullException.ThrowIfNull(splits);

        var builder = new StringBuilder();
        AppendRow(builder, Header);
        foreach (var operation in operations.OrderBy(o => o.Date).ThenBy(o => o.Id))
        {
            string Account(long? id) => id is { } value ? accountNames.GetValueOrDefault(value, "Compte inconnu") : string.Empty;
            string Category(long? id) => id is { } value ? categoryNames.GetValueOrDefault(value, string.Empty) : string.Empty;

            var parts = splits.TryGetValue(operation.Id, out var found)
                ? string.Join(" | ", found.Select(p => $"{p.Name} {Amount(p.Amount)} ({(p.CategoryId is { } c ? Category(c) : "sans catégorie")})"))
                : string.Empty;
            var mention = operation.DeletedMark switch
            {
                DeletedAccountMark.SourceDeleted => "Compte d'origine supprimé",
                DeletedAccountMark.DestinationDeleted => "Compte destinataire supprimé",
                _ => string.Empty,
            };

            AppendRow(builder,
            [
                operation.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                TypeName(operation.Type),
                operation.Description,
                Amount(Signed(operation)),
                Account(operation.AccountId),
                Account(operation.DestinationAccountId),
                Category(operation.CategoryId),
                OperationStatus.StateOn(operation.Date, today) == OperationState.Planned ? "Prévue" : "Effective",
                operation.Note ?? string.Empty,
                operation.Reason ?? string.Empty,
                operation.ObservedBalance is { } observed ? Amount(observed) : string.Empty,
                mention,
                parts,
            ]);
        }

        return builder.ToString();
    }

    /// <summary>Montant au format français sans symbole ni séparateur de milliers : « 1234,56 », « -0,05 ».</summary>
    public static string Amount(Money amount)
    {
        var cents = (Int128)amount.Cents;
        var negative = cents < 0;
        var magnitude = negative ? -cents : cents;
        var text = $"{magnitude / 100},{(int)(magnitude % 100):00}";
        return negative ? "-" + text : text;
    }

    /// <summary>Protège et entoure de guillemets un champ si nécessaire.</summary>
    public static string Escape(string field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var value = field.Length > 0 && field[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + field : field;
        return value.IndexOfAny([';', '"', '\r', '\n']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }

    private static Money Signed(Operation operation) => operation.Type switch
    {
        OperationType.Expense => Money.FromCents(-operation.Amount.Cents),
        _ => operation.Amount,
    };

    private static string TypeName(OperationType type) => type switch
    {
        OperationType.Expense => "Dépense",
        OperationType.Income => "Revenu",
        OperationType.Transfer => "Virement",
        OperationType.Adjustment => "Ajustement",
        _ => "Inconnu",
    };

    // Les montants (déjà au format numérique) ne sont pas protégés : un « - » de tête y est un signe, pas une formule.
    private static void AppendRow(StringBuilder builder, IReadOnlyList<string> fields)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (i > 0)
                builder.Append(';');
            builder.Append(i is 3 or 10 ? fields[i] : Escape(fields[i]));
        }

        builder.Append("\r\n");
    }
}
