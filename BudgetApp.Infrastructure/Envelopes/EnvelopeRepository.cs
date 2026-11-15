using System.Globalization;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Envelopes;

/// <summary>Issue d'une écriture d'enveloppe ou de mouvement.</summary>
public enum EnvelopeSaveStatus
{
    Saved,
    Invalid,
    NotFound,
    DuplicateName,

    /// <summary>La catégorie de la règle n'existe pas ou n'est pas une catégorie de dépense.</summary>
    RuleCategoryInvalid,

    /// <summary>La catégorie sert déjà de règle à une autre enveloppe.</summary>
    RuleCategoryTaken,
}

public sealed record EnvelopeSaveResult(EnvelopeSaveStatus Status, IReadOnlyList<EnvelopeError> Errors, Envelope? Envelope)
{
    public bool IsSaved => Status == EnvelopeSaveStatus.Saved;
}

/// <summary>Toutes les données des enveloppes, lues ensemble.</summary>
public sealed record EnvelopeData(IReadOnlyList<Envelope> Envelopes, IReadOnlyList<EnvelopeMovement> Movements, IReadOnlyDictionary<long, long> Assignments);

/// <summary>
/// Lecture et écriture des enveloppes virtuelles (§7.5), de leurs contributions et retraits. L'affectation d'une dépense à une enveloppe
/// s'enregistre avec la dépense (<see cref="OperationRepository.CreateOperation"/>). Chaque écriture est une transaction qui prend le verrou
/// d'écriture dès le début ; un retrait est validé contre le disponible calculé dans cette même transaction. Les opérations ne sont jamais
/// modifiées ni supprimées ici.
/// </summary>
public sealed class EnvelopeRepository
{
    private readonly SqliteDatabase _database;

    public EnvelopeRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    public EnvelopeData GetData()
    {
        using var connection = _database.OpenConnection();
        return new EnvelopeData(
            ReadEnvelopes(connection, null).OrderBy(e => e.Name, Comparer<string>.Create(NameRules.CompareForSort)).ThenBy(e => e.Id).ToList(),
            ReadMovements(connection, null),
            ReadAssignments(connection, null));
    }

    public EnvelopeSaveResult Create(EnvelopeInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        return _database.InTransaction((connection, transaction) =>
        {
            var check = Check(connection, transaction, input, null);
            if (check.Status != EnvelopeSaveStatus.Saved)
                return check;
            var valid = EnvelopeRules.Validate(input).Valid!;

            connection.Run(
                transaction,
                """
                INSERT INTO envelopes (name, name_key, color_key, target_cents, target_date, rule_category_id, created_on)
                VALUES ($name, $key, $color, $target, $date, $rule, $today);
                """,
                ("$name", valid.Name), ("$key", NameRules.ComparisonKey(valid.Name!)), ("$color", valid.ColorKey),
                ("$target", valid.Target?.Cents), ("$date", valid.TargetDate is { } d ? AccountRows.FormatDate(d) : null),
                ("$rule", valid.RuleCategoryId), ("$today", AccountRows.FormatDate(today)));
            var id = connection.LastInsertedId(transaction);
            return new EnvelopeSaveResult(EnvelopeSaveStatus.Saved, [], ReadEnvelopes(connection, transaction).Single(e => e.Id == id));
        });
    }

    /// <summary>Modifie une enveloppe ; une nouvelle règle de catégorie ne change jamais les dépenses déjà enregistrées (§7.5).</summary>
    public EnvelopeSaveResult Update(long id, EnvelopeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return _database.InTransaction((connection, transaction) =>
        {
            if (!connection.Exists(transaction, "SELECT 1 FROM envelopes WHERE id = $id;", ("$id", id)))
                return new EnvelopeSaveResult(EnvelopeSaveStatus.NotFound, [], null);
            var check = Check(connection, transaction, input, id);
            if (check.Status != EnvelopeSaveStatus.Saved)
                return check;
            var valid = EnvelopeRules.Validate(input).Valid!;

            connection.Run(
                transaction,
                """
                UPDATE envelopes SET name = $name, name_key = $key, color_key = $color, target_cents = $target, target_date = $date, rule_category_id = $rule
                WHERE id = $id;
                """,
                ("$name", valid.Name), ("$key", NameRules.ComparisonKey(valid.Name!)), ("$color", valid.ColorKey),
                ("$target", valid.Target?.Cents), ("$date", valid.TargetDate is { } d ? AccountRows.FormatDate(d) : null),
                ("$rule", valid.RuleCategoryId), ("$id", id));
            return new EnvelopeSaveResult(EnvelopeSaveStatus.Saved, [], ReadEnvelopes(connection, transaction).Single(e => e.Id == id));
        });
    }

    /// <summary>Supprime une enveloppe, ses mouvements et ses affectations ; les opérations restent, sans enveloppe (§7.5).</summary>
    public bool Delete(long id) =>
        _database.InTransaction((connection, transaction) => connection.Run(transaction, "DELETE FROM envelopes WHERE id = $id;", ("$id", id)) > 0);

