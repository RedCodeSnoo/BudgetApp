using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Envelopes;

/// <summary>
/// Une enveloppe virtuelle (§7.5) : une somme réservée sur l'ensemble des comptes réels, sans transfert et sans compte associé. Elle n'entre
/// jamais dans le patrimoine, les revenus ou les dépenses. <paramref name="RuleCategoryId"/> : catégorie de dépense dont les nouvelles dépenses
/// sont proposées dans cette enveloppe (règle facultative, jamais rétroactive).
/// </summary>
public sealed record Envelope(
    long Id,
    string Name,
    string? ColorKey,
    Money? Target,
    DateOnly? TargetDate,
    long? RuleCategoryId,
    DateOnly CreatedOn);

/// <summary>Saisie d'une enveloppe.</summary>
public sealed record EnvelopeInput(string? Name, string? ColorKey, Money? Target, DateOnly? TargetDate, long? RuleCategoryId);

/// <summary>Sens d'un mouvement manuel d'une enveloppe.</summary>
public enum EnvelopeMovementKind
{
    Contribution = 0,
    Withdrawal = 1,
}

/// <summary>Une contribution ou un retrait manuel (historique de l'enveloppe, §7.5).</summary>
public sealed record EnvelopeMovement(long Id, long EnvelopeId, DateOnly Date, EnvelopeMovementKind Kind, Money Amount, string? Note);

/// <summary>
/// État d'une enveloppe : contributions, retraits, dépenses affectées, puis disponible et déficit (§7.5) : le disponible n'est jamais
/// négatif, le déficit est affiché à part, et les deux ne sont jamais non nuls en même temps. <see cref="ProgressTenths"/> : disponible
/// rapporté à l'objectif, en dixièmes de pour cent, ou <c>null</c> sans objectif.
/// </summary>
public sealed record EnvelopeStatus(Money Contributed, Money Withdrawn, Money Spent, Money Available, Money Deficit, long? ProgressTenths)
{
    public bool HasDeficit => Deficit.Cents > 0;

    public bool TargetReached => ProgressTenths is >= 1000;
}

/// <summary>Couverture des réservations (§7.5) : montant réservé comparé aux soldes des comptes actifs ; fonds disponibles = soldes − réservé.</summary>
public sealed record EnvelopeCoverage(Money Reserved, Money ActiveBalances, Money FreeFunds)
{
    /// <summary>Le montant réservé dépasse les soldes des comptes actifs : un avertissement est affiché, rien n'est bloqué ni diminué.</summary>
    public bool IsExceeded => Reserved.Cents > ActiveBalances.Cents;
}

/// <summary>Une ligne de l'historique d'une enveloppe, du plus récent au plus ancien.</summary>
public sealed record EnvelopeHistoryLine(DateOnly Date, string Label, Money SignedAmount, long? OperationId, long? MovementId);

/// <summary>Refus d'une saisie d'enveloppe ou d'un mouvement.</summary>
public enum EnvelopeError
{
    NameInvalid,
    ColorInvalid,
    TargetNotPositive,
    AmountNotPositive,

    /// <summary>Un retrait ne peut pas dépasser le disponible (décision D12.6).</summary>
    WithdrawalExceedsAvailable,

    NoteInvalid,
}
