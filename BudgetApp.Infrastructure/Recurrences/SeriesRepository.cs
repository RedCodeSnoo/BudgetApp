using System.Globalization;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Recurrences;

/// <summary>Issue d'une écriture de série.</summary>
public enum SeriesSaveStatus
{
    Saved,
    Invalid,
    NotFound,

    /// <summary>Le type d'une série ne change pas après sa création (décision D11.6).</summary>
    TypeChangeRefused,

    /// <summary>Changement d'état impossible depuis l'état actuel (reprendre une série active, par exemple).</summary>
    StateChangeRefused,
}

/// <summary>Résultat d'une écriture de série : la série enregistrée et le nombre d'opérations générées tout de suite (§8.5.3).</summary>
public sealed record SeriesSaveResult(
    SeriesSaveStatus Status,
    Series? Series,
    IReadOnlyList<OperationError> OperationErrors,
    IReadOnlyList<SeriesError> SeriesErrors,
    int GeneratedCount)
{
    public bool IsSaved => Status == SeriesSaveStatus.Saved;

    internal static SeriesSaveResult Failed(SeriesSaveStatus status) => new(status, null, [], [], 0);
}

/// <summary>Une occurrence générée d'une série : sa date prévue et l'opération créée (<c>null</c> si l'utilisateur l'a supprimée).</summary>
public sealed record SeriesOccurrence(long SeriesId, DateOnly PlannedDate, long? OperationId);

/// <summary>
/// Lecture et écriture des séries récurrentes (§8.5) et génération de leurs occurrences. Chaque écriture est une transaction qui prend le verrou
/// d'écriture dès le début : un lot d'occurrences est enregistré en entier ou pas du tout. La clé (série, date prévue) est unique en base ;
/// elle reste quand l'opération générée est supprimée, si bien qu'une occurrence supprimée ou modifiée n'est jamais générée de nouveau.
/// Les dates d'échéance viennent de <see cref="SeriesRules"/> (Core).
/// </summary>
public sealed class SeriesRepository
{
    private const string Columns =
        "id, type, description, amount_cents, account_id, destination_account_id, category_id, note, start_date, end_date, unit, interval_count, state, auto_suspended, resume_from, created_on, modified_on";

    private readonly SqliteDatabase _database;

    public SeriesRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>Toutes les séries, par description puis identifiant.</summary>
    public IReadOnlyList<Series> GetSeries()
    {
        using var connection = _database.OpenConnection();
        return ReadSeries(connection, null).OrderBy(s => s.Description, StringComparer.CurrentCultureIgnoreCase).ThenBy(s => s.Id).ToList();
    }

    /// <summary>Les occurrences déjà générées d'une série, de la plus récente à la plus ancienne.</summary>
    public IReadOnlyList<SeriesOccurrence> GetOccurrences(long seriesId)
    {
        using var connection = _database.OpenConnection();
        return ReadOccurrences(connection, null, seriesId).OrderByDescending(o => o.PlannedDate).ToList();
    }

