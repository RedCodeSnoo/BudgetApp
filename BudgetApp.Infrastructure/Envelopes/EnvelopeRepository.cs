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

    /// <summary>Le compte du projet n'existe pas ou est archivé.</summary>
    AccountInvalid,

    /// <summary>Le virement de mise de côté a été refusé (compte archivé, montant trop grand…).</summary>
    TransferRefused,
}

public sealed record EnvelopeSaveResult(EnvelopeSaveStatus Status, IReadOnlyList<EnvelopeError> Errors, Envelope? Envelope)
{
    public bool IsSaved => Status == EnvelopeSaveStatus.Saved;
}

/// <summary>
/// Toutes les données des projets, lues ensemble. <paramref name="Refunds"/> associe le virement de reprise à la dépense qu'il rembourse.
/// </summary>
public sealed record EnvelopeData(
    IReadOnlyList<Envelope> Envelopes,
    IReadOnlyList<EnvelopeMovement> Movements,
    IReadOnlyDictionary<long, long> Assignments,
    IReadOnlyDictionary<long, long>? Refunds = null)
{
    /// <summary>
    /// Le projet de chaque opération qui en a un : dépense affectée, virement de mise de côté, virement de reprise (badge dans la liste des
    /// opérations).
    /// </summary>
    public IReadOnlyDictionary<long, long> ProjectOfOperations()
    {
        var map = new Dictionary<long, long>(Assignments);
        foreach (var movement in Movements)
        {
            if (movement.OperationId is { } operation)
                map[operation] = movement.EnvelopeId;
        }

        foreach (var (transfer, expense) in Refunds ?? new Dictionary<long, long>())
        {
            if (Assignments.TryGetValue(expense, out var project))
                map[transfer] = project;
        }

        return map;
    }
}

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
            ReadAssignments(connection, null),
            ReadRefunds(connection, null));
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
                INSERT INTO envelopes (name, name_key, color_key, target_cents, target_date, rule_category_id, created_on, account_id)
                VALUES ($name, $key, $color, $target, $date, $rule, $today, $account);
                """,
                ("$name", valid.Name), ("$key", NameRules.ComparisonKey(valid.Name!)), ("$color", valid.ColorKey),
                ("$target", valid.Target?.Cents), ("$date", valid.TargetDate is { } d ? AccountRows.FormatDate(d) : null),
                ("$rule", valid.RuleCategoryId), ("$today", AccountRows.FormatDate(today)), ("$account", valid.AccountId));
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
                UPDATE envelopes SET name = $name, name_key = $key, color_key = $color, target_cents = $target, target_date = $date, rule_category_id = $rule,
                                     account_id = $account
                WHERE id = $id;
                """,
                ("$name", valid.Name), ("$key", NameRules.ComparisonKey(valid.Name!)), ("$color", valid.ColorKey),
                ("$target", valid.Target?.Cents), ("$date", valid.TargetDate is { } d ? AccountRows.FormatDate(d) : null),
                ("$rule", valid.RuleCategoryId), ("$account", valid.AccountId), ("$id", id));
            return new EnvelopeSaveResult(EnvelopeSaveStatus.Saved, [], ReadEnvelopes(connection, transaction).Single(e => e.Id == id));
        });
    }

    /// <summary>Supprime une enveloppe, ses mouvements et ses affectations ; les opérations restent, sans enveloppe (§7.5).</summary>
    public bool Delete(long id) =>
        _database.InTransaction((connection, transaction) => connection.Run(transaction, "DELETE FROM envelopes WHERE id = $id;", ("$id", id)) > 0);

    /// <summary>
    /// Ajoute une mise de côté ou une libération datée du jour. Une libération ne dépasse jamais le disponible (décision D12.6) ; une mise
    /// de côté comble d'abord un déficit. Avec <paramref name="transferFromAccountId"/>, une mise de côté s'accompagne d'un vrai virement de ce
    /// compte vers le compte du projet, dans la même transaction (supprimer ce virement supprimera la mise de côté).
    /// </summary>
    public EnvelopeSaveResult AddMovement(
        long envelopeId, EnvelopeMovementKind kind, Money amount, string? note, DateOnly today, long? transferFromAccountId = null)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var envelope = ReadEnvelopes(connection, transaction).FirstOrDefault(e => e.Id == envelopeId);
            if (envelope is null)
                return new EnvelopeSaveResult(EnvelopeSaveStatus.NotFound, [], null);

            var movements = ProjectRules.MovementsUntil(ReadMovements(connection, transaction), today);
            var expenses = EnvelopeRules.AssignedExpenses(
                envelopeId, OperationRows.ReadOperations(connection, transaction), ReadAssignments(connection, transaction), today);
            var status = EnvelopeRules.Status(envelope, movements, expenses);
            var errors = EnvelopeRules.ValidateMovement(kind, amount, note, status.Available);
            if (errors.Count > 0)
                return new EnvelopeSaveResult(EnvelopeSaveStatus.Invalid, errors, null);

            long? operationId = null;
            if (kind == EnvelopeMovementKind.Contribution && transferFromAccountId is { } source && envelope.AccountId is { } destination)
            {
                var input = new OperationInput(OperationType.Transfer, today, ProjectRules.SavingDescription(envelope.Name), amount, source, destination,
                    null, null, null, null);
                var validation = OperationValidator.Validate(input, OperationRows.ReadContext(connection, transaction, today));
                if (!validation.IsValid)
                    return new EnvelopeSaveResult(EnvelopeSaveStatus.TransferRefused, [], null);
                operationId = OperationRepository.InsertValid(connection, transaction, validation.Valid!, today).Id;
            }

            connection.Run(
                transaction,
                """
                INSERT INTO envelope_movements (envelope_id, movement_date, kind, amount_cents, note, operation_id)
                VALUES ($envelope, $date, $kind, $amount, $note, $operation);
                """,
                ("$envelope", envelopeId), ("$date", AccountRows.FormatDate(today)), ("$kind", (long)kind), ("$amount", amount.Cents),
                ("$note", OperationNote.Validate(note).Text), ("$operation", operationId));
            return new EnvelopeSaveResult(EnvelopeSaveStatus.Saved, [], envelope);
        });
    }

    /// <summary>
    /// Convertit les objectifs d'épargne (fonction remplacée par les projets le 2026-11-29) en projets rattachés au même compte, dans une seule
    /// transaction. Chaque projet réserve d'emblée ce qui reste libre sur le compte, sans dépasser l'objectif
    /// (<see cref="ProjectRules.InitialReservation"/>). Un nom déjà pris reçoit la mention « (objectif) ». Les objectifs convertis sont retirés de
    /// leur ancienne table ; rien d'autre ne change. Renvoie le nombre d'objectifs convertis (zéro quand il n'y en a plus).
    /// </summary>
    public int ConvertSavingsGoals(DateOnly today)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var goals = new List<(long Id, string Name, long AccountId, long Target, string? Date, string CreatedOn)>();
            using (var command = connection.Command(
                       transaction, "SELECT id, name, account_id, target_cents, target_date, created_on FROM savings_goals ORDER BY id;"))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    goals.Add((reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3),
                        reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5)));
                }
            }

            if (goals.Count == 0)
                return 0;

            var accounts = AccountRows.ReadAccounts(connection, transaction).ToDictionary(a => a.Id);
            var operations = OperationRows.ReadOperations(connection, transaction);
            foreach (var goal in goals)
            {
                var name = goal.Name.Length <= EnvelopeRules.MaxNameLength ? goal.Name : goal.Name[..EnvelopeRules.MaxNameLength].TrimEnd();
                for (var attempt = 1; connection.Exists(transaction, "SELECT 1 FROM envelopes WHERE name_key = $key;", ("$key", NameRules.ComparisonKey(name))); attempt++)
                {
                    var suffix = attempt == 1 ? " (objectif)" : $" (objectif {attempt})";
                    var stem = goal.Name.Length + suffix.Length <= EnvelopeRules.MaxNameLength
                        ? goal.Name
                        : goal.Name[..(EnvelopeRules.MaxNameLength - suffix.Length)].TrimEnd();
                    name = stem + suffix;
                }

                connection.Run(
                    transaction,
                    """
                    INSERT INTO envelopes (name, name_key, color_key, target_cents, target_date, rule_category_id, created_on, account_id)
                    VALUES ($name, $key, NULL, $target, $date, NULL, $created, $account);
                    """,
                    ("$name", name), ("$key", NameRules.ComparisonKey(name)), ("$target", goal.Target), ("$date", goal.Date),
                    ("$created", goal.CreatedOn), ("$account", goal.AccountId));
                var projectId = connection.LastInsertedId(transaction);

                if (accounts.TryGetValue(goal.AccountId, out var account))
                {
                    var balance = BalanceCalculator.RealBalance(account.InitialBalance, account.Id, operations, today);
                    var envelopes = ReadEnvelopes(connection, transaction);
                    var movements = ProjectRules.MovementsUntil(ReadMovements(connection, transaction), today);
                    var assignments = ReadAssignments(connection, transaction);
                    var reserved = ProjectRules.Reservation(account.Id, balance, envelopes
                        .Where(e => e.AccountId == account.Id && e.Id != projectId)
                        .Select(e => EnvelopeRules.Status(e, movements, EnvelopeRules.AssignedExpenses(e.Id, operations, assignments, today)))).Reserved;
                    var initial = ProjectRules.InitialReservation(Money.FromCents(goal.Target), balance, reserved);
                    if (initial.Sign > 0)
                    {
                        connection.Run(
                            transaction,
                            "INSERT INTO envelope_movements (envelope_id, movement_date, kind, amount_cents, note) VALUES ($envelope, $date, 0, $amount, $note);",
                            ("$envelope", projectId), ("$date", AccountRows.FormatDate(today)), ("$amount", initial.Cents),
                            ("$note", "Reprise de l'objectif d'épargne"));
                    }
                }

                connection.Run(transaction, "DELETE FROM savings_goals WHERE id = $id;", ("$id", goal.Id));
            }

            return goals.Count;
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

        // Un projet se rattache à un compte actif ; un projet déjà rattaché à un compte archivé peut garder ce compte.
        if (valid.AccountId is { } account
            && !connection.Exists(transaction, "SELECT 1 FROM accounts WHERE id = $id AND (is_archived = 0 OR id IN (SELECT account_id FROM envelopes WHERE id = $self));",
                ("$id", account), ("$self", excludingId ?? -1L)))
            return new EnvelopeSaveResult(EnvelopeSaveStatus.AccountInvalid, [], null);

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
            transaction, "SELECT id, name, color_key, target_cents, target_date, rule_category_id, created_on, account_id FROM envelopes;");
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
                ParseDate(reader.GetString(6)),
                reader.IsDBNull(7) ? null : reader.GetInt64(7)));
        }

        return list;
    }

    private static List<EnvelopeMovement> ReadMovements(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.Command(transaction, "SELECT id, envelope_id, movement_date, kind, amount_cents, note, operation_id FROM envelope_movements;");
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
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetInt64(6)));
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

    /// <summary>Virements de reprise : virement → dépense remboursée.</summary>
    private static Dictionary<long, long> ReadRefunds(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.Command(transaction, "SELECT transfer_id, expense_id FROM project_refunds;");
        using var reader = command.ExecuteReader();
        var map = new Dictionary<long, long>();
        while (reader.Read())
            map[reader.GetInt64(0)] = reader.GetInt64(1);
        return map;
    }

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, AccountRows.DateFormat, CultureInfo.InvariantCulture);
}
