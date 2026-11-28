using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;

namespace BudgetApp.Core.Import;

public enum ImportLineStatus
{
    /// <summary>Ligne nouvelle, proposée à l'import.</summary>
    New,

    /// <summary>Une opération du compte a déjà la même date et le même montant : probablement déjà saisie, décochée par défaut.</summary>
    Duplicate,

    /// <summary>Montant nul : une opération ne peut pas valoir zéro, la ligne ne peut pas être importée.</summary>
    ZeroAmount,
}

/// <summary>
/// Une ligne du relevé prête à devenir une opération : type (dépense pour une sortie d'argent, revenu pour une entrée), montant positif, état,
/// catégorie proposée d'après l'historique et libellé nettoyé.
/// </summary>
public sealed record ImportCandidate(StatementLine Line, OperationType Type, Money Amount, ImportLineStatus Status, long? SuggestedCategoryId, string Description);

public static class ImportPlanner
{
    public const string DefaultDescription = "Opération importée";

    private static readonly string[] ReferenceMarkers = [" REF :", " REF:", " REFERENCE :", " IDENT :", " NUM ", " ID EMETTEUR"];

    private static readonly HashSet<string> NoiseWords =
        ["cb", "carte", "prlv", "prelevement", "sepa", "vir", "virement", "paiement", "par", "achat", "facture", "retrait", "dab", "inst", "recu", "emis", "de", "du", "le", "la", "les", "x"];

    /// <summary>
    /// Prépare l'import des lignes lues sur le compte <paramref name="accountId"/>. Doublon : même date et même effet signé sur ce compte qu'une
    /// opération existante (effective ou prévue, quel que soit son type), compté une fois par opération existante (deux lignes identiques face à une
    /// seule opération : la première est un doublon, la seconde est nouvelle).
    /// </summary>
    public static IReadOnlyList<ImportCandidate> Plan(
        IReadOnlyList<StatementLine> lines, long accountId, IEnumerable<Operation> existing, IEnumerable<Category> categories)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(categories);

        var operations = existing as IReadOnlyList<Operation> ?? existing.ToList();
        var remaining = new Dictionary<(DateOnly, long), int>();
        foreach (var operation in operations)
        {
            if (SignedEffect(operation, accountId) is { } effect)
            {
                var key = (operation.Date, effect);
                remaining[key] = remaining.GetValueOrDefault(key) + 1;
            }
        }

        var suggestions = new CategorySuggester(operations, categories);
        var result = new List<ImportCandidate>();
        foreach (var line in lines)
        {
            var type = line.Amount.Sign < 0 ? OperationType.Expense : OperationType.Income;
            var amount = line.Amount.Sign < 0 ? -line.Amount : line.Amount;
            var description = CleanDescription(line.Description);
            ImportLineStatus status;
            if (line.Amount.Sign == 0)
            {
                status = ImportLineStatus.ZeroAmount;
            }
            else
            {
                var key = (line.Date, line.Amount.Cents);
                if (remaining.TryGetValue(key, out var count) && count > 0)
                {
                    remaining[key] = count - 1;
                    status = ImportLineStatus.Duplicate;
                }
                else
                {
                    status = ImportLineStatus.New;
                }
            }

            result.Add(new ImportCandidate(line, type, amount, status, suggestions.Suggest(line.Description, type), description));
        }

