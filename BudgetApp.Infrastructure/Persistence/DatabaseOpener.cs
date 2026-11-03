using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Persistence;

/// <summary>
/// Ouvre la base de l'application en toute sécurité : examen du fichier, contrôle d'intégrité, copie de sécurité
/// vérifiée avant toute migration d'une base qui contient des données, puis migrations. Une base absente, vide,
/// non reconnue, corrompue, trop récente ou inaccessible n'est jamais écrite ni remplacée.
/// Les situations attendues sont rapportées dans un <see cref="DatabaseOpenResult"/> avec l'exception d'origine ;
/// les erreurs de programmation ne sont pas masquées.
/// </summary>
public sealed class DatabaseOpener
{
    private static readonly byte[] SqliteHeader = "SQLite format 3\0"u8.ToArray();

    // SQLITE_READONLY_ROLLBACK : lecture seule impossible car un journal à rejouer est présent.
    private const int SqliteReadOnlyRollback = 776;

    private enum FileState
    {
        Absent,
        Empty,
        NotSqlite,
        Existing,
    }

    private readonly DataLocation _location;
    private readonly MigrationRunner _runner;

    public DatabaseOpener(DataLocation location, MigrationRunner runner, TimeSpan? timeout = null)
    {
        _location = location ?? throw new ArgumentNullException(nameof(location));
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        Database = new SqliteDatabase(location, timeout);
    }

    /// <summary>La base à utiliser une fois <see cref="Open"/> terminé avec un statut qui l'autorise.</summary>
    public SqliteDatabase Database { get; }

    public DatabaseOpenResult Open()
    {
        // 1 à 3. Le fichier est examiné sans ouvrir SQLite : absent, vide, ou son en-tête est lu sans rien écrire.
        FileState state;
        try
        {
            state = Examine(Database.DatabasePath);
        }
        catch (Exception e) when (IsStorageError(e))
        {
            return Failure(Classify(e), e);
        }

        switch (state)
        {
            case FileState.NotSqlite:
                return new DatabaseOpenResult(DatabaseOpenStatus.Unrecognized, null, null, null);

            case FileState.Absent or FileState.Empty:
                // Rien à protéger. Sans migration, rien n'est créé.
                return _runner.LatestVersion == 0
                    ? new DatabaseOpenResult(DatabaseOpenStatus.Ready, null, null, null)
                    : FromMigration(_runner.Migrate(Database), safetyCopyPath: null);
        }

        // 4 et 5. Contrôle d'intégrité, sur une connexion en lecture seule.
        var integrity = CheckIntegrity();
        if (integrity is not null)
            return integrity;

        // 6 et 7. État par rapport au catalogue (lecture seule).
        MigrationInspection inspection;
        try
        {
            inspection = _runner.Inspect(Database);
        }
        catch (Exception e) when (IsStorageError(e))
        {
            return Failure(Classify(e), e);
        }

        if (inspection.IsUnrecognized)
            return new DatabaseOpenResult(DatabaseOpenStatus.Unrecognized, null, null, null);

        if (inspection.IsTooNew)
            return new DatabaseOpenResult(DatabaseOpenStatus.TooNew, null, null, null);

        if (inspection.PendingCount == 0)
            return new DatabaseOpenResult(DatabaseOpenStatus.Ready, null, null, null);

        // 8 et 9. Base qui contient des données : copie de sécurité vérifiée avant toute migration.
        // Si elle échoue, Migrate n'est jamais appelé.
        string? safetyCopyPath = null;
        if (inspection.CurrentVersion > 0)
        {
            var copy = new DatabaseSafetyCopy(Database, _location)
                .CreateBeforeMigration(inspection.CurrentVersion, _runner.LatestVersion);

            if (copy.Error is not null)
                return new DatabaseOpenResult(DatabaseOpenStatus.SafetyCopyFailed, null, null, copy.Error);

            safetyCopyPath = copy.Path;
        }

        // 10 et 11. Migrations, puis résultat typé avec le chemin de la copie.
        return FromMigration(_runner.Migrate(Database), safetyCopyPath);
    }

