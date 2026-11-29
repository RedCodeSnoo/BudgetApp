using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Envelopes;

/// <summary>
/// Un projet (anciennement « enveloppe virtuelle », §7.5 ; refonte demandée par l'utilisateur le 2026-11-29) : une somme mise de côté pour un
/// but, réservée sur un compte précis (<paramref name="AccountId"/>, en général un compte d'épargne). La réservation ne déplace pas d'argent et
/// n'entre jamais dans le patrimoine, les revenus ou les dépenses. Un projet sans compte (créé avant la refonte) reste utilisable en attendant que
/// l'utilisateur lui choisisse un compte. <paramref name="RuleCategoryId"/> : catégorie de dépense dont les nouvelles dépenses sont proposées dans
/// ce projet (règle facultative, jamais rétroactive).
/// </summary>
public sealed record Envelope(
    long Id,
    string Name,
    string? ColorKey,
    Money? Target,
    DateOnly? TargetDate,
    long? RuleCategoryId,
    DateOnly CreatedOn,
    long? AccountId = null);

/// <summary>Saisie d'un projet.</summary>
public sealed record EnvelopeInput(string? Name, string? ColorKey, Money? Target, DateOnly? TargetDate, long? RuleCategoryId, long? AccountId = null);

/// <summary>Sens d'un mouvement manuel d'une enveloppe.</summary>
public enum EnvelopeMovementKind
{
    Contribution = 0,
    Withdrawal = 1,
}

/// <summary>
/// Une mise de côté (contribution) ou une libération (retrait) d'un projet. <paramref name="OperationId"/> : le virement réel qui a apporté l'argent
/// sur le compte du projet, s'il y en a un (supprimer ce virement supprime la mise de côté). Un mouvement daté dans le futur (virement prévu) ne
/// compte qu'à sa date.
/// </summary>
public sealed record EnvelopeMovement(long Id, long EnvelopeId, DateOnly Date, EnvelopeMovementKind Kind, Money Amount, string? Note, long? OperationId = null);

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