    /// <summary>Les identifiants des opérations générées par une série (pour les reconnaître dans les listes).</summary>
    public IReadOnlySet<long> GetGeneratedOperationIds()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.Command(null, "SELECT operation_id FROM series_occurrences WHERE operation_id IS NOT NULL;");
        using var reader = command.ExecuteReader();
        var ids = new HashSet<long>();
        while (reader.Read())
            ids.Add(reader.GetInt64(0));
        return ids;
    }

    /// <summary>Pour chaque opération générée par une série : l'identifiant de cette série (calendrier des échéances).</summary>
    public IReadOnlyDictionary<long, long> GetGeneratedSeriesOf()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.Command(null, "SELECT operation_id, series_id FROM series_occurrences WHERE operation_id IS NOT NULL;");
        using var reader = command.ExecuteReader();
        var map = new Dictionary<long, long>();
        while (reader.Read())
            map[reader.GetInt64(0)] = reader.GetInt64(1);
        return map;
    }

    /// <summary>Crée une série puis génère aussitôt ses échéances passées ou du jour (§8.5.3 : une date de début passée génère rétroactivement).</summary>
    public SeriesSaveResult Create(SeriesInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);

        return _database.InTransaction((connection, transaction) =>
        {
            var validation = SeriesRules.Validate(input, OperationRows.ReadContext(connection, transaction, today));
            if (!validation.IsValid)
                return new SeriesSaveResult(SeriesSaveStatus.Invalid, null, validation.OperationErrors, validation.SeriesErrors, 0);
            var valid = validation.Valid!;

            connection.Run(
                transaction,
                $"""
                INSERT INTO series (type, description, amount_cents, account_id, destination_account_id, category_id, note, start_date, end_date, unit, interval_count, state, auto_suspended, resume_from, created_on, modified_on)
                VALUES ($type, $description, $amount, $account, $destination, $category, $note, $start, $end, $unit, $interval, 0, 0, NULL, $today, $today);
                """,
                Parameters(valid, today));
            var id = connection.LastInsertedId(transaction);

            var generated = GenerateFor(connection, transaction, ReadOne(connection, transaction, id)!, today);
            return new SeriesSaveResult(SeriesSaveStatus.Saved, ReadOne(connection, transaction, id), [], [], generated);
        });
    }

    /// <summary>
    /// Modifie une série. Les opérations déjà générées ne changent pas (§8.5.4) ; la génération reprend le lendemain (décision D11.5) :
    /// une modification ne crée jamais d'occurrence passée. Le type ne change pas.
    /// </summary>
    public SeriesSaveResult Update(long id, SeriesInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);

        return _database.InTransaction((connection, transaction) =>
        {
            var current = ReadOne(connection, transaction, id);
            if (current is null)
                return SeriesSaveResult.Failed(SeriesSaveStatus.NotFound);
            if (current.Type != input.Type)
                return SeriesSaveResult.Failed(SeriesSaveStatus.TypeChangeRefused);

            var validation = SeriesRules.Validate(input, OperationRows.ReadContext(connection, transaction, today));
            if (!validation.IsValid)
                return new SeriesSaveResult(SeriesSaveStatus.Invalid, null, validation.OperationErrors, validation.SeriesErrors, 0);
            var valid = validation.Valid!;

            var resume = today.AddDays(1);
            if (current.ResumeFrom is { } existing && existing > resume)
                resume = existing;

            var parameters = Parameters(valid, today).Concat([("$id", (object?)id), ("$resume", AccountRows.FormatDate(resume))]).ToArray();
            connection.Run(
                transaction,
                """
                UPDATE series
                SET description = $description, amount_cents = $amount, account_id = $account, destination_account_id = $destination,
                    category_id = $category, note = $note, start_date = $start, end_date = $end, unit = $unit, interval_count = $interval,
                    resume_from = $resume, modified_on = $today
                WHERE id = $id;
                """,
                parameters);

            return new SeriesSaveResult(SeriesSaveStatus.Saved, ReadOne(connection, transaction, id), [], [], 0);
        });
    }

    /// <summary>
    /// Change l'état d'une série (§8.5.4) : suspendre ou arrêter une série active ; reprendre une série suspendue ou réactiver une série arrêtée
    /// (vers <see cref="SeriesState.Active"/>) ; arrêter une série suspendue. À la reprise, les échéances manquées sont ignorées : la génération
    /// repart d'aujourd'hui inclus, et l'échéance du jour éventuelle est générée tout de suite.
    /// </summary>
    public SeriesSaveResult ChangeState(long id, SeriesState target, DateOnly today)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var current = ReadOne(connection, transaction, id);
            if (current is null)
                return SeriesSaveResult.Failed(SeriesSaveStatus.NotFound);

            var allowed = (current.State, target) switch
            {
                (SeriesState.Active, SeriesState.Suspended) => true,
                (SeriesState.Active, SeriesState.Stopped) => true,
                (SeriesState.Suspended, SeriesState.Stopped) => true,
                (SeriesState.Suspended, SeriesState.Active) => true,
                (SeriesState.Stopped, SeriesState.Active) => true,
                _ => false,
            };
            if (!allowed)
                return SeriesSaveResult.Failed(SeriesSaveStatus.StateChangeRefused);

            if (target == SeriesState.Active)
            {
                var resume = today;
                if (current.ResumeFrom is { } existing && existing > resume)
                    resume = existing;
                connection.Run(
                    transaction,
                    "UPDATE series SET state = 0, resume_from = $resume, modified_on = $today WHERE id = $id;",
                    ("$resume", AccountRows.FormatDate(resume)), ("$today", AccountRows.FormatDate(today)), ("$id", id));
            }
            else
            {
                connection.Run(
                    transaction,
                    "UPDATE series SET state = $state, modified_on = $today WHERE id = $id;",
                    ("$state", (long)target), ("$today", AccountRows.FormatDate(today)), ("$id", id));
            }

            var updated = ReadOne(connection, transaction, id)!;
            var generated = target == SeriesState.Active ? GenerateFor(connection, transaction, updated, today) : 0;
            return new SeriesSaveResult(SeriesSaveStatus.Saved, ReadOne(connection, transaction, id), [], [], generated);
        });
    }

    /// <summary>Supprime une série et ses clés d'occurrence ; les opérations déjà générées restent, comme des opérations ordinaires (§8.5.4).</summary>
    public bool Delete(long id)
    {
        return _database.InTransaction((connection, transaction) =>
            connection.Run(transaction, "DELETE FROM series WHERE id = $id;", ("$id", id)) > 0);
    }

    /// <summary>
    /// Génère toutes les échéances dues jusqu'à aujourd'hui inclus, pour toutes les séries, en un seul lot atomique (§8.5.3), avec leurs dates
    /// prévues d'origine. Met à jour la suspension automatique des séries dont un compte est archivé (§7.4) : une série dont le compte est de
    /// nouveau actif reprend à partir d'aujourd'hui, les échéances de la période d'archivage étant ignorées (décision D11.4).
    /// Renvoie le nombre d'opérations créées.
    /// </summary>
    public int GenerateDue(DateOnly today)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var total = 0;
            foreach (var series in ReadSeries(connection, transaction))
                total += GenerateFor(connection, transaction, series, today);
            return total;
        });
    }

    private static int GenerateFor(SqliteConnection connection, SqliteTransaction transaction, Series series, DateOnly today)
    {
        var context = OperationRows.ReadContext(connection, transaction, today);
        var archived = SeriesRules.TouchesArchivedAccount(series, context.Accounts);

        if (archived && !series.AutoSuspended)
        {
            connection.Run(transaction, "UPDATE series SET auto_suspended = 1 WHERE id = $id;", ("$id", series.Id));
            return 0;
        }

        if (!archived && series.AutoSuspended)
        {
            var resume = series.ResumeFrom is { } existing && existing > today ? existing : today;
            connection.Run(
                transaction,
                "UPDATE series SET auto_suspended = 0, resume_from = $resume WHERE id = $id;",
                ("$resume", AccountRows.FormatDate(resume)), ("$id", series.Id));
            series = series with { AutoSuspended = false, ResumeFrom = resume };
        }

        var keys = ReadOccurrences(connection, transaction, series.Id).Select(o => o.PlannedDate).ToHashSet();
        var count = 0;
        foreach (var date in SeriesRules.DueDates(series, today, keys, archived))
        {
            var input = new OperationInput(
                series.Type, date, series.Description, series.Amount, series.AccountId, series.DestinationAccountId, series.CategoryId,
                series.Note, null, null);
            var validation = OperationValidator.Validate(input, context);
            if (!validation.IsValid)
                continue;

            var operation = OperationRepository.InsertValid(connection, transaction, validation.Valid!, today);
            connection.Run(
                transaction,
                "INSERT INTO series_occurrences (series_id, planned_date, operation_id) VALUES ($series, $date, $operation);",
                ("$series", series.Id), ("$date", AccountRows.FormatDate(date)), ("$operation", operation.Id));
            count++;
        }

        return count;
    }

    private static (string Name, object? Value)[] Parameters(SeriesInput valid, DateOnly today) =>
    [
        ("$type", (long)valid.Type),
        ("$description", valid.Description),
        ("$amount", valid.Amount.Cents),
        ("$account", valid.AccountId),
        ("$destination", valid.DestinationAccountId),
        ("$category", valid.CategoryId),
        ("$note", valid.Note),
        ("$start", AccountRows.FormatDate(valid.StartDate)),
        ("$end", valid.EndDate is { } end ? AccountRows.FormatDate(end) : null),
        ("$unit", (long)valid.Recurrence.Unit),
        ("$interval", (long)valid.Recurrence.Interval),
        ("$today", AccountRows.FormatDate(today)),
    ];

    private static Series? ReadOne(SqliteConnection connection, SqliteTransaction? transaction, long id) =>
        ReadSeries(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();

    private static List<Series> ReadSeries(SqliteConnection connection, SqliteTransaction? transaction, string where = "", params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Command(transaction, $"SELECT {Columns} FROM series {where};", parameters);
        using var reader = command.ExecuteReader();
        var list = new List<Series>();
        while (reader.Read())
        {
            list.Add(new Series(
                reader.GetInt64(0),
                (OperationType)reader.GetInt64(1),
                reader.GetString(2),
                Money.FromCents(reader.GetInt64(3)),
                reader.GetInt64(4),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6),
                reader.IsDBNull(7) ? null : reader.GetString(7),
                ParseDate(reader.GetString(8)),
                reader.IsDBNull(9) ? null : ParseDate(reader.GetString(9)),
                new Recurrence((RecurrenceUnit)reader.GetInt64(10), (int)reader.GetInt64(11)),
                (SeriesState)reader.GetInt64(12),
                reader.GetInt64(13) == 1,
                reader.IsDBNull(14) ? null : ParseDate(reader.GetString(14)),
                ParseDate(reader.GetString(15)),
                ParseDate(reader.GetString(16))));
        }

        return list;
    }

    private static List<SeriesOccurrence> ReadOccurrences(SqliteConnection connection, SqliteTransaction? transaction, long seriesId)
    {
        using var command = connection.Command(
            transaction, "SELECT series_id, planned_date, operation_id FROM series_occurrences WHERE series_id = $id;", ("$id", seriesId));
        using var reader = command.ExecuteReader();
        var list = new List<SeriesOccurrence>();
        while (reader.Read())
            list.Add(new SeriesOccurrence(reader.GetInt64(0), ParseDate(reader.GetString(1)), reader.IsDBNull(2) ? null : reader.GetInt64(2)));
        return list;
    }

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, AccountRows.DateFormat, CultureInfo.InvariantCulture);
}
