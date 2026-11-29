using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;

namespace BudgetApp.Core.Envelopes;

/// <summary>Résultat de la validation d'une enveloppe.</summary>
public sealed record EnvelopeValidationResult(IReadOnlyList<EnvelopeError> Errors, EnvelopeInput? Valid)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Règles des enveloppes virtuelles (§7.5). Une enveloppe n'est jamais un compte : son état se calcule à partir de ses contributions, de ses
/// retraits et des dépenses effectives qui lui sont affectées (une dépense prévue ne compte qu'à sa date, §6.3). Seules les dépenses peuvent
/// être affectées (décision D12.4). Calculs exacts en centimes ; un dépassement de capacité lève une <see cref="OverflowException"/>.
/// </summary>
public static class EnvelopeRules
{
    /// <summary>Longueur maximale du nom d'une enveloppe (comme un compte ou une catégorie).</summary>
    public const int MaxNameLength = NameRules.MaxLength;

    public static EnvelopeValidationResult Validate(EnvelopeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new List<EnvelopeError>();
        var name = NameRules.Validate(input.Name);
        if (!name.IsValid)
            errors.Add(EnvelopeError.NameInvalid);
        if (input.ColorKey is not null && !AccountColors.IsValid(input.ColorKey))
            errors.Add(EnvelopeError.ColorInvalid);
        if (input.Target is { } target && target.Cents <= 0)
            errors.Add(EnvelopeError.TargetNotPositive);

        return errors.Count == 0
            ? new EnvelopeValidationResult([], input with { Name = name.Name })
            : new EnvelopeValidationResult(errors, null);
    }

    /// <summary>Valide une contribution ou un retrait : montant strictement positif, note valide, retrait au plus égal au disponible.</summary>
    public static IReadOnlyList<EnvelopeError> ValidateMovement(EnvelopeMovementKind kind, Money amount, string? note, Money available)
    {
        var errors = new List<EnvelopeError>();
        if (amount.Cents <= 0)
            errors.Add(EnvelopeError.AmountNotPositive);
        else if (kind == EnvelopeMovementKind.Withdrawal && amount.Cents > available.Cents)
            errors.Add(EnvelopeError.WithdrawalExceedsAvailable);
        if (!OperationNote.Validate(note).IsValid)
            errors.Add(EnvelopeError.NoteInvalid);
        return errors;
    }

    /// <summary>
    /// Les dépenses effectives affectées à l'enveloppe : <paramref name="assignments"/> associe un identifiant d'opération à une enveloppe.
    /// Une opération qui n'est plus une dépense (association orpheline) n'est pas comptée.
    /// </summary>
    public static IReadOnlyList<Operation> AssignedExpenses(
        long envelopeId, IEnumerable<Operation> operations, IReadOnlyDictionary<long, long> assignments, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(assignments);
        return operations
            .Where(operation => operation.Type == OperationType.Expense
                && operation.Date <= today
                && assignments.TryGetValue(operation.Id, out var assigned) && assigned == envelopeId)
            .ToList();
    }

    /// <summary>
    /// État de l'enveloppe : solde = contributions − retraits − dépenses affectées ; disponible = solde s'il est positif, déficit = son opposé
    /// s'il est négatif. Les contributions comblent donc d'abord le déficit (exemple du §7.5 : 100 €, dépense de 130 €, contributions de 20 € puis
    /// de 15 € : déficit 30 €, puis 10 €, puis disponible 5 €).
    /// </summary>
    public static EnvelopeStatus Status(Envelope envelope, IEnumerable<EnvelopeMovement> movements, IEnumerable<Operation> assignedExpenses)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(movements);
        ArgumentNullException.ThrowIfNull(assignedExpenses);

        Int128 contributed = 0, withdrawn = 0, spent = 0;
        foreach (var movement in movements.Where(m => m.EnvelopeId == envelope.Id))
        {
            if (movement.Kind == EnvelopeMovementKind.Contribution)
                contributed += movement.Amount.Cents;
            else
                withdrawn += movement.Amount.Cents;
        }

        foreach (var expense in assignedExpenses)
            spent += expense.Amount.Cents;

        var balance = contributed - withdrawn - spent;
        var available = balance > 0 ? balance : 0;
        var deficit = balance < 0 ? -balance : 0;
        long? progress = envelope.Target is { Cents: > 0 } target ? (long)RoundedDivision.Divide(available * 1000, target.Cents) : null;
        return new EnvelopeStatus(ToMoney(contributed), ToMoney(withdrawn), ToMoney(spent), ToMoney(available), ToMoney(deficit), progress);
    }

    /// <summary>
    /// Couverture (§7.5, décision D12.5 pour le montant réservé) : le montant réservé est la somme des disponibles des enveloppes (un
    /// déficit ne réserve rien) ; il est comparé aux soldes des comptes actifs (comptes archivés exclus).
    /// </summary>
    public static EnvelopeCoverage Coverage(IEnumerable<EnvelopeStatus> statuses, Money activeBalances)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        Int128 reserved = 0;
        foreach (var status in statuses)
            reserved += status.Available.Cents;
        return new EnvelopeCoverage(ToMoney(reserved), activeBalances, ToMoney(activeBalances.Cents - reserved));
    }

    /// <summary>
    /// Historique : mises de côté (+, « par virement » quand un virement les accompagne), libérations (−) et dépenses affectées (−), du plus
    /// récent au plus ancien.
    /// </summary>
    public static IReadOnlyList<EnvelopeHistoryLine> History(IEnumerable<EnvelopeMovement> movements, IEnumerable<Operation> assignedExpenses)
    {
        ArgumentNullException.ThrowIfNull(movements);
        ArgumentNullException.ThrowIfNull(assignedExpenses);
        var lines = movements
            .Select(m => new EnvelopeHistoryLine(
                m.Date,
                (m.Kind == EnvelopeMovementKind.Contribution ? (m.OperationId is null ? "Mise de côté" : "Mise de côté par virement") : "Libération")
                    + (m.Note is { Length: > 0 } note ? " · " + note : string.Empty),
                m.Kind == EnvelopeMovementKind.Contribution ? m.Amount : Money.FromCents(-m.Amount.Cents),
                null,
                m.Id))
            .Concat(assignedExpenses.Select(o => new EnvelopeHistoryLine(o.Date, "Dépense · " + o.Description, Money.FromCents(-o.Amount.Cents), o.Id, null)))
            .OrderByDescending(line => line.Date)
            .ThenByDescending(line => line.MovementId ?? 0)
            .ThenByDescending(line => line.OperationId ?? 0)
            .ToList();
        return lines;
    }

    /// <summary>L'enveloppe proposée pour une nouvelle dépense de cette catégorie (règle facultative), ou <c>null</c>.</summary>
    public static long? SuggestedFor(long? categoryId, IEnumerable<Envelope> envelopes)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        return categoryId is { } id ? envelopes.FirstOrDefault(e => e.RuleCategoryId == id)?.Id : null;
    }

    private static Money ToMoney(Int128 cents)
    {
        if (cents > long.MaxValue || cents < long.MinValue)
            throw new OverflowException("Un montant d'enveloppe dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)cents);
    }
}
