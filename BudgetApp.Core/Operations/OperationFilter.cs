using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Filtres combinables de la page des opérations (§15). Un critère absent (<c>null</c> ou faux) ne filtre rien ; une opération est retenue
/// si elle satisfait <b>tous</b> les critères présents. Le filtre ne lit aucune horloge et ne modifie jamais l'ordre des opérations reçues.
/// </summary>
/// <param name="Type">Seulement ce type d'opération ; absent : tous les types.</param>
/// <param name="AccountId">Seulement les opérations qui concernent ce compte : compte concerné, ou compte source ou destinataire d'un virement.</param>
/// <param name="CategoryId">Seulement les opérations de cette catégorie. Incompatible avec <paramref name="WithoutCategory"/>.</param>
/// <param name="WithoutCategory">Seulement les opérations sans catégorie (virements et ajustements compris, qui n'en ont jamais).</param>
/// <param name="From">Date de début, incluse.</param>
/// <param name="To">Date de fin, incluse. Si elle précède la date de début, aucune opération ne correspond.</param>
/// <param name="MinAmount">Montant minimal, borne incluse, comparé à la <b>valeur absolue</b> du montant (un ajustement de −12,50 € vaut 12,50 €).</param>
/// <param name="MaxAmount">Montant maximal, borne incluse, comparé à la valeur absolue. S'il est inférieur au minimum, aucune opération ne correspond.</param>
/// <param name="Text">
/// Recherche textuelle : chaque mot saisi doit se retrouver (casse et accents ignorés) dans la description, la note, le motif d'un ajustement,
/// le nom de la catégorie ou le nom d'un des comptes de l'opération. Un texte vide ou fait d'espaces ne filtre rien.
/// </param>
public sealed record OperationFilter(
    OperationType? Type = null,
    long? AccountId = null,
    long? CategoryId = null,
    bool WithoutCategory = false,
    DateOnly? From = null,
    DateOnly? To = null,
    Money? MinAmount = null,
    Money? MaxAmount = null,
    string? Text = null)
{
    /// <summary>Le filtre qui retient tout.</summary>
    public static OperationFilter None { get; } = new();

    /// <summary>Vrai si au moins un critère est présent.</summary>
    public bool IsActive =>
        Type is not null || AccountId is not null || CategoryId is not null || WithoutCategory
        || From is not null || To is not null || MinAmount is not null || MaxAmount is not null
        || !string.IsNullOrWhiteSpace(Text);

    /// <summary>Vrai si la date de fin précède la date de début : aucune opération ne peut correspondre.</summary>
    public bool HasEmptyDateRange => From is { } from && To is { } to && to < from;

    /// <summary>Vrai si le montant maximum est inférieur au montant minimum (en valeur absolue, comme le filtre) : aucune opération ne peut correspondre.</summary>
    public bool HasEmptyAmountRange =>
        MinAmount is { } min && MaxAmount is { } max && Int128.Abs((Int128)max.Cents) < Int128.Abs((Int128)min.Cents);

    /// <summary>
    /// Les opérations qui satisfont le filtre, dans l'ordre reçu.
    /// </summary>
    /// <param name="accountNames">Nom de chaque compte existant, pour la recherche textuelle. Un compte absent n'apporte aucun mot.</param>
    /// <param name="categoryNames">Nom de chaque catégorie existante, pour la recherche textuelle.</param>
    /// <exception cref="ArgumentException">Une catégorie précise et « sans catégorie » sont demandées ensemble.</exception>
    public IReadOnlyList<Operation> Apply(
        IEnumerable<Operation> operations,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(accountNames);
        ArgumentNullException.ThrowIfNull(categoryNames);
        if (CategoryId is not null && WithoutCategory)
            throw new ArgumentException("Une catégorie précise et « sans catégorie » ne peuvent pas être demandées ensemble.", nameof(CategoryId));

        var words = SearchWords(Text);
        return operations.Where(operation => Matches(operation, words, accountNames, categoryNames)).ToList();
    }

    /// <summary>
    /// Filtre en tenant compte des sous-opérations (§10.2). Sans filtre de catégorie, le résultat est celui de <see cref="Apply"/> (la recherche de
    /// texte porte aussi sur les noms des sous-opérations). Avec un filtre de catégorie (ou « sans catégorie »), une sous-opération de cette catégorie
    /// est un résultat distinct, placé juste après la place de son opération parente : la date, le compte et le type sont ceux du parent, le montant
    /// est celui de la sous-opération. L'opération parente reste trouvée par sa propre catégorie.
    /// </summary>
    public IReadOnlyList<OperationMatch> ApplyWithParts(
        IEnumerable<Operation> operations,
        IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> splits,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(splits);
        ArgumentNullException.ThrowIfNull(accountNames);
        ArgumentNullException.ThrowIfNull(categoryNames);
        if (CategoryId is not null && WithoutCategory)
            throw new ArgumentException("Une catégorie précise et « sans catégorie » ne peuvent pas être demandées ensemble.", nameof(CategoryId));

        var words = SearchWords(Text);
        var byCategory = CategoryId is not null || WithoutCategory;
        var results = new List<OperationMatch>();
        foreach (var operation in operations)
        {
            var parts = splits.TryGetValue(operation.Id, out var found) ? found : [];
            if (Matches(operation, words, accountNames, categoryNames, parts))
                results.Add(new OperationMatch(operation, null));

            if (!byCategory)
                continue;

            foreach (var part in parts)
            {
                var asLine = operation with { Description = part.Name, Amount = part.Amount, CategoryId = part.CategoryId };
                if (Matches(asLine, words, accountNames, categoryNames, []))
                    results.Add(new OperationMatch(operation, part));
            }
        }

        return results;
    }

    private bool Matches(
        Operation operation,
        string[] words,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames,
        IReadOnlyList<SplitPart> parts)
    {
        if (!Matches(operation, [], accountNames, categoryNames))
            return false;
        if (words.Length == 0)
            return true;
        var extra = string.Join(' ', parts.Select(part => part.Name));
        return ContainsAllWords(operation with { Description = operation.Description + " " + extra }, words, accountNames, categoryNames);
    }

    private bool Matches(
        Operation operation,
        string[] words,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames)
    {
        if (Type is { } type && operation.Type != type)
            return false;

        if (AccountId is { } account && operation.AccountId != account && operation.DestinationAccountId != account)
            return false;

        if (CategoryId is { } category && operation.CategoryId != category)
            return false;

        if (WithoutCategory && operation.CategoryId is not null)
            return false;

        if (From is { } from && operation.Date < from)
            return false;

        if (To is { } to && operation.Date > to)
            return false;

        var magnitude = Int128.Abs((Int128)operation.Amount.Cents);
        if (MinAmount is { } min && magnitude < Int128.Abs((Int128)min.Cents))
            return false;

        if (MaxAmount is { } max && magnitude > Int128.Abs((Int128)max.Cents))
            return false;

        return words.Length == 0 || ContainsAllWords(operation, words, accountNames, categoryNames);
    }

    private static bool ContainsAllWords(
        Operation operation,
        string[] words,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames)
    {
        var parts = new List<string> { operation.Description };
        if (operation.Note is not null)
            parts.Add(operation.Note);
        if (operation.Reason is not null)
            parts.Add(operation.Reason);
        if (operation.CategoryId is { } categoryId && categoryNames.TryGetValue(categoryId, out var categoryName))
            parts.Add(categoryName);
        if (operation.AccountId is { } accountId && accountNames.TryGetValue(accountId, out var accountName))
            parts.Add(accountName);
        if (operation.DestinationAccountId is { } destinationId && accountNames.TryGetValue(destinationId, out var destinationName))
            parts.Add(destinationName);

        var haystack = NameRules.SortKey(string.Join(' ', parts));
        return words.All(word => haystack.Contains(word, StringComparison.Ordinal));
    }

    private static string[] SearchWords(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : NameRules.SortKey(text).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Un résultat de recherche : une opération, ou l'une de ses sous-opérations (<see cref="Part"/> non nul) présentée à part (§10.2).</summary>
public sealed record OperationMatch(Operation Operation, SplitPart? Part);
