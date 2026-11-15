using System.Globalization;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Backups;

/// <summary>Issue d'une sauvegarde.</summary>
public sealed record BackupResult(string? Path, Exception? Error)
{
    public bool IsSuccess => Error is null && Path is not null;
}

/// <summary>Issue d'une restauration.</summary>
public enum RestoreStatus
{
    /// <summary>Les données ont été remplacées par celles de la sauvegarde ; une copie de sécurité des données précédentes existe.</summary>
    Restored,

    /// <summary>Le fichier n'existe pas, est vide ou n'est pas une base SQLite.</summary>
    NotABackup,

    /// <summary>Le fichier est une base SQLite qui n'est pas une base BudgetApp reconnue.</summary>
    Unrecognized,

    /// <summary>La sauvegarde vient d'une version plus récente de l'application.</summary>
    TooNew,

    /// <summary>Le fichier est endommagé (contrôle d'intégrité en échec) ou n'a pas pu être mis à niveau.</summary>
    Corrupt,

    /// <summary>La copie de sécurité des données actuelles a échoué : rien n'a été remplacé.</summary>
    SafetyCopyFailed,

    /// <summary>Le remplacement a échoué : les données actuelles sont conservées.</summary>
    ReplaceFailed,
}

/// <param name="SafetyCopyPath">Copie de sécurité des données remplacées (restauration réussie).</param>
/// <param name="SettingsJson">Réglages contenus dans la sauvegarde, ou <c>null</c>.</param>
public sealed record RestoreResult(RestoreStatus Status, string? SafetyCopyPath, string? SettingsJson, Exception? Error)
{
    public bool IsSuccess => Status == RestoreStatus.Restored;
}

/// <summary>
/// Sauvegarde et restauration à la demande de l'utilisateur (§17.1, §17.2).
///
/// <b>Sauvegarde</b> : un fichier SQLite autonome (extension <c>.budgetapp</c>, décision D10.1) contenant toute la base (comptes, types,
/// catégories, opérations et sous-opérations, budgets et historique, séries et occurrences générées, enveloppes…) et une table <c>backup_info</c>
/// (format, version de l'application, date, version du schéma, réglages). La copie utilise l'API de sauvegarde de SQLite, sûre même si une écriture
/// est en cours (§17.1) ; le fichier n'a son nom définitif qu'une fois vérifié.
///
/// <b>Restauration</b> : le fichier est copié dans un dossier de préparation et ouvert avec l'ouverture protégée de l'application (en-tête,
/// intégrité, version, mise à niveau par les migrations) ; puis une copie de sécurité vérifiée des données actuelles est faite ; enfin la base
/// préparée remplace la base actuelle par un remplacement de fichier. En cas d'échec à n'importe quelle étape, la base actuelle n'est pas modifiée.
/// </summary>
public sealed class BackupService
{
    public const string FileExtension = ".budgetapp";
    private const int FormatVersion = 1;

    private readonly SqliteDatabase _database;
    private readonly DataLocation _location;
    private readonly IReadOnlyList<Migration> _migrations;

    public BackupService(SqliteDatabase database, DataLocation location, IReadOnlyList<Migration> migrations)
    {
        _database = database ?? throw new ArgumentNullException(nameof(database));
        _location = location ?? throw new ArgumentNullException(nameof(location));
        _migrations = migrations ?? throw new ArgumentNullException(nameof(migrations));
    }

    /// <summary>Nom de fichier proposé : « BudgetApp-sauvegarde-2026-11-15.budgetapp ».</summary>
    public static string SuggestedFileName(DateOnly today) =>
        "BudgetApp-sauvegarde-" + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + FileExtension;

    /// <summary>Crée une sauvegarde complète à <paramref name="destinationPath"/> (un fichier existant est remplacé, l'utilisateur l'ayant choisi).</summary>
    public BackupResult CreateBackup(string destinationPath, string appVersion, DateTime createdAt, string? settingsJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string? partial = null;
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(destinationPath)) ?? throw new IOException("Dossier de destination introuvable.");
            Directory.CreateDirectory(directory);
            partial = Path.Combine(directory, Path.GetFileName(destinationPath) + "." + Guid.NewGuid().ToString("N") + ".partial");

            int schemaVersion;
            using (var source = _database.OpenReadOnlyConnection())
            using (var target = Open(partial, SqliteOpenMode.ReadWriteCreate))
            {
                source.BackupDatabase(target);
                schemaVersion = (int)Scalar(target, "PRAGMA user_version;");
                Execute(target, "CREATE TABLE backup_info (key TEXT PRIMARY KEY, value TEXT);");
                foreach (var (key, value) in new[]
                {
                    ("format_version", FormatVersion.ToString(CultureInfo.InvariantCulture)),
                    ("app_version", appVersion),
                    ("created_at", createdAt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture)),
                    ("schema_version", schemaVersion.ToString(CultureInfo.InvariantCulture)),
                    ("settings_json", settingsJson),
                })
                {
                    using var insert = target.CreateCommand();
                    insert.CommandText = "INSERT INTO backup_info (key, value) VALUES ($key, $value);";
                    insert.Parameters.AddWithValue("$key", key);
                    insert.Parameters.AddWithValue("$value", (object?)value ?? DBNull.Value);
                    insert.ExecuteNonQuery();
                }

