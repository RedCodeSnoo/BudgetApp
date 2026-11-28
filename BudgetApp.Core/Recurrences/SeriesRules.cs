using BudgetApp.Core.Accounts;
using BudgetApp.Core.Operations;

namespace BudgetApp.Core.Recurrences;

/// <summary>Refus propres à une série, en plus des règles d'une opération.</summary>
public enum SeriesError
{
    /// <summary>Une série est une dépense, un revenu ou un virement (§8.5.1) ; jamais un ajustement (point 23(e)).</summary>
    TypeNotAllowed,

    /// <summary>La date de fin précède la date de début (§8.5.1).</summary>
    EndBeforeStart,

    /// <summary>La périodicité n'est pas « tous les N » avec N entre 1 et 1000.</summary>
    RecurrenceInvalid,
}

/// <summary>Résultat de la validation d'une série : erreurs d'opération (texte, montant, comptes, catégorie…) et erreurs propres à la série.</summary>
public sealed record SeriesValidationResult(IReadOnlyList<OperationError> OperationErrors, IReadOnlyList<SeriesError> SeriesErrors, SeriesInput? Valid)
{
    public bool IsValid => OperationErrors.Count == 0 && SeriesErrors.Count == 0;
}

/// <summary>
/// Règles des séries (§8.5) : validation (mêmes règles qu'une opération, §8.5.1, plus la date de fin et la périodicité), échéances à générer,
/// suspension automatique quand un compte est archivé (§7.4, point 15), prochaines occurrences prévues (pour les prévisions et le tableau de bord).
/// </summary>
public static class SeriesRules
{
    public static SeriesValidationResult Validate(SeriesInput input, OperationContext context)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(context);

        var seriesErrors = new List<SeriesError>();
        if (input.Type is not (OperationType.Expense or OperationType.Income or OperationType.Transfer))
            seriesErrors.Add(SeriesError.TypeNotAllowed);
        if (input.EndDate is { } end && end < input.StartDate)
            seriesErrors.Add(SeriesError.EndBeforeStart);
        if (input.Recurrence is null || !input.Recurrence.IsValid)
            seriesErrors.Add(SeriesError.RecurrenceInvalid);

        // Les règles d'une opération s'appliquent à la série (§8.5.1) ; la date de début sert de date (aucune règle de date n'y est liée hors ajustement).
        var asOperation = new OperationInput(
            input.Type, input.StartDate, input.Description, input.Amount, input.AccountId, input.DestinationAccountId,
            input.CategoryId, input.Note, null, null);
        var operation = OperationValidator.Validate(asOperation, context);

        if (operation.IsValid && seriesErrors.Count == 0)
        {
            var valid = operation.Valid!;
            return new SeriesValidationResult([], [], input with { Description = valid.Description, Note = valid.Note });
        }

        return new SeriesValidationResult(operation.Errors, seriesErrors, null);
    }

    /// <summary>
    /// Vrai si la série concerne un compte archivé (compte concerné ou l'un des deux comptes d'un virement) : elle est alors suspendue
    /// automatiquement (§7.4 ; décision D11.4 pour le virement dont un seul compte est archivé, point 15(c)).
    /// </summary>
    public static bool TouchesArchivedAccount(Series series, IReadOnlyDictionary<long, AccountState> accounts)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(accounts);
        return IsArchived(series.AccountId, accounts) || (series.DestinationAccountId is { } destination && IsArchived(destination, accounts));
    }

    /// <summary>
    /// Les échéances à générer aujourd'hui (§8.5.3) : dates du calendrier de la série, de la date de début (ou de la date de reprise si elle est
    /// postérieure) jusqu'à aujourd'hui inclus, bornées par la date de fin, et qui n'ont pas encore de clé d'occurrence. Une série suspendue,
    /// arrêtée ou dont un compte est archivé ne génère rien. Les échéances antérieures à la date de reprise sont ignorées (point 9, point 10).
    /// </summary>
    public static IReadOnlyList<DateOnly> DueDates(Series series, DateOnly today, IReadOnlySet<DateOnly> existingKeys, bool accountArchived)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(existingKeys);
        if (series.State != SeriesState.Active || accountArchived)
            return [];

        var from = series.ResumeFrom is { } resume && resume > series.StartDate ? resume : series.StartDate;
        return SeriesSchedule.Between(series.StartDate, series.EndDate, series.Recurrence, from, today)
            .Where(date => !existingKeys.Contains(date))
            .ToList();
    }

    /// <summary>
    /// Les prochaines occurrences prévues (non encore générées) entre demain et <paramref name="until"/> inclus, pour une série active dont aucun
    /// compte n'est archivé. Ce sont des opérations prévues au sens du §6.3 : calculées, jamais enregistrées (principe du §6.3, décision D11.2).
    /// </summary>
    public static IReadOnlyList<DateOnly> Upcoming(Series series, DateOnly today, DateOnly until, bool accountArchived)
    {
        ArgumentNullException.ThrowIfNull(series);
        if (series.State != SeriesState.Active || accountArchived || until <= today)
            return [];

        var from = today.AddDays(1);
        if (series.ResumeFrom is { } resume && resume > from)
            from = resume;
        return SeriesSchedule.Between(series.StartDate, series.EndDate, series.Recurrence, from, until).ToList();
    }

    /// <summary>La prochaine occurrence à venir (après aujourd'hui), ou <c>null</c> (série terminée, suspendue, arrêtée ou compte archivé).</summary>
    /// <summary>
    /// Les <paramref name="count"/> prochaines échéances après aujourd'hui, calculées une à une (sans parcourir toutes les échéances jusqu'à
    /// l'an 9999 : correction de lenteur du 2026-11-29). Même règle que <see cref="Upcoming"/> : série active, compte non archivé, reprise respectée.
    /// </summary>
    public static IReadOnlyList<DateOnly> NextOccurrences(Series series, DateOnly today, int count, bool accountArchived)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (series.State != SeriesState.Active || accountArchived || count == 0)
            return [];
        var from = today.AddDays(1);
        if (series.ResumeFrom is { } resume && resume > from)
            from = resume;
        var to = series.EndDate ?? DateOnly.MaxValue;
        return to < from ? [] : SeriesSchedule.Between(series.StartDate, series.EndDate, series.Recurrence, from, to).Take(count).ToList();
    }

    public static DateOnly? Next(Series series, DateOnly today, bool accountArchived)
    {
        ArgumentNullException.ThrowIfNull(series);
        if (series.State != SeriesState.Active || accountArchived)
            return null;
        var from = today.AddDays(1);
        if (series.ResumeFrom is { } resume && resume > from)
            from = resume;
        var to = series.EndDate ?? DateOnly.MaxValue;
        return to < from ? null : SeriesSchedule.Between(series.StartDate, series.EndDate, series.Recurrence, from, to).Cast<DateOnly?>().FirstOrDefault();
    }

    /// <summary>Nombre d'occurrences passées (jusqu'à aujourd'hui inclus) que la création d'une série générera immédiatement (§8.5.3).</summary>
    public static int RetroactiveCount(SeriesInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Recurrence is null || !input.Recurrence.IsValid || input.StartDate > today)
            return 0;
        return SeriesSchedule.Between(input.StartDate, input.EndDate, input.Recurrence, input.StartDate, today).Count();
    }

    private static bool IsArchived(long accountId, IReadOnlyDictionary<long, AccountState> accounts) =>
        accounts.TryGetValue(accountId, out var state) && state == AccountState.Archived;
}
