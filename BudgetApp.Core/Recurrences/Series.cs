using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;

namespace BudgetApp.Core.Recurrences;

/// <summary>Unité de périodicité d'une série (§8.5.1).</summary>
public enum RecurrenceUnit
{
    Day = 0,
    Week = 1,
    Month = 2,
    Year = 3,
}

/// <summary>
/// Périodicité « tous les N jours, semaines, mois ou années » (point 7). Préréglages : quotidienne (1 jour), hebdomadaire (1 semaine),
/// mensuelle (1 mois), trimestrielle (3 mois), annuelle (1 an).
/// </summary>
public sealed record Recurrence(RecurrenceUnit Unit, int Interval)
{
    public const int MaxInterval = 1000;

    public static Recurrence Daily { get; } = new(RecurrenceUnit.Day, 1);
    public static Recurrence Weekly { get; } = new(RecurrenceUnit.Week, 1);
    public static Recurrence Monthly { get; } = new(RecurrenceUnit.Month, 1);
    public static Recurrence Quarterly { get; } = new(RecurrenceUnit.Month, 3);
    public static Recurrence Yearly { get; } = new(RecurrenceUnit.Year, 1);

    public bool IsValid => Enum.IsDefined(Unit) && Interval >= 1 && Interval <= MaxInterval;
}

/// <summary>État d'une série (§8.5.4) : active, suspendue (reprise possible) ou arrêtée (réactivation possible).</summary>
public enum SeriesState
{
    Active = 0,
    Suspended = 1,
    Stopped = 2,
}

/// <summary>
/// Une série récurrente (§8.5) : un modèle qui génère des opérations effectives aux dates prévues. Le jour de répétition est celui de la date de
/// début (décision D11.1, point 27). <paramref name="ResumeFrom"/> : date à partir de laquelle la génération reprend après une
/// suspension, un arrêt, une suspension automatique (compte archivé) ou une modification ; les échéances antérieures sont ignorées.
/// <paramref name="AutoSuspended"/> : suspendue automatiquement parce qu'un de ses comptes est archivé (§7.4).
/// </summary>
public sealed record Series(
    long Id,
    OperationType Type,
    string Description,
    Money Amount,
    long AccountId,
    long? DestinationAccountId,
    long? CategoryId,
    string? Note,
    DateOnly StartDate,
    DateOnly? EndDate,
    Recurrence Recurrence,
    SeriesState State,
    bool AutoSuspended,
    DateOnly? ResumeFrom,
    DateOnly CreatedOn,
    DateOnly ModifiedOn);

/// <summary>Saisie d'une série.</summary>
public sealed record SeriesInput(
    OperationType Type,
    string? Description,
    Money Amount,
    long AccountId,
    long? DestinationAccountId,
    long? CategoryId,
    string? Note,
    DateOnly StartDate,
    DateOnly? EndDate,
    Recurrence Recurrence);
