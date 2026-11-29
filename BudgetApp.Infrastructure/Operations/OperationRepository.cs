using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Operations;

/// <summary>
/// Lecture et écriture des opérations dans la base SQLite (cahier des charges §8, §28 points 12, 30, 32, 34 et 37).
/// Chaque écriture s'exécute dans une transaction qui prend le verrou d'écriture dès le début : la validation, qui lit l'état des comptes
/// et le type des catégories dans cette même transaction, et l'écriture qui suit ne peuvent pas être séparées par une autre modification.
/// Un virement est une seule ligne : il est donc enregistré ou refusé en entier. Les règles viennent de <c>Core</c> ; les refus attendus
/// sont des valeurs de retour, seules les pannes (disque, verrou) lèvent des exceptions. Les soldes ne sont pas calculés ici : <c>Core</c>
/// les calcule à partir des opérations lues (<see cref="BalanceCalculator"/>).
/// </summary>
public sealed class OperationRepository
{
    private readonly SqliteDatabase _database;

    public OperationRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>Toutes les opérations, dans l'ordre d'affichage (date la plus récente d'abord, puis création la plus récente).</summary>
    public IReadOnlyList<Operation> GetOperations()
    {
        using var connection = _database.OpenConnection();
        return OperationRows.ReadOperations(connection, null).OrderBy(operation => operation, OperationOrdering.Instance).ToList();
    }

    /// <summary>Les opérations qui concernent un compte (compte concerné ou destinataire d'un virement), dans l'ordre d'affichage.</summary>
    public IReadOnlyList<Operation> GetOperationsOfAccount(long accountId)
    {
        using var connection = _database.OpenConnection();
        return OperationRows
            .ReadOperations(connection, null, "WHERE account_id = $id OR destination_account_id = $id", ("$id", accountId))
            .OrderBy(operation => operation, OperationOrdering.Instance)
            .ToList();
    }

    /// <summary>Vrai si au moins une opération (effective ou prévue) ou une série récurrente utilise cette catégorie : son type n'est alors plus modifiable.</summary>
    public bool IsCategoryUsed(long categoryId)
    {
        using var connection = _database.OpenConnection();
        return OperationRows.CategoryIsUsed(connection, null, categoryId);
    }

    public Operation? GetOperation(long id)
    {
        using var connection = _database.OpenConnection();
        return OperationRows.ReadOperations(connection, null, "WHERE id = $id", ("$id", id)).FirstOrDefault();
    }

    /// <summary>Crée une opération. <paramref name="today"/> sert à la validation (date d'un ajustement) et de date de création et de modification.</summary>
    /// <param name="parts">Sous-opérations (§10) d'une dépense ou d'un revenu ; <c>null</c> ou vide : aucune.</param>
    public OperationSaveResult CreateOperation(OperationInput input, DateOnly today, EnvelopeChoice? envelope = null, IReadOnlyList<SplitPart>? parts = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        return _database.InTransaction((connection, transaction) =>
        {
            var validation = OperationValidator.Validate(input, OperationRows.ReadContext(connection, transaction, today));
            if (!validation.IsValid)
                return OperationSaveResult.Invalid(validation.Errors);
            var valid = validation.Valid!;
            var plan = PlanProject(connection, transaction, valid, envelope, today);
            if (plan.Error is { } projectError)
                return OperationSaveResult.Failed(projectError);

            var splitErrors = SplitRules.Validate(valid.Type, valid.Amount, parts ?? [], ReadCategoryKinds(connection, transaction));
            if (splitErrors.Count > 0)
                return OperationSaveResult.Failed(OperationSaveStatus.SplitInvalid) with { SplitErrors = splitErrors };

            var created = InsertValid(connection, transaction, valid, today);
            ApplyEnvelope(connection, transaction, created.Id, valid, envelope, plan.Refund, today);
            WriteSplits(connection, transaction, created.Id, parts ?? []);
            return OperationSaveResult.Saved(created);
        });
    }

    /// <summary>
    /// Modifie une opération : tous ses champs sauf l'identifiant et la date de création ; la date de modification devient <paramref name="today"/>.
    /// Refusée si l'opération concerne un compte archivé, si son virement a perdu l'un de ses comptes (voir <see cref="UpdateKeptTransfer"/>),
    /// ou si le changement de type est interdit.
    /// </summary>
    /// <param name="parts">
    /// Nouvelles sous-opérations (une liste vide les retire toutes) ; <c>null</c> : les sous-opérations existantes sont conservées, et revalidées
    /// avec le nouveau montant et le nouveau type (une somme qui dépasserait le nouveau montant est refusée).
    /// </param>
    public OperationSaveResult UpdateOperation(long id, OperationInput input, DateOnly today, EnvelopeChoice? envelope = null, IReadOnlyList<SplitPart>? parts = null)
    {
        ArgumentNullException.ThrowIfNull(input);

        return _database.InTransaction((connection, transaction) =>
        {
            var current = OperationRows.ReadOperations(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return OperationSaveResult.Failed(OperationSaveStatus.NotFound);

            var context = OperationRows.ReadContext(connection, transaction, today);
            if (OperationLock.IsLockedByArchivedAccount(current, context.Accounts))
                return OperationSaveResult.Failed(OperationSaveStatus.AccountArchived);

            if (current.DeletedMark != DeletedAccountMark.None)
                return OperationSaveResult.Failed(OperationSaveStatus.CounterpartAccountDeleted);

            var validation = OperationValidator.Validate(input, context);
            if (!validation.IsValid)
                return OperationSaveResult.Invalid(validation.Errors);
            var valid = validation.Valid!;

            if (TypeChangeRule.Evaluate(current.Type, valid.Type, current.CategoryId is not null) == TypeChangeOutcome.Refused)
                return OperationSaveResult.Failed(OperationSaveStatus.TypeChangeRefused);

            var plan = PlanProject(connection, transaction, valid, envelope, today);
            if (plan.Error is { } projectError)
                return OperationSaveResult.Failed(projectError);

            var finalParts = parts ?? ReadSplits(connection, transaction, id);
            var splitErrors = SplitRules.Validate(valid.Type, valid.Amount, finalParts, ReadCategoryKinds(connection, transaction));
            if (splitErrors.Count > 0)
                return OperationSaveResult.Failed(OperationSaveStatus.SplitInvalid) with { SplitErrors = splitErrors };

            var updated = UpdateValid(connection, transaction, id, current, valid, today);
            ApplyEnvelope(connection, transaction, id, valid, envelope, plan.Refund, today);
            if (parts is not null)
                WriteSplits(connection, transaction, id, parts);
            return OperationSaveResult.Saved(updated);
        });
    }

    /// <summary>
    /// Modifie un virement conservé après la suppression de l'un de ses comptes (décision de la version 2.10) : seules la date, le montant,
    /// la description et la note changent ; les comptes et la mention « compte supprimé » restent tels quels. Refusée si l'opération n'est pas
    /// un tel virement, ou si son compte restant est archivé. La date de modification devient <paramref name="today"/>.
    /// </summary>
    public OperationSaveResult UpdateKeptTransfer(long id, KeptTransferInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);

        return _database.InTransaction((connection, transaction) =>
        {
            var current = OperationRows.ReadOperations(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return OperationSaveResult.Failed(OperationSaveStatus.NotFound);

            if (current.Type != OperationType.Transfer || current.DeletedMark == DeletedAccountMark.None)
                return OperationSaveResult.Failed(OperationSaveStatus.NotAKeptTransfer);

            if (OperationLock.IsLockedByArchivedAccount(current, OperationRows.ReadAccountStates(connection, transaction)))
                return OperationSaveResult.Failed(OperationSaveStatus.AccountArchived);

            var validation = KeptTransferValidator.Validate(input);
            if (!validation.IsValid)
                return OperationSaveResult.Invalid(validation.Errors);
            var valid = validation.Valid!;

            connection.Run(
                transaction,
                "UPDATE operations SET operation_date = $date, description = $description, amount_cents = $amount, note = $note, modified_on = $modified WHERE id = $id;",
                ("$date", AccountRows.FormatDate(valid.Date)),
                ("$description", valid.Description),
                ("$amount", valid.Amount.Cents),
                ("$note", valid.Note),
                ("$modified", AccountRows.FormatDate(today)),
                ("$id", id));

            return OperationSaveResult.Saved(current with
            {
                Date = valid.Date,
                Description = valid.Description!,
                Amount = valid.Amount,
                Note = valid.Note,
                ModifiedOn = today,
            });
        });
    }

    /// <summary>
    /// Calcule, sans rien écrire, ce qu'un ajustement ferait au compte : solde à la date, écart, solde réel après et nécessité d'une confirmation
    /// (§8.4, point 32). <paramref name="existingId"/> désigne l'ajustement modifié, ou <c>null</c> pour une création.
    /// </summary>
    public AdjustmentPreview PreviewAdjustment(long? existingId, AdjustmentRequest request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var connection = _database.OpenConnection();
        Operation? current = null;
        if (existingId is { } id)
        {
            current = OperationRows.ReadOperations(connection, null, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is not { Type: OperationType.Adjustment })
                return new AdjustmentPreview(AdjustmentPreviewStatus.NotFound, null);
        }

        if (OperationRows.ReadInitialBalance(connection, null, request.AccountId) is not { } initial)
            return new AdjustmentPreview(AdjustmentPreviewStatus.AccountMissing, null);

        var operations = OperationRows.ReadOperations(
            connection, null, "WHERE account_id = $id OR destination_account_id = $id OR id = $current",
            ("$id", request.AccountId), ("$current", current?.Id ?? 0L));
        try
        {
            return new AdjustmentPreview(AdjustmentPreviewStatus.Ready, AdjustmentPlanner.Plan(initial, operations, current, request, today));
        }
        catch (OverflowException)
        {
            return new AdjustmentPreview(AdjustmentPreviewStatus.Overflow, null);
        }
    }

    /// <summary>
    /// Crée un ajustement : l'écart est calculé dans la transaction, à partir des opérations du compte lues à cet instant, par
    /// <see cref="AdjustmentPlanner"/> (jamais passé par l'appelant). Les règles de <see cref="OperationValidator"/> s'appliquent ensuite.
    /// </summary>
    public OperationSaveResult CreateAdjustment(AdjustmentRequest request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _database.InTransaction((connection, transaction) =>
        {
            var prepared = PrepareAdjustment(connection, transaction, null, request, today);
            if (prepared.Failure is { } failure)
                return failure;

            var validation = OperationValidator.Validate(prepared.Input!, OperationRows.ReadContext(connection, transaction, today));
            if (!validation.IsValid)
                return OperationSaveResult.Invalid(validation.Errors);

            return OperationSaveResult.Saved(InsertValid(connection, transaction, validation.Valid!, today));
        });
    }

    /// <summary>
    /// Modifie un ajustement. L'écart est recalculé seulement si la date, le compte ou le solde constaté changent ; sinon le montant existant
    /// est conservé (point 32(e)). Refusée si l'ajustement concerne un compte archivé, ou si l'opération n'est pas un ajustement.
    /// </summary>
    public OperationSaveResult UpdateAdjustment(long id, AdjustmentRequest request, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(request);

        return _database.InTransaction((connection, transaction) =>
        {
            var current = OperationRows.ReadOperations(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return OperationSaveResult.Failed(OperationSaveStatus.NotFound);

            if (current.Type != OperationType.Adjustment)
                return OperationSaveResult.Failed(OperationSaveStatus.TypeChangeRefused);

            var context = OperationRows.ReadContext(connection, transaction, today);
            if (OperationLock.IsLockedByArchivedAccount(current, context.Accounts))
                return OperationSaveResult.Failed(OperationSaveStatus.AccountArchived);

            var prepared = PrepareAdjustment(connection, transaction, current, request, today);
            if (prepared.Failure is { } failure)
                return failure;

            var validation = OperationValidator.Validate(prepared.Input!, context);
            if (!validation.IsValid)
                return OperationSaveResult.Invalid(validation.Errors);

            return OperationSaveResult.Saved(UpdateValid(connection, transaction, id, current, validation.Valid!, today));
        });
    }

    private static (OperationInput? Input, OperationSaveResult? Failure) PrepareAdjustment(
        SqliteConnection connection, SqliteTransaction transaction, Operation? current, AdjustmentRequest request, DateOnly today)
    {
        if (OperationRows.ReadInitialBalance(connection, transaction, request.AccountId) is not { } initial)
            return (null, OperationSaveResult.Invalid([OperationError.AccountMissing]));

        var operations = OperationRows.ReadOperations(
            connection, transaction, "WHERE account_id = $id OR destination_account_id = $id OR id = $current",
            ("$id", request.AccountId), ("$current", current?.Id ?? 0L));

        AdjustmentPlan plan;
        try
        {
            plan = AdjustmentPlanner.Plan(initial, operations, current, request, today);
        }
        catch (OverflowException)
        {
            return (null, OperationSaveResult.Failed(OperationSaveStatus.BalanceOverflow));
        }

        var input = new OperationInput(
            OperationType.Adjustment, request.Date, request.Description, plan.Amount, request.AccountId, null, null,
            request.Note, request.ObservedBalance, request.Reason);
        return (input, null);
    }

    /// <summary>Supprime une opération, sauf si elle concerne un compte archivé.</summary>
    public OperationDeleteResult DeleteOperation(long id)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var current = OperationRows.ReadOperations(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return new OperationDeleteResult(OperationDeleteStatus.NotFound);

            if (OperationLock.IsLockedByArchivedAccount(current, OperationRows.ReadAccountStates(connection, transaction)))
                return new OperationDeleteResult(OperationDeleteStatus.AccountArchived);

            // Le virement qui reprenait cette dépense sur le compte d'un projet n'a plus de raison d'être : il est supprimé avec elle.
            connection.Run(transaction, "DELETE FROM operations WHERE id IN (SELECT transfer_id FROM project_refunds WHERE expense_id = $id);", ("$id", id));
            connection.Run(transaction, "DELETE FROM operations WHERE id = $id;", ("$id", id));
            return new OperationDeleteResult(OperationDeleteStatus.Deleted);
        });
    }

    /// <summary>Les sous-opérations de toutes les opérations qui en ont, dans l'ordre de saisie (§10).</summary>
    public IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> GetSplits()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.Command(null, "SELECT operation_id, name, category_id, amount_cents FROM operation_splits ORDER BY operation_id, position;");
        using var reader = command.ExecuteReader();
        var map = new Dictionary<long, List<SplitPart>>();
        while (reader.Read())
        {
            var operationId = reader.GetInt64(0);
            if (!map.TryGetValue(operationId, out var list))
                map[operationId] = list = [];
            list.Add(new SplitPart(reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetInt64(2), Money.FromCents(reader.GetInt64(3))));
        }

        return map.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<SplitPart>)pair.Value);
    }

    /// <summary>Les sous-opérations d'une opération (vide s'il n'y en a pas).</summary>
    public IReadOnlyList<SplitPart> GetSplitsOf(long operationId)
    {
        using var connection = _database.OpenConnection();
        return ReadSplits(connection, null, operationId);
    }

    private static List<SplitPart> ReadSplits(SqliteConnection connection, SqliteTransaction? transaction, long operationId)
    {
        using var command = connection.Command(
            transaction, "SELECT name, category_id, amount_cents FROM operation_splits WHERE operation_id = $id ORDER BY position;", ("$id", operationId));
        using var reader = command.ExecuteReader();
        var list = new List<SplitPart>();
        while (reader.Read())
            list.Add(new SplitPart(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetInt64(1), Money.FromCents(reader.GetInt64(2))));
        return list;
    }

    private static Dictionary<long, Core.Categories.CategoryKind> ReadCategoryKinds(SqliteConnection connection, SqliteTransaction transaction) =>
        OperationRows.ReadContext(connection, transaction, DateOnly.MinValue).Categories.ToDictionary(pair => pair.Key, pair => pair.Value);

    private static void WriteSplits(SqliteConnection connection, SqliteTransaction transaction, long operationId, IReadOnlyList<SplitPart> parts)
    {
        connection.Run(transaction, "DELETE FROM operation_splits WHERE operation_id = $id;", ("$id", operationId));
        for (var position = 0; position < parts.Count; position++)
        {
            var part = parts[position];
            connection.Run(
                transaction,
                "INSERT INTO operation_splits (operation_id, position, name, category_id, amount_cents) VALUES ($operation, $position, $name, $category, $amount);",
                ("$operation", operationId), ("$position", (long)position), ("$name", SplitRules.NormalizeName(part.Name)),
                ("$category", part.CategoryId), ("$amount", part.Amount.Cents));
        }
    }

    /// <summary>L'enveloppe d'une opération, ou <c>null</c>.</summary>
    public long? GetEnvelopeOf(long operationId)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.Command(null, "SELECT envelope_id FROM operation_envelopes WHERE operation_id = $id;", ("$id", operationId));
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Vrai si la dépense est reprise sur le compte de son projet par un virement lié.</summary>
    public bool HasProjectRefund(long expenseId)
    {
        using var connection = _database.OpenConnection();
        return connection.Exists(null, "SELECT 1 FROM project_refunds WHERE expense_id = $id;", ("$id", expenseId));
    }

    /// <summary>Le projet pour lequel ce virement met de l'argent de côté, ou <c>null</c>.</summary>
    public long? GetSavedProjectOf(long transferId)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.Command(null, "SELECT envelope_id FROM envelope_movements WHERE operation_id = $id;", ("$id", transferId));
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private sealed record ProjectPlan(OperationSaveStatus? Error, OperationInput? Refund);

    /// <summary>
    /// Vérifie le choix de projet avant toute écriture : le projet existe ; un virement ne met de côté que pour un projet du compte qui reçoit
    /// l'argent ; le virement de reprise d'une dépense est valide (sinon rien n'est écrit).
    /// </summary>
    private static ProjectPlan PlanProject(SqliteConnection connection, SqliteTransaction transaction, OperationInput valid, EnvelopeChoice? choice, DateOnly today)
    {
        if (choice?.EnvelopeId is not { } projectId || valid.Type is not (OperationType.Expense or OperationType.Transfer))
            return new ProjectPlan(null, null);

        string? name = null;
        long? projectAccount = null;
        using (var command = connection.Command(transaction, "SELECT name, account_id FROM envelopes WHERE id = $id;", ("$id", projectId)))
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read())
            {
                name = reader.GetString(0);
                projectAccount = reader.IsDBNull(1) ? null : reader.GetInt64(1);
            }
        }

        if (name is null)
            return new ProjectPlan(OperationSaveStatus.EnvelopeMissing, null);

        if (valid.Type == OperationType.Transfer)
        {
            return projectAccount is { } account && account == valid.DestinationAccountId
                ? new ProjectPlan(null, null)
                : new ProjectPlan(OperationSaveStatus.ProjectNotOnDestination, null);
        }

        if (!choice.TakeFromProject || projectAccount is not { } source || source == valid.AccountId)
            return new ProjectPlan(null, null);

        var refund = new OperationInput(OperationType.Transfer, valid.Date, BudgetApp.Core.Envelopes.ProjectRules.RefundDescription(name), valid.Amount, source, valid.AccountId,
            null, null, null, null);
        var validation = OperationValidator.Validate(refund, OperationRows.ReadContext(connection, transaction, today));
        return validation.IsValid ? new ProjectPlan(null, validation.Valid) : new ProjectPlan(OperationSaveStatus.ProjectRefundRefused, null);
    }

    /// <summary>Enregistre les liens de l'opération avec un projet, dans la transaction de l'opération (voir <see cref="EnvelopeChoice"/>).</summary>
    private static void ApplyEnvelope(
        SqliteConnection connection, SqliteTransaction transaction, long operationId, OperationInput valid, EnvelopeChoice? envelope, OperationInput? refund,
        DateOnly today)
    {
        if (valid.Type != OperationType.Expense)
        {
            connection.Run(transaction, "DELETE FROM operation_envelopes WHERE operation_id = $id;", ("$id", operationId));
            DeleteRefund(connection, transaction, operationId);
        }

        if (valid.Type != OperationType.Transfer)
            connection.Run(transaction, "DELETE FROM envelope_movements WHERE operation_id = $id;", ("$id", operationId));

        if (valid.Type == OperationType.Transfer)
        {
            ApplySaving(connection, transaction, operationId, valid, envelope);
            return;
        }

        if (valid.Type != OperationType.Expense || envelope is null)
            return;

        connection.Run(transaction, "DELETE FROM operation_envelopes WHERE operation_id = $id;", ("$id", operationId));
        if (envelope.EnvelopeId is { } envelopeId)
        {
            connection.Run(
                transaction,
                "INSERT INTO operation_envelopes (operation_id, envelope_id) VALUES ($operation, $envelope);",
                ("$operation", operationId), ("$envelope", envelopeId));
        }

        var existing = ReadRefundOf(connection, transaction, operationId);
        if (refund is null)
        {
            DeleteRefund(connection, transaction, operationId);
            return;
        }

        var current = existing is { } transferId
            ? OperationRows.ReadOperations(connection, transaction, "WHERE id = $id", ("$id", transferId)).FirstOrDefault()
            : null;
        if (current is not null && current.DeletedMark == DeletedAccountMark.None)
        {
            UpdateValid(connection, transaction, current.Id, current, refund, today);
            return;
        }

        DeleteRefund(connection, transaction, operationId);
        var created = InsertValid(connection, transaction, refund, today);
        connection.Run(transaction, "INSERT INTO project_refunds (expense_id, transfer_id) VALUES ($expense, $transfer);",
            ("$expense", operationId), ("$transfer", created.Id));
    }

    /// <summary>
    /// Mise de côté liée à un virement : créée, déplacée vers un autre projet, retirée, ou mise à jour (date et montant suivent le virement).
    /// </summary>
    private static void ApplySaving(SqliteConnection connection, SqliteTransaction transaction, long operationId, OperationInput valid, EnvelopeChoice? envelope)
    {
        if (envelope is not null)
        {
            connection.Run(transaction, "DELETE FROM envelope_movements WHERE operation_id = $id;", ("$id", operationId));
            if (envelope.EnvelopeId is { } projectId)
            {
                connection.Run(
                    transaction,
                    """
                    INSERT INTO envelope_movements (envelope_id, movement_date, kind, amount_cents, note, operation_id)
                    VALUES ($envelope, $date, 0, $amount, NULL, $operation);
                    """,
                    ("$envelope", projectId), ("$date", AccountRows.FormatDate(valid.Date)), ("$amount", valid.Amount.Cents), ("$operation", operationId));
            }

            return;
        }

        connection.Run(
            transaction,
            "UPDATE envelope_movements SET movement_date = $date, amount_cents = $amount WHERE operation_id = $id;",
            ("$date", AccountRows.FormatDate(valid.Date)), ("$amount", valid.Amount.Cents), ("$id", operationId));
    }

    private static long? ReadRefundOf(SqliteConnection connection, SqliteTransaction transaction, long expenseId)
    {
        using var command = connection.Command(transaction, "SELECT transfer_id FROM project_refunds WHERE expense_id = $id;", ("$id", expenseId));
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void DeleteRefund(SqliteConnection connection, SqliteTransaction transaction, long expenseId)
    {
        if (ReadRefundOf(connection, transaction, expenseId) is { } transferId)
            connection.Run(transaction, "DELETE FROM operations WHERE id = $id;", ("$id", transferId));
    }

    internal static Operation InsertValid(SqliteConnection connection, SqliteTransaction transaction, OperationInput valid, DateOnly today)
    {
        connection.Run(
            transaction,
            """
            INSERT INTO operations (type, operation_date, description, amount_cents, account_id, destination_account_id, deleted_mark, category_id, note, observed_balance_cents, reason, created_on, modified_on)
            VALUES ($type, $date, $description, $amount, $account, $destination, 0, $category, $note, $observed, $reason, $created, $modified);
            """,
            ("$type", (long)valid.Type),
            ("$date", AccountRows.FormatDate(valid.Date)),
            ("$description", valid.Description),
            ("$amount", valid.Amount.Cents),
            ("$account", valid.AccountId),
            ("$destination", valid.DestinationAccountId),
            ("$category", valid.CategoryId),
            ("$note", valid.Note),
            ("$observed", valid.ObservedBalance?.Cents),
            ("$reason", valid.Reason),
            ("$created", AccountRows.FormatDate(today)),
            ("$modified", AccountRows.FormatDate(today)));

        return new Operation(
            connection.LastInsertedId(transaction),
            valid.Type,
            valid.Date,
            valid.Description!,
            valid.Amount,
            valid.AccountId,
            valid.DestinationAccountId,
            DeletedAccountMark.None,
            valid.CategoryId,
            valid.Note,
            valid.ObservedBalance,
            valid.Reason,
            today,
            today);
    }

    private static Operation UpdateValid(SqliteConnection connection, SqliteTransaction transaction, long id, Operation current, OperationInput valid, DateOnly today)
    {
        connection.Run(
            transaction,
            """
            UPDATE operations
            SET type = $type, operation_date = $date, description = $description, amount_cents = $amount,
                account_id = $account, destination_account_id = $destination, category_id = $category, note = $note,
                observed_balance_cents = $observed, reason = $reason, modified_on = $modified
            WHERE id = $id;
            """,
            ("$type", (long)valid.Type),
            ("$date", AccountRows.FormatDate(valid.Date)),
            ("$description", valid.Description),
            ("$amount", valid.Amount.Cents),
            ("$account", valid.AccountId),
            ("$destination", valid.DestinationAccountId),
            ("$category", valid.CategoryId),
            ("$note", valid.Note),
            ("$observed", valid.ObservedBalance?.Cents),
            ("$reason", valid.Reason),
            ("$modified", AccountRows.FormatDate(today)),
            ("$id", id));

        return current with
        {
            Type = valid.Type,
            Date = valid.Date,
            Description = valid.Description!,
            Amount = valid.Amount,
            AccountId = valid.AccountId,
            DestinationAccountId = valid.DestinationAccountId,
            CategoryId = valid.CategoryId,
            Note = valid.Note,
            ObservedBalance = valid.ObservedBalance,
            Reason = valid.Reason,
            ModifiedOn = today,
        };
    }
}
