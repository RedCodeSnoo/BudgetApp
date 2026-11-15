using System.Globalization;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Accounts;

// Conversion entre les lignes SQLite et les types de Core : montants en centimes (INTEGER),
// dates en texte ISO yyyy-MM-dd, état archivé en 0 ou 1.
internal static class AccountRows
{
    public const string DateFormat = "yyyy-MM-dd";

    public const string AccountColumns =
        "id, name, type_id, initial_balance_cents, created_on, is_archived, color_key, icon_key, overdraft_limit_cents";

    public static string FormatDate(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    public static List<AccountType> ReadTypes(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.Command(transaction, "SELECT id, name, is_savings FROM account_types;");
        using var reader = command.ExecuteReader();

        var types = new List<AccountType>();
        while (reader.Read())
            types.Add(new AccountType(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2) == 1));

        return types;
    }

    public static List<Account> ReadAccounts(SqliteConnection connection, SqliteTransaction? transaction, string where = "", params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Command(transaction, $"SELECT {AccountColumns} FROM accounts {where};", parameters);
        using var reader = command.ExecuteReader();

        var accounts = new List<Account>();
        while (reader.Read())
            accounts.Add(ReadAccount(reader));

        return accounts;
    }

    private static Account ReadAccount(SqliteDataReader reader)
    {
        return new Account(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetInt64(2),
            Money.FromCents(reader.GetInt64(3)),
            DateOnly.ParseExact(reader.GetString(4), DateFormat, CultureInfo.InvariantCulture),
            reader.GetInt64(5) == 0 ? AccountState.Active : AccountState.Archived,
            reader.GetString(6),
            reader.IsDBNull(7) ? null : reader.GetString(7),
            reader.IsDBNull(8) ? null : Money.FromCents(reader.GetInt64(8)));
    }
}
