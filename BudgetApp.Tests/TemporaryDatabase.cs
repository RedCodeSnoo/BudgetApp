using System.Globalization;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Base de données temporaire d'un test : un dossier unique sous le dossier temporaire de Windows,
// supprimé à la fin du test. Aucun test n'ouvre jamais une base dans %LOCALAPPDATA%\BudgetApp.
// Le dossier n'est créé que lorsqu'une connexion est ouverte (voir SqliteDatabase.OpenConnection).
internal sealed class TemporaryDatabase : IDisposable
{
    public const string DirectoryPrefix = "BudgetAppTests-";

    public TemporaryDatabase()
    {
        Directory = Path.Combine(Path.GetTempPath(), DirectoryPrefix + Guid.NewGuid().ToString("N"));
        Location = new DataLocation(Directory);
        Database = new SqliteDatabase(Location);
    }

    public string Directory { get; }

    public DataLocation Location { get; }

    public SqliteDatabase Database { get; }

    // Les connexions doivent déjà être fermées par le test (using). ClearAllPools est une simple précaution :
    // la base n'utilise pas de pool. Aucune attente ni nouvelle tentative : si le dossier ne peut pas être supprimé,
    // l'exception fait échouer le test.
    public void Dispose()
    {
        EnsureSafeToDelete(Directory);

        SqliteConnection.ClearAllPools();

        if (System.IO.Directory.Exists(Directory))
            System.IO.Directory.Delete(Directory, recursive: true);
    }

    private static void EnsureSafeToDelete(string directory)
    {
        var fullPath = Path.GetFullPath(directory);
        var parent = Path.GetDirectoryName(fullPath);
        var temporaryRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));

        var isDirectChildOfTemporaryRoot = parent is not null
            && string.Equals(Path.TrimEndingDirectorySeparator(parent), temporaryRoot, StringComparison.OrdinalIgnoreCase);
        var hasExpectedPrefix = Path.GetFileName(fullPath).StartsWith(DirectoryPrefix, StringComparison.Ordinal);

        var realRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(DataLocation.Default.RootDirectory));
        var isUnderRealRoot = string.Equals(fullPath, realRoot, StringComparison.OrdinalIgnoreCase)
            || fullPath.StartsWith(realRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        if (!isDirectChildOfTemporaryRoot || !hasExpectedPrefix || isUnderRealRoot)
            throw new InvalidOperationException("Suppression refusée : ce dossier n'est pas un dossier temporaire de test.");
    }
}

// Petites aides pour écrire du SQL dans les tests (tables réservées aux tests uniquement).
internal static class SqliteTestExtensions
{
    public static void Execute(this SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = CreateCommand(connection, sql, parameters);
        command.ExecuteNonQuery();
    }

    public static T Scalar<T>(this SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = CreateCommand(connection, sql, parameters);
        var value = command.ExecuteScalar();
        return (T)Convert.ChangeType(value!, typeof(T), CultureInfo.InvariantCulture);
    }

    private static SqliteCommand CreateCommand(SqliteConnection connection, string sql, (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;

        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);

        return command;
    }
}