        return result;
    }

    /// <summary>Opération à créer pour une ligne retenue, avec la catégorie choisie par l'utilisateur (ou aucune).</summary>
    public static OperationInput ToInput(ImportCandidate candidate, long accountId, long? categoryId)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (candidate.Status == ImportLineStatus.ZeroAmount)
            throw new ArgumentException("Une ligne de montant nul ne peut pas être importée.", nameof(candidate));
        return new OperationInput(candidate.Type, candidate.Line.Date, candidate.Description, candidate.Amount, accountId, null, categoryId, null, null, null);
    }

    /// <summary>Effet d'une opération sur le solde du compte, en centimes signés, ou null si elle ne le concerne pas.</summary>
    public static long? SignedEffect(Operation operation, long accountId)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation.Type switch
        {
            OperationType.Expense when operation.AccountId == accountId => -operation.Amount.Cents,
            OperationType.Income when operation.AccountId == accountId => operation.Amount.Cents,
            OperationType.Adjustment when operation.AccountId == accountId => operation.Amount.Cents,
            OperationType.Transfer when operation.AccountId == accountId && operation.DestinationAccountId != accountId => -operation.Amount.Cents,
            OperationType.Transfer when operation.DestinationAccountId == accountId && operation.AccountId != accountId => operation.Amount.Cents,
            _ => null,
        };
    }

    /// <summary>Libellé de l'opération : espaces simplifiés, coupé à la longueur maximale d'un libellé, « Opération importée » s'il est vide.</summary>
    public static string CleanDescription(string? description)
    {
        var text = string.Join(' ', (description ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // Les références techniques des banques (« REF : CBSDD2026… », « IDENT : FR35ZZZ… ») ne disent rien à l'utilisateur.
        foreach (var marker in ReferenceMarkers)
        {
            var index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index > 0)
                text = text[..index].TrimEnd(' ', '-', ':', '/');
        }

        if (text.Length == 0)
            return DefaultDescription;
        return text.Length <= OperationLimits.DescriptionMaxLength ? text : text[..OperationLimits.DescriptionMaxLength].TrimEnd();
    }

    /// <summary>
    /// Clé de rapprochement d'un libellé bancaire : sans accents ni casse, sans chiffres ni ponctuation, sans les mots techniques (« CB »,
    /// « PRLV SEPA »…). « CB CARREFOUR 12/11 » et « Carte Carrefour 03/12 » donnent toutes deux « carrefour ».
    /// </summary>
    public static string DescriptionKey(string? description)
    {
        var normalized = CsvStatement.Normalize(description ?? string.Empty);
        var cleaned = new string(normalized.Select(c => char.IsLetter(c) ? c : ' ').ToArray());
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 1 && !NoiseWords.Contains(word));
        return string.Join(' ', words);
    }

    private sealed class CategorySuggester
    {
        private readonly Dictionary<(string Key, OperationType Type), Dictionary<long, (int Count, DateOnly Last)>> _byKey = [];
        private readonly Dictionary<(string Key, OperationType Type), Dictionary<long, (int Count, DateOnly Last)>> _byFirstWord = [];

        public CategorySuggester(IReadOnlyList<Operation> operations, IEnumerable<Category> categories)
        {
            var allowed = categories.Where(c => c.State == CategoryState.Active).ToDictionary(c => c.Id, c => c.Kind);
            foreach (var operation in operations)
            {
                if (operation.CategoryId is not { } category || !allowed.TryGetValue(category, out var kind))
                    continue;
                if (!(operation.Type == OperationType.Expense && kind == CategoryKind.Expense) && !(operation.Type == OperationType.Income && kind == CategoryKind.Income))
                    continue;
                var key = DescriptionKey(operation.Description);
                if (key.Length == 0)
                    continue;
                Add(_byKey, (key, operation.Type), category, operation.Date);
                Add(_byFirstWord, (FirstWord(key), operation.Type), category, operation.Date);
            }
        }

        public long? Suggest(string description, OperationType type)
        {
            var key = DescriptionKey(description);
            if (key.Length == 0)
                return null;
            return Best(_byKey, (key, type)) ?? (FirstWord(key).Length >= 4 ? Best(_byFirstWord, (FirstWord(key), type)) : null);
        }

        private static string FirstWord(string key) => key.Split(' ')[0];

        private static void Add(Dictionary<(string, OperationType), Dictionary<long, (int Count, DateOnly Last)>> map, (string, OperationType) key, long category, DateOnly date)
        {
            if (!map.TryGetValue(key, out var counts))
                map[key] = counts = [];
            var current = counts.GetValueOrDefault(category);
            counts[category] = (current.Count + 1, current.Last > date ? current.Last : date);
        }

        // La catégorie la plus souvent utilisée pour ce libellé ; à égalité, la plus récemment utilisée, puis le plus petit identifiant.
        private static long? Best(Dictionary<(string, OperationType), Dictionary<long, (int Count, DateOnly Last)>> map, (string, OperationType) key) =>
            map.TryGetValue(key, out var counts)
                ? counts.OrderByDescending(p => p.Value.Count).ThenByDescending(p => p.Value.Last).ThenBy(p => p.Key).Select(p => (long?)p.Key).First()
                : null;
    }
}
