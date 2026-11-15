using BudgetApp.Core.Accounts;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Accounts;

/// <summary>
/// Lecture et écriture des comptes et des types de comptes dans la base SQLite (cahier des charges §7 à §7.4).
/// Chaque écriture s'exécute dans une transaction qui prend le verrou d'écriture dès le début : les vérifications
/// (nom déjà pris, type existant…) et l'écriture qui suit ne peuvent pas être séparées par une autre modification.
/// Les règles de saisie viennent de <c>Core</c> ; les refus attendus sont des valeurs de retour, seules les pannes
/// (disque, verrou) lèvent des exceptions. Le nom est enregistré normalisé, avec sa clé d'unicité.
/// Aucune opération ni aucun virement n'existe encore : la suppression d'un compte ne porte que sur le compte lui-même.
/// </summary>
public sealed class AccountRepository
{
    private readonly SqliteDatabase _database;

    public AccountRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    // ------------------------------------------------------------------ Types de comptes

    /// <summary>Tous les types, dans l'ordre d'affichage (clé de tri, départage, identifiant).</summary>
    public IReadOnlyList<AccountType> GetTypes()
    {
        using var connection = _database.OpenConnection();
        return AccountRows.ReadTypes(connection, null).OrderBy(type => type, AccountTypeOrdering.Instance).ToList();
    }

    /// <summary>Crée un type ; <paramref name="isSavings"/> en fait un type d'épargne (§7.1, décision D12.1).</summary>
    public TypeSaveResult CreateType(string? name, bool isSavings = false)
    {
        var validation = NameRules.Validate(name);
        if (!validation.IsValid)
            return new TypeSaveResult(TypeSaveStatus.InvalidName, null, validation.Error);

        return _database.InTransaction((connection, transaction) =>
        {
            if (NameKeyTaken(connection, transaction, "account_types", validation.Name, excludingId: null))
                return new TypeSaveResult(TypeSaveStatus.DuplicateName, null, NameError.None);

            var type = InsertType(connection, transaction, validation.Name, isSavings);
            return new TypeSaveResult(TypeSaveStatus.Saved, type, NameError.None);
        });
    }

    /// <summary>
    /// Renomme un type : les comptes qui l'utilisent y sont rattachés par identifiant, ils prennent donc le nouveau nom. <paramref name="isSavings"/>,
    /// s'il est fourni, change aussi le caractère « épargne » du type (et donc de tous ses comptes), dans la même transaction.
    /// </summary>
    public TypeSaveResult RenameType(long id, string? name, bool? isSavings = null)
    {
        var validation = NameRules.Validate(name);
        if (!validation.IsValid)
            return new TypeSaveResult(TypeSaveStatus.InvalidName, null, validation.Error);

        return _database.InTransaction((connection, transaction) =>
        {
            if (!TypeExists(connection, transaction, id))
                return new TypeSaveResult(TypeSaveStatus.NotFound, null, NameError.None);

            if (NameKeyTaken(connection, transaction, "account_types", validation.Name, excludingId: id))
                return new TypeSaveResult(TypeSaveStatus.DuplicateName, null, NameError.None);

            connection.Run(
                transaction,
                "UPDATE account_types SET name = $name, name_key = $key, is_savings = coalesce($savings, is_savings) WHERE id = $id;",
                ("$name", validation.Name),
                ("$key", NameRules.ComparisonKey(validation.Name)),
                ("$savings", isSavings is { } flag ? (flag ? 1L : 0L) : null),
                ("$id", id));

            var saved = AccountRows.ReadTypes(connection, transaction).Single(type => type.Id == id);
            return new TypeSaveResult(TypeSaveStatus.Saved, saved, NameError.None);
        });
    }

    /// <summary>
    /// Supprime un type inutilisé. Un type utilisé par un compte, actif ou archivé, n'est jamais supprimé :
    /// les comptes concernés sont renvoyés pour être présentés à l'utilisateur.
    /// </summary>
    public TypeDeleteResult DeleteType(long id)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            if (!TypeExists(connection, transaction, id))
                return new TypeDeleteResult(TypeDeleteStatus.NotFound, []);

            var blocking = AccountRows.ReadAccounts(connection, transaction, "WHERE type_id = $id", ("$id", id))
                .OrderBy(account => account, AccountOrdering.Instance)
                .ToList();
            if (blocking.Count > 0)
                return new TypeDeleteResult(TypeDeleteStatus.InUse, blocking);

