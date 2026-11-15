using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Backups;

/// <param name="Path">Chemin de la copie terminée et vérifiée ; <c>null</c> en cas d'échec.</param>
/// <param name="Error">Erreur d'origine en cas d'échec ; <c>null</c> en cas de succès.</param>
public sealed record SafetyCopyResult(string? Path, Exception? Error);

/// <summary>
/// Copie de sécurité d'une base existante, faite juste avant d'appliquer des migrations. Ce n'est pas la sauvegarde
/// ni la restauration offertes à l'utilisateur (phase ultérieure).
///
/// La copie est faite avec l'API de sauvegarde de SQLite (et non en copiant le fichier), dans un fichier « .partial »
/// qui n'a son nom définitif qu'une fois la copie vérifiée. Une copie existante n'est jamais écrasée ni supprimée.
/// </summary>
public sealed class DatabaseSafetyCopy
{
    private const int MaxNameAttempts = 10_000;

    private readonly SqliteDatabase _source;
    private readonly DataLocation _location;

    public DatabaseSafetyCopy(SqliteDatabase source, DataLocation location)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _location = location ?? throw new ArgumentNullException(nameof(location));
    }

    /// <summary>
    /// Crée <c>&lt;racine&gt;\backups\budgetapp.avant-v{fromVersion}-vers-v{toVersion}.db</c> (suffixe <c>-2</c>, <c>-3</c>…
    /// si le nom existe déjà). La copie n'est rapportée qu'après vérification : intégrité (<c>quick_check</c>), même
    /// <c>user_version</c> que la base, mêmes objets (nom et SQL) et même nombre de lignes par table.
    /// En cas d'échec, seul le fichier « .partial » de cette tentative est supprimé et l'erreur d'origine est rapportée.
    /// </summary>
    public SafetyCopyResult CreateBeforeMigration(int fromVersion, int toVersion)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(fromVersion);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(toVersion, fromVersion);

        return Create($"budgetapp.avant-v{fromVersion}-vers-v{toVersion}", fromVersion);
    }

    /// <summary>
    /// Crée <c>&lt;racine&gt;ackupsudgetapp.avant-restauration.db</c> (suffixe <c>-2</c>, <c>-3</c>… si le nom existe déjà), copie vérifiée
    /// des données actuelles faite juste avant une restauration (§17.2). Mêmes vérifications que la copie avant migration.
    /// </summary>
    public SafetyCopyResult CreateBeforeRestore()
    {
        int version;
        try
        {
            using var connection = _source.OpenReadOnlyConnection();
            version = (int)ReadScalar(connection, "PRAGMA user_version;");
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            return new SafetyCopyResult(null, e);
        }

        return Create("budgetapp.avant-restauration", version);
    }

    private SafetyCopyResult Create(string baseName, int expectedVersion)
    {
        string? partialPath = null;
        try
        {
            Directory.CreateDirectory(_location.BackupDirectory);

            partialPath = Path.Combine(_location.BackupDirectory, baseName + "." + Guid.NewGuid().ToString("N") + ".partial");

            CopyContent(partialPath);
            Verify(partialPath, expectedVersion);
            var finalPath = MoveWithoutOverwrite(partialPath, baseName);

            partialPath = null;
            return new SafetyCopyResult(finalPath, null);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            DeletePartial(partialPath);
            return new SafetyCopyResult(null, e);
        }
    }

    private void CopyContent(string partialPath)
    {
        using var source = _source.OpenReadOnlyConnection();
        using var destination = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = partialPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString());

        destination.Open();
        source.BackupDatabase(destination);
    }

    private void Verify(string partialPath, int expectedVersion)
    {
        using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = partialPath,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        copy.Open();
        using var source = _source.OpenReadOnlyConnection();

        var problem = SqliteDatabase.QuickCheck(copy);
        if (problem is not null)
            throw new InvalidDataException("La copie de sécurité n'a pas passé le contrôle d'intégrité : " + problem);

        var copyVersion = ReadScalar(copy, "PRAGMA user_version;");
        if (copyVersion != expectedVersion || copyVersion != ReadScalar(source, "PRAGMA user_version;"))
            throw new InvalidDataException(
                $"La copie de sécurité est en version {copyVersion} alors que la base d'origine est attendue en version {expectedVersion}.");

        var sourceObjects = ReadObjects(source);
        if (!sourceObjects.SequenceEqual(ReadObjects(copy)))
            throw new InvalidDataException("Les objets de la copie de sécurité (tables, index, vues, déclencheurs) diffèrent de ceux de la base d'origine.");

        foreach (var table in ReadTableNames(source))
        {
            var quoted = "\"" + table.Replace("\"", "\"\"") + "\"";
            var sourceCount = ReadScalar(source, "SELECT COUNT(*) FROM " + quoted + ";");
            var copyCount = ReadScalar(copy, "SELECT COUNT(*) FROM " + quoted + ";");
            if (sourceCount != copyCount)
                throw new InvalidDataException($"La table « {table} » compte {copyCount} ligne(s) dans la copie de sécurité contre {sourceCount} dans la base d'origine.");
        }
    }

    private string MoveWithoutOverwrite(string partialPath, string baseName)
    {
        for (var attempt = 1; attempt <= MaxNameAttempts; attempt++)
        {
            var name = attempt == 1 ? baseName + ".db" : baseName + "-" + attempt + ".db";
            var candidate = Path.Combine(_location.BackupDirectory, name);

            if (File.Exists(candidate))
                continue;

            try
            {
                File.Move(partialPath, candidate);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // Le nom a été pris entre-temps : on essaie le suivant, sans jamais écraser.
            }
        }

        throw new IOException("Aucun nom libre pour la copie de sécurité dans " + _location.BackupDirectory);
    }

    // Supprime uniquement le fichier « .partial » créé par cette tentative (son nom contient un identifiant unique).
    private static void DeletePartial(string? partialPath)
    {
        if (partialPath is null)
            return;

        try
        {
            if (File.Exists(partialPath))
                File.Delete(partialPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Le nettoyage est au mieux : l'erreur d'origine de la copie reste celle qui est rapportée.
        }
    }

    private static long ReadScalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static List<string> ReadObjects(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT type || '|' || name || '|' || tbl_name || '|' || ifnull(sql, '') FROM sqlite_master " +
            "WHERE name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY type, name;";

        var objects = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            objects.Add(reader.GetString(0));

        return objects;
    }

    private static List<string> ReadTableNames(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY name;";

        var tables = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
            tables.Add(reader.GetString(0));

        return tables;
    }
}