    /// <summary>
    /// Ajoute une contribution ou un retrait daté du jour. Un retrait ne dépasse jamais le disponible (décision D12.6) ; une contribution
    /// comble d'abord un déficit.
    /// </summary>
    public EnvelopeSaveResult AddMovement(long envelopeId, EnvelopeMovementKind kind, Money amount, string? note, DateOnly today)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var envelope = ReadEnvelopes(connection, transaction).FirstOrDefault(e => e.Id == envelopeId);
            if (envelope is null)
                return new EnvelopeSaveResult(EnvelopeSaveStatus.NotFound, [], null);

            var movements = ReadMovements(connection, transaction);
            var expenses = EnvelopeRules.AssignedExpenses(
                envelopeId, OperationRows.ReadOperations(connection, transaction), ReadAssignments(connection, transaction), today);
            var status = EnvelopeRules.Status(envelope, movements, expenses);
            var errors = EnvelopeRules.ValidateMovement(kind, amount, note, status.Available);
            if (errors.Count > 0)
                return new EnvelopeSaveResult(EnvelopeSaveStatus.Invalid, errors, null);

            connection.Run(
                transaction,
                "INSERT INTO envelope_movements (envelope_id, movement_date, kind, amount_cents, note) VALUES ($envelope, $date, $kind, $amount, $note);",
                ("$envelope", envelopeId), ("$date", AccountRows.FormatDate(today)), ("$kind", (long)kind), ("$amount", amount.Cents),
                ("$note", OperationNote.Validate(note).Text));
            return new EnvelopeSaveResult(EnvelopeSaveStatus.Saved, [], envelope);
        });
    }

    /// <summary>Supprime une contribution ou un retrait (correction de l'historique).</summary>
    public bool DeleteMovement(long movementId) =>
        _database.InTransaction((connection, transaction) =>
            connection.Run(transaction, "DELETE FROM envelope_movements WHERE id = $id;", ("$id", movementId)) > 0);

    private static EnvelopeSaveResult Check(SqliteConnection connection, SqliteTransaction transaction, EnvelopeInput input, long? excludingId)
    {
        var validation = EnvelopeRules.Validate(input);
        if (!validation.IsValid)
            return new EnvelopeSaveResult(EnvelopeSaveStatus.Invalid, validation.Errors, null);
        var valid = validation.Valid!;

        if (connection.Exists(transaction, "SELECT 1 FROM envelopes WHERE name_key = $key AND id <> $id;",
                ("$key", NameRules.ComparisonKey(valid.Name!)), ("$id", excludingId ?? -1L)))
            return new EnvelopeSaveResult(EnvelopeSaveStatus.DuplicateName, [], null);

        if (valid.RuleCategoryId is { } category)
        {
            if (!connection.Exists(transaction, "SELECT 1 FROM categories WHERE id = $id AND kind = 0;", ("$id", category)))
                return new EnvelopeSaveResult(EnvelopeSaveStatus.RuleCategoryInvalid, [], null);
            if (connection.Exists(transaction, "SELECT 1 FROM envelopes WHERE rule_category_id = $category AND id <> $id;",
                    ("$category", category), ("$id", excludingId ?? -1L)))
                return new EnvelopeSaveResult(EnvelopeSaveStatus.RuleCategoryTaken, [], null);
        }

        return new EnvelopeSaveResult(EnvelopeSaveStatus.Saved, [], null);
    }

    private static List<Envelope> ReadEnvelopes(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.Command(
            transaction, "SELECT id, name, color_key, target_cents, target_date, rule_category_id, created_on FROM envelopes;");
        using var reader = command.ExecuteReader();
        var list = new List<Envelope>();
        while (reader.Read())
        {
            list.Add(new Envelope(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : Money.FromCents(reader.GetInt64(3)),
                reader.IsDBNull(4) ? null : ParseDate(reader.GetString(4)),
                reader.IsDBNull(5) ? null : reader.GetInt64(5),
                ParseDate(reader.GetString(6))));
        }

        return list;
    }

    private static List<EnvelopeMovement> ReadMovements(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.Command(transaction, "SELECT id, envelope_id, movement_date, kind, amount_cents, note FROM envelope_movements;");
        using var reader = command.ExecuteReader();
        var list = new List<EnvelopeMovement>();
        while (reader.Read())
        {
            list.Add(new EnvelopeMovement(
                reader.GetInt64(0),
                reader.GetInt64(1),
                ParseDate(reader.GetString(2)),
                (EnvelopeMovementKind)reader.GetInt64(3),
                Money.FromCents(reader.GetInt64(4)),
                reader.IsDBNull(5) ? null : reader.GetString(5)));
        }

        return list;
    }

    private static Dictionary<long, long> ReadAssignments(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.Command(transaction, "SELECT operation_id, envelope_id FROM operation_envelopes;");
        using var reader = command.ExecuteReader();
        var map = new Dictionary<long, long>();
        while (reader.Read())
            map[reader.GetInt64(0)] = reader.GetInt64(1);
        return map;
    }

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, AccountRows.DateFormat, CultureInfo.InvariantCulture);
}