    private static FileState Examine(string path)
    {
        if (Directory.Exists(path))
            throw new IOException("Le chemin de la base désigne un dossier : " + path);

        if (!File.Exists(path))
            return FileState.Absent;

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length == 0)
            return FileState.Empty;

        var header = new byte[SqliteHeader.Length];
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);

        return read == header.Length && header.AsSpan().SequenceEqual(SqliteHeader)
            ? FileState.Existing
            : FileState.NotSqlite;
    }

    // Retourne null si l'intégrité est bonne, sinon le résultat à rapporter.
    private DatabaseOpenResult? CheckIntegrity()
    {
        try
        {
            string? problem;
            try
            {
                using var connection = Database.OpenReadOnlyConnection();
                problem = SqliteDatabase.QuickCheck(connection);
            }
            catch (SqliteException e) when (e.SqliteExtendedErrorCode == SqliteReadOnlyRollback)
            {
                // Un journal à rejouer subsiste (arrêt brutal pendant une écriture). Une connexion en lecture seule ne peut
                // pas le rejouer : on laisse SQLite faire sa récupération normale par une connexion en lecture-écriture.
                // Seule une base à l'en-tête SQLite valide arrive ici. Toute erreur de récupération est rapportée.
                using var connection = Database.OpenConnection();
                problem = SqliteDatabase.QuickCheck(connection);
            }

            return problem is null
                ? null
                : Failure(DatabaseOpenStatus.Corrupt, new InvalidDataException("Contrôle d'intégrité en échec : " + problem));
        }
        catch (Exception e) when (IsStorageError(e))
        {
            return Failure(Classify(e), e);
        }
    }

    private DatabaseOpenResult FromMigration(MigrationResult migration, string? safetyCopyPath)
    {
        switch (migration.Status)
        {
            case MigrationStatus.Migrated:
                return new DatabaseOpenResult(
                    safetyCopyPath is null ? DatabaseOpenStatus.Initialized : DatabaseOpenStatus.Migrated,
                    migration, safetyCopyPath, null);

            case MigrationStatus.UpToDate:
                return new DatabaseOpenResult(DatabaseOpenStatus.Ready, migration, safetyCopyPath, null);

            case MigrationStatus.DatabaseTooNew:
                return new DatabaseOpenResult(DatabaseOpenStatus.TooNew, migration, safetyCopyPath, null);

            case MigrationStatus.UnrecognizedDatabase:
                return new DatabaseOpenResult(DatabaseOpenStatus.Unrecognized, migration, safetyCopyPath, null);

            default:
                // Échec avant la première migration (ouverture impossible) : on classe l'erreur ; sinon la migration a échoué.
                var status = migration.FailedMigration is null && migration.Error is not null
                    ? Classify(migration.Error)
                    : DatabaseOpenStatus.MigrationFailed;
                return new DatabaseOpenResult(status, migration, safetyCopyPath, migration.Error);
        }
    }

    private static DatabaseOpenResult Failure(DatabaseOpenStatus status, Exception error) =>
        new(status, null, null, error);

    private static DatabaseOpenStatus Classify(Exception error) => error switch
    {
        SqliteException { SqliteErrorCode: 11 } => DatabaseOpenStatus.Corrupt,       // SQLITE_CORRUPT
        SqliteException { SqliteErrorCode: 26 } => DatabaseOpenStatus.Unrecognized,  // SQLITE_NOTADB
        _ => DatabaseOpenStatus.Inaccessible,                                         // verrou, droits, entrée-sortie, autre erreur de stockage
    };

    // Erreurs de l'environnement (SQLite, disque, droits). Les erreurs de programmation ne sont jamais masquées.
    private static bool IsStorageError(Exception e) =>
        e is SqliteException or IOException or UnauthorizedAccessException;
}
