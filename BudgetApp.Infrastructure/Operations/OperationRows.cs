using System.Globalization;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Accounts;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Operations;

// Conversion entre les lignes SQLite et les types de Core : type en 0 à 3, montants et solde constaté en centimes (INTEGER),
// dates en texte ISO yyyy-MM-dd, comptes et catégorie facultatifs, mention « compte supprimé » en 0 à 2.
internal static class OperationRows
{
    public const string Columns =
        "id, type, operation_date, description, amount_cents, account_id, destination_account_id, deleted_mark, category_id, note, observed_balance_cents, reason, created_on, modified_on";

    public static List<Operation> ReadOperations(SqliteConnection connection, SqliteTransaction? transaction, string where = "", params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Command(transaction, $"SELECT {Columns} FROM operations {where};", parameters);
        using var reader = command.ExecuteReader();

        var operations = new List<Operation>();
        while (reader.Read())
            operations.Add(ReadOperation(reader));

        return operations;
    }

    /// <summary>Ce que la validation d'une opération doit connaître : la date du jour, l'état des comptes et le type des catégories, lus dans la même transaction.</summary>
    public static OperationContext ReadContext(SqliteConnection connection, SqliteTransaction transaction, DateOnly today)
    {
        var accounts = ReadAccountStates(connection, transaction);

        var categories = new Dictionary<long, CategoryKind>();
        using (var command = connection.Command(transaction, "SELECT id, kind FROM categories;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
                categories[reader.GetInt64(0)] = reader.GetInt64(1) == 0 ? CategoryKind.Expense : CategoryKind.Income;
        }

        return new OperationContext(today, accounts, categories);
    }

    /// <summary>Le solde initial d'un compte, ou <c>null</c> si le compte n'existe pas.</summary>
    public static Money? ReadInitialBalance(SqliteConnection connection, SqliteTransaction? transaction, long accountId)
    {
        using var command = connection.Command(transaction, "SELECT initial_balance_cents FROM accounts WHERE id = $id;", ("$id", accountId));
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Money.FromCents(Convert.ToInt64(value, CultureInfo.InvariantCulture));
    }

    public static Dictionary<long, AccountState> ReadAccountStates(SqliteConnection connection, SqliteTransaction transaction)
    {
        var accounts = new Dictionary<long, AccountState>();
        using var command = connection.Command(transaction, "SELECT id, is_archived FROM accounts;");
        using var reader = command.ExecuteReader();
        while (reader.Read())
            accounts[reader.GetInt64(0)] = reader.GetInt64(1) == 0 ? AccountState.Active : AccountState.Archived;

        return accounts;
    }

    /// <summary>Indique si une opération (effective ou prévue, de tout type) a le compte pour compte concerné ou pour destinataire : même définition que <see cref="OperationUsage"/>.</summary>
    public static bool AccountHasOperations(SqliteConnection connection, SqliteTransaction? transaction, long accountId) =>
        connection.Exists(
            transaction,
            "SELECT 1 FROM operations WHERE account_id = $id OR destination_account_id = $id LIMIT 1;",
            ("$id", accountId));

    public static bool CategoryIsUsed(SqliteConnection connection, SqliteTransaction? transaction, long categoryId) =>
        connection.Exists(
            transaction,
            "SELECT 1 FROM operations WHERE category_id = $id UNION ALL SELECT 1 FROM series WHERE category_id = $id UNION ALL SELECT 1 FROM operation_splits WHERE category_id = $id LIMIT 1;",
            ("$id", categoryId));

    private static Operation ReadOperation(SqliteDataReader reader)
    {
        return new Operation(
            reader.GetInt64(0),
            (OperationType)reader.GetInt64(1),
            ParseDate(reader.GetString(2)),
            reader.GetString(3),
            Money.FromCents(reader.GetInt64(4)),
            reader.IsDBNull(5) ? null : reader.GetInt64(5),
            reader.IsDBNull(6) ? null : reader.GetInt64(6),
            (DeletedAccountMark)reader.GetInt64(7),
            reader.IsDBNull(8) ? null : reader.GetInt64(8),
            reader.IsDBNull(9) ? null : reader.GetString(9),
            reader.IsDBNull(10) ? null : Money.FromCents(reader.GetInt64(10)),
            reader.IsDBNull(11) ? null : reader.GetString(11),
            ParseDate(reader.GetString(12)),
            ParseDate(reader.GetString(13)));
    }

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, AccountRows.DateFormat, CultureInfo.InvariantCulture);
}