                var problem = SqliteDatabase.QuickCheck(target);
                if (problem is not null)
                    throw new InvalidDataException("La sauvegarde n'a pas passé le contrôle d'intégrité : " + problem);
            }

            SqliteConnection.ClearAllPools();
            File.Move(partial, destinationPath, overwrite: true);
            partial = null;
            return new BackupResult(destinationPath, null);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or NotSupportedException)
        {
            return new BackupResult(null, e);
        }
        finally
        {
            DeleteQuietly(partial);
        }
    }

    /// <summary>Restaure la sauvegarde <paramref name="backupPath"/> à la place des données actuelles (voir le résumé de la classe).</summary>
    public RestoreResult Restore(string backupPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);

        var stagingRoot = Path.Combine(_location.RootDirectory, "restauration-" + Guid.NewGuid().ToString("N"));
        try
        {
            if (!File.Exists(backupPath) || new FileInfo(backupPath).Length == 0)
                return new RestoreResult(RestoreStatus.NotABackup, null, null, null);

            // 1. Préparation : copie du fichier, puis ouverture protégée (en-tête, intégrité, version, migrations).
            var staging = new DataLocation(stagingRoot);
            Directory.CreateDirectory(stagingRoot);
            File.Copy(backupPath, staging.DatabasePath);

            // Une sauvegarde BudgetApp a toujours un schéma en version 1 ou plus : une base SQLite en version 0 (vide ou étrangère) est refusée
            // AVANT l'ouverture protégée, qui sinon la transformerait en base BudgetApp vide.
            if (!IsSqlite(staging.DatabasePath))
                return new RestoreResult(RestoreStatus.NotABackup, null, null, null);
            using (var probe = Open(staging.DatabasePath, SqliteOpenMode.ReadOnly))
            {
                if (Scalar(probe, "PRAGMA user_version;") <= 0)
                    return new RestoreResult(RestoreStatus.Unrecognized, null, null, null);
            }

            SqliteConnection.ClearAllPools();
            var opened = new DatabaseOpener(staging, new MigrationRunner(_migrations)).Open();
            switch (opened.Status)
            {
                case DatabaseOpenStatus.Ready:
                case DatabaseOpenStatus.Migrated:
                    break;
                case DatabaseOpenStatus.TooNew:
                    return new RestoreResult(RestoreStatus.TooNew, null, null, null);
                case DatabaseOpenStatus.Unrecognized:
                    return new RestoreResult(IsSqlite(staging.DatabasePath) ? RestoreStatus.Unrecognized : RestoreStatus.NotABackup, null, null, null);
                default:
                    return new RestoreResult(RestoreStatus.Corrupt, null, null, opened.Error);
            }

            string? settings;
            using (var prepared = Open(staging.DatabasePath, SqliteOpenMode.ReadWrite))
            {
                settings = ReadSetting(prepared);
                Execute(prepared, "DROP TABLE IF EXISTS backup_info;");
                var problem = SqliteDatabase.QuickCheck(prepared);
                if (problem is not null)
                    return new RestoreResult(RestoreStatus.Corrupt, null, null, new InvalidDataException(problem));
            }

            SqliteConnection.ClearAllPools();

            // 2. Copie de sécurité vérifiée des données actuelles (si une base existe).
            string? safetyCopy = null;
            if (File.Exists(_database.DatabasePath) && new FileInfo(_database.DatabasePath).Length > 0)
            {
                var copy = new DatabaseSafetyCopy(_database, _location).CreateBeforeRestore();
                if (copy.Error is not null)
                    return new RestoreResult(RestoreStatus.SafetyCopyFailed, null, null, copy.Error);
                safetyCopy = copy.Path;
            }

            // 3. Remplacement du fichier de la base (même volume : remplacement atomique par le système).
            try
            {
                SqliteConnection.ClearAllPools();
                if (File.Exists(_database.DatabasePath))
                    File.Replace(staging.DatabasePath, _database.DatabasePath, destinationBackupFileName: null);
                else
                    File.Move(staging.DatabasePath, _database.DatabasePath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new RestoreResult(RestoreStatus.ReplaceFailed, null, null, e);
            }

            return new RestoreResult(RestoreStatus.Restored, safetyCopy, settings, null);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return new RestoreResult(RestoreStatus.Corrupt, null, null, e);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(stagingRoot))
                    Directory.Delete(stagingRoot, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Le nettoyage du dossier de préparation est au mieux ; il ne contient qu'une copie.
            }
        }
    }

    /// <summary>Lit les informations d'une sauvegarde (version de l'application, date, version du schéma) sans la restaurer ; <c>null</c> si absentes.</summary>
    public static IReadOnlyDictionary<string, string?>? ReadInfo(string backupPath)
    {
        try
        {
            if (!IsSqlite(backupPath))
                return null;
            using var connection = Open(backupPath, SqliteOpenMode.ReadOnly);
            if (Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'backup_info';") == 0)
                return null;
            var info = new Dictionary<string, string?>();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT key, value FROM backup_info;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
                info[reader.GetString(0)] = reader.IsDBNull(1) ? null : reader.GetString(1);
            return info;
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    private static string? ReadSetting(SqliteConnection connection)
    {
        if (Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'backup_info';") == 0)
            return null;
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM backup_info WHERE key = 'settings_json';";
        return command.ExecuteScalar() as string;
    }

    private static bool IsSqlite(string path)
    {
        if (!File.Exists(path))
            return false;
        Span<byte> header = stackalloc byte[16];
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return stream.ReadAtLeast(header, 16, throwOnEndOfStream: false) == 16
            && header.SequenceEqual("SQLite format 3\0"u8);
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void DeleteQuietly(string? path)
    {
        if (path is null)
            return;
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nettoyage au mieux d'un fichier « .partial ».
        }
    }
}