            connection.Run(transaction, "DELETE FROM account_types WHERE id = $id;", ("$id", id));
            return new TypeDeleteResult(TypeDeleteStatus.Deleted, []);
        });
    }

    // ------------------------------------------------------------------ Comptes

    /// <summary>Tous les comptes, dans l'ordre d'affichage : actifs avant archivés, puis clé de tri, départage, identifiant.</summary>
    public IReadOnlyList<Account> GetAccounts()
    {
        using var connection = _database.OpenConnection();
        return AccountRows.ReadAccounts(connection, null).OrderBy(account => account, AccountOrdering.Instance).ToList();
    }

    public Account? GetAccount(long id)
    {
        using var connection = _database.OpenConnection();
        return AccountRows.ReadAccounts(connection, null, "WHERE id = $id", ("$id", id)).FirstOrDefault();
    }

    /// <summary>Crée un compte actif avec un type existant. La date de création est fournie par l'appelant.</summary>
    public AccountSaveResult CreateAccount(AccountInput input, long typeId, DateOnly createdOn)
    {
        var validation = AccountValidator.Validate(input);
        if (!validation.IsValid)
            return AccountSaveResult.Invalid(validation.Errors);
        var valid = validation.Valid!;

        return _database.InTransaction((connection, transaction) =>
        {
            if (!TypeExists(connection, transaction, typeId))
                return AccountSaveResult.Failed(AccountSaveStatus.TypeNotFound);

            if (NameKeyTaken(connection, transaction, "accounts", valid.Name!, excludingId: null))
                return AccountSaveResult.Failed(AccountSaveStatus.DuplicateName);

            return AccountSaveResult.Saved(InsertAccount(connection, transaction, valid, typeId, createdOn));
        });
    }

    /// <summary>
    /// Crée un nouveau type et un compte actif qui l'utilise, dans la même transaction : si l'un des deux est refusé
    /// ou échoue, ni le type ni le compte ne sont enregistrés (le formulaire annulé ne laisse aucun type).
    /// </summary>
    public AccountSaveResult CreateAccountWithNewType(AccountInput input, string? newTypeName, DateOnly createdOn)
    {
        var validation = AccountValidator.Validate(input);
        if (!validation.IsValid)
            return AccountSaveResult.Invalid(validation.Errors);
        var valid = validation.Valid!;

        var typeValidation = NameRules.Validate(newTypeName);
        if (!typeValidation.IsValid)
            return AccountSaveResult.NewTypeInvalid(typeValidation.Error);

        return _database.InTransaction((connection, transaction) =>
        {
            if (NameKeyTaken(connection, transaction, "accounts", valid.Name!, excludingId: null))
                return AccountSaveResult.Failed(AccountSaveStatus.DuplicateName);

            if (NameKeyTaken(connection, transaction, "account_types", typeValidation.Name, excludingId: null))
                return AccountSaveResult.Failed(AccountSaveStatus.NewTypeDuplicateName);

            var type = InsertType(connection, transaction, typeValidation.Name);
            return AccountSaveResult.Saved(InsertAccount(connection, transaction, valid, type.Id, createdOn));
        });
    }

    /// <summary>
    /// Modifie le nom, le type, la couleur, l'icône, la limite de découvert et le solde initial d'un compte (actif ou archivé).
    /// L'état et la date de création ne changent pas. Le solde initial d'un compte archivé ne peut pas être modifié.
    /// </summary>
    public AccountSaveResult UpdateAccount(long id, AccountInput input, long typeId)
    {
        var validation = AccountValidator.Validate(input);
        if (!validation.IsValid)
            return AccountSaveResult.Invalid(validation.Errors);
        var valid = validation.Valid!;

        return _database.InTransaction((connection, transaction) =>
        {
            var current = AccountRows.ReadAccounts(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return AccountSaveResult.Failed(AccountSaveStatus.AccountNotFound);

            // Le solde initial n'est modifiable que tant que le compte est actif et qu'aucune opération ne le concerne (§7, point 32(f) du §28) ;
            // la vérification est faite dans cette même transaction.
            if (valid.InitialBalance != current.InitialBalance
                && !InitialBalanceRule.CanEdit(current.State, OperationRows.AccountHasOperations(connection, transaction, id)))
                return AccountSaveResult.Failed(AccountSaveStatus.InitialBalanceLocked);

            if (!TypeExists(connection, transaction, typeId))
                return AccountSaveResult.Failed(AccountSaveStatus.TypeNotFound);

            if (NameKeyTaken(connection, transaction, "accounts", valid.Name!, excludingId: id))
                return AccountSaveResult.Failed(AccountSaveStatus.DuplicateName);

            connection.Run(
                transaction,
                """
                UPDATE accounts
                SET name = $name, name_key = $key, type_id = $typeId, initial_balance_cents = $initial,
                    color_key = $color, icon_key = $icon, overdraft_limit_cents = $limit
                WHERE id = $id;
                """,
                ("$name", valid.Name),
                ("$key", NameRules.ComparisonKey(valid.Name!)),
                ("$typeId", typeId),
                ("$initial", valid.InitialBalance.Cents),
                ("$color", valid.ColorKey),
                ("$icon", valid.IconKey),
                ("$limit", valid.OverdraftLimit?.Cents),
                ("$id", id));

            var updated = current with
            {
                Name = valid.Name!,
                TypeId = typeId,
                InitialBalance = valid.InitialBalance,
                ColorKey = valid.ColorKey!,
                IconKey = valid.IconKey,
                OverdraftLimit = valid.OverdraftLimit,
            };
            return AccountSaveResult.Saved(updated);
        });
    }

    /// <summary>Archive un compte (il reste en base avec son historique).</summary>
    public AccountChange Archive(long id) => SetArchived(id, archived: true);

    /// <summary>Réactive un compte archivé, quel que soit son solde.</summary>
    public AccountChange Reactivate(long id) => SetArchived(id, archived: false);

    /// <summary>
    /// Supprime définitivement un compte, actif ou archivé. Renvoie <c>false</c> si le compte n'existe pas.
    /// Dans la même transaction, la règle de <see cref="AccountDeletionRule"/> est appliquée à chaque opération du compte : les dépenses, revenus et
    /// ajustements du compte sont supprimés ; un virement est conservé sur l'autre compte, avec la mention « compte supprimé » et sans le nom de l'ancien compte
    /// (§7.4, point 30 du §28, version 2.9) ; un virement qui ne relie plus aucun compte disparaît. Tout est écrit ou rien.
    /// </summary>
    public bool DeleteAccount(long id)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var operations = OperationRows.ReadOperations(
                connection,
                transaction,
                "WHERE account_id = $id OR destination_account_id = $id",
                ("$id", id));

            foreach (var operation in operations)
            {
                var after = AccountDeletionRule.Apply(operation, id);
                if (after is null)
                {
                    connection.Run(transaction, "DELETE FROM operations WHERE id = $operationId;", ("$operationId", operation.Id));
                }
                else
                {
                    connection.Run(
                        transaction,
                        "UPDATE operations SET account_id = $account, destination_account_id = $destination, deleted_mark = $mark WHERE id = $operationId;",
                        ("$account", after.AccountId),
                        ("$destination", after.DestinationAccountId),
                        ("$mark", (long)after.DeletedMark),
                        ("$operationId", operation.Id));
                }
            }

            return connection.Run(transaction, "DELETE FROM accounts WHERE id = $id;", ("$id", id)) > 0;
        });
    }

    // ------------------------------------------------------------------ Aides

    private AccountChange SetArchived(long id, bool archived)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var current = AccountRows.ReadAccounts(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return AccountChange.NotFound;

            if ((current.State == AccountState.Archived) == archived)
                return AccountChange.Unchanged;

            connection.Run(
                transaction,
                "UPDATE accounts SET is_archived = $archived WHERE id = $id;",
                ("$archived", archived ? 1 : 0),
                ("$id", id));
            return AccountChange.Changed;
        });
    }

    // Le nom de table vient toujours d'une constante de ce fichier, jamais d'une saisie.
    private static bool NameKeyTaken(SqliteConnection connection, SqliteTransaction transaction, string table, string name, long? excludingId) =>
        connection.Exists(
            transaction,
            $"SELECT 1 FROM {table} WHERE name_key = $key AND id <> $id;",
            ("$key", NameRules.ComparisonKey(name)),
            ("$id", excludingId ?? -1L));

    private static bool TypeExists(SqliteConnection connection, SqliteTransaction transaction, long id) =>
        connection.Exists(transaction, "SELECT 1 FROM account_types WHERE id = $id;", ("$id", id));

    private static AccountType InsertType(SqliteConnection connection, SqliteTransaction transaction, string name, bool isSavings = false)
    {
        connection.Run(
            transaction,
            "INSERT INTO account_types (name, name_key, is_savings) VALUES ($name, $key, $savings);",
            ("$name", name),
            ("$key", NameRules.ComparisonKey(name)),
            ("$savings", isSavings ? 1L : 0L));

        return new AccountType(connection.LastInsertedId(transaction), name, isSavings);
    }

    private static Account InsertAccount(SqliteConnection connection, SqliteTransaction transaction, AccountInput input, long typeId, DateOnly createdOn)
    {
        connection.Run(
            transaction,
            """
            INSERT INTO accounts (name, name_key, type_id, initial_balance_cents, created_on, is_archived, color_key, icon_key, overdraft_limit_cents)
            VALUES ($name, $key, $typeId, $initial, $createdOn, 0, $color, $icon, $limit);
            """,
            ("$name", input.Name),
            ("$key", NameRules.ComparisonKey(input.Name!)),
            ("$typeId", typeId),
            ("$initial", input.InitialBalance.Cents),
            ("$createdOn", AccountRows.FormatDate(createdOn)),
            ("$color", input.ColorKey),
            ("$icon", input.IconKey),
            ("$limit", input.OverdraftLimit?.Cents));

        return new Account(
            connection.LastInsertedId(transaction),
            input.Name!,
            typeId,
            input.InitialBalance,
            createdOn,
            AccountState.Active,
            input.ColorKey!,
            input.IconKey,
            input.OverdraftLimit);
    }
}
