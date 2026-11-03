using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Accounts;

// Petites aides pour écrire des commandes SQL paramétrées : jamais de valeur collée dans le texte SQL.
internal static class SqlExtensions
{
    public static SqliteCommand Command(
        this SqliteConnection connection,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;

        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);

        return command;
    }

    /// <summary>Exécute une commande d'écriture et renvoie le nombre de lignes touchées.</summary>
    public static int Run(this SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Command(transaction, sql, parameters);
        return command.ExecuteNonQuery();
    }

    /// <summary>Indique si la requête renvoie au moins une ligne.</summary>
    public static bool Exists(this SqliteConnection connection, SqliteTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Command(transaction, sql, parameters);
        using var reader = command.ExecuteReader();
        return reader.Read();
    }

    /// <summary>Identifiant de la dernière ligne insérée sur cette connexion.</summary>
    public static long LastInsertedId(this SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.Command(transaction, "SELECT last_insert_rowid();");
        return (long)command.ExecuteScalar()!;
    }
}
