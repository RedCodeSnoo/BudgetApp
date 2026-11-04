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

    /// <summary>Vrai si au moins une opération (effective ou prévue) utilise cette catégorie : son type n'est alors plus modifiable.</summary>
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
    public OperationSaveResult CreateOperation(OperationInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);

        return _database.InTransaction((connection, transaction) =>
        {
            var validation = OperationValidator.Validate(input, OperationRows.ReadContext(connection, transaction, today));
            if (!validation.IsValid)
                return OperationSaveResult.Invalid(validation.Errors);
            var valid = validation.Valid!;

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

            return OperationSaveResult.Saved(new Operation(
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
                today));
        });
    }

    /// <summary>
    /// Modifie une opération : tous ses champs sauf l'identifiant et la date de création ; la date de modification devient <paramref name="today"/>.
    /// Refusée si l'opération concerne un compte archivé, si son virement a perdu l'un de ses comptes (voir <see cref="UpdateKeptTransfer"/>),
    /// ou si le changement de type est interdit.
    /// </summary>
    public OperationSaveResult UpdateOperation(long id, OperationInput input, DateOnly today)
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

            return OperationSaveResult.Saved(current with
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
            });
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

            connection.Run(transaction, "DELETE FROM operations WHERE id = $id;", ("$id", id));
            return new OperationDeleteResult(OperationDeleteStatus.Deleted);
        });
    }
}
