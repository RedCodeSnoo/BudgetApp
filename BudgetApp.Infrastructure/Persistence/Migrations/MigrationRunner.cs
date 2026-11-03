using System.Globalization;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Persistence.Migrations;

/// <summary>
/// Applique un catalogue de migrations à une base SQLite. La version du schéma est <c>PRAGMA user_version</c>
/// (0 = base vide). Chaque migration s'exécute dans sa propre transaction, qui contient aussi la mise à jour de
/// <c>user_version</c> : le SQL et le numéro de version sont validés ou annulés ensemble.
/// Les situations attendues (base à jour, trop récente, non reconnue, échec) sont rapportées dans un
/// <see cref="MigrationResult"/>. Un catalogue invalide ou un argument nul est une erreur de programmation et lève une exception.
/// </summary>
public sealed class MigrationRunner
{
    private enum StepOutcome
    {
        Applied,
        AlreadyApplied,
        UnexpectedVersion,
    }

    private readonly record struct Step(StepOutcome Outcome, int Version);

    private readonly Migration[] _migrations;

    /// <summary>
    /// Valide le catalogue puis en garde une copie : la liste doit être triée, commencer à la version 1 et être contiguë,
    /// sans doublon de version ni de nom (aucun tri automatique). Un catalogue vide est accepté.
    /// </summary>
    public MigrationRunner(IReadOnlyList<Migration> migrations)
    {
        ArgumentNullException.ThrowIfNull(migrations);

        var copy = new Migration[migrations.Count];
        for (var i = 0; i < copy.Length; i++)
            copy[i] = migrations[i] ?? throw new ArgumentException("Le catalogue contient une migration nulle.", nameof(migrations));

        Validate(copy);

        _migrations = copy;
        Migrations = Array.AsReadOnly(copy);
    }

    /// <summary>Le catalogue validé, dans l'ordre d'exécution. Il ne peut plus être modifié.</summary>
    public IReadOnlyList<Migration> Migrations { get; }

    /// <summary>Dernière version du catalogue (0 s'il est vide).</summary>
    public int LatestVersion => _migrations.Length;

    /// <summary>
    /// Lit l'état de la base sans rien écrire (connexion en lecture seule). Si le fichier n'existe pas, rien n'est créé :
    /// la base est considérée comme vide (version 0). Les erreurs de stockage (fichier illisible, droits) remontent telles quelles.
    /// </summary>
    public MigrationInspection Inspect(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        if (!File.Exists(database.DatabasePath))
            return new MigrationInspection(0, LatestVersion, HasUserObjects: false);

        using var connection = database.OpenReadOnlyConnection();

        var version = ReadVersion(connection);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name NOT LIKE 'sqlite\\_%' ESCAPE '\\';";
        var objectCount = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);

        return new MigrationInspection(version, LatestVersion, objectCount > 0);
    }

    /// <summary>
    /// Applique, dans l'ordre du catalogue, les migrations qui manquent. Ne touche pas à une base trop récente ou non reconnue.
    /// Si plusieurs exécutions ont lieu en même temps, chaque migration n'est appliquée qu'une seule fois.
    /// </summary>
    public MigrationResult Migrate(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);

        MigrationInspection inspection;
        try
        {
            inspection = Inspect(database);
        }
        catch (Exception e) when (IsStorageError(e))
        {
            return new MigrationResult(MigrationStatus.Failed, -1, -1, [], null, e);
        }

        var initial = inspection.CurrentVersion;

        if (inspection.IsUnrecognized)
            return new MigrationResult(MigrationStatus.UnrecognizedDatabase, initial, initial, [], null, null);

        if (inspection.IsTooNew)
            return new MigrationResult(MigrationStatus.DatabaseTooNew, initial, initial, [], null, null);

        var applied = new List<int>();
        var current = initial;

        for (var index = initial; index < _migrations.Length; index++)
        {
            var migration = _migrations[index];

            Step step;
            try
            {
                step = database.InTransaction((connection, _) => ApplyStep(connection, migration));
            }
            catch (Exception e) when (IsStorageError(e))
            {
                return new MigrationResult(MigrationStatus.Failed, initial, current, applied, migration, e);
            }

            switch (step.Outcome)
            {
                case StepOutcome.Applied:
                    applied.Add(migration.Version);
                    current = migration.Version;
                    break;

                case StepOutcome.AlreadyApplied:
                    current = step.Version;
                    break;

                default:
                    var error = new InvalidOperationException(
                        $"Version inattendue ({step.Version}) avant la migration {migration.Version} : la base a été modifiée par un autre processus.");
                    return new MigrationResult(MigrationStatus.Failed, initial, step.Version, applied, migration, error);
            }
        }

        return new MigrationResult(
            applied.Count > 0 ? MigrationStatus.Migrated : MigrationStatus.UpToDate,
            initial,
            current,
            applied,
            null,
            null);
    }

    // Exécutée dans la transaction (BEGIN IMMEDIATE : le verrou d'écriture est déjà pris). La version est relue ici,
    // pas avant : si un autre processus a déjà appliqué cette migration, elle n'est pas rejouée.
    private static Step ApplyStep(SqliteConnection connection, Migration migration)
    {
        var version = ReadVersion(connection);

        if (version >= migration.Version)
            return new Step(StepOutcome.AlreadyApplied, version);

        if (version != migration.Version - 1)
            return new Step(StepOutcome.UnexpectedVersion, version);

        Execute(connection, migration.Sql);

        // PRAGMA n'accepte pas de paramètre : la valeur est un entier validé (≥ 1), jamais une saisie.
        Execute(connection, "PRAGMA user_version = " + migration.Version.ToString(CultureInfo.InvariantCulture) + ";");

        return new Step(StepOutcome.Applied, migration.Version);
    }

    private static void Validate(Migration[] migrations)
    {
        var versions = new HashSet<int>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < migrations.Length; i++)
        {
            var migration = migrations[i];
            var expected = i + 1;

            if (!versions.Add(migration.Version))
                throw new ArgumentException($"Version de migration en double : {migration.Version}.", nameof(migrations));

            if (migration.Version > expected)
                throw new ArgumentException(
                    $"Version attendue {expected}, trouvée {migration.Version} : la séquence doit commencer à 1 et ne comporter aucun trou.",
                    nameof(migrations));

            if (migration.Version < expected)
                throw new ArgumentException(
                    $"Version attendue {expected}, trouvée {migration.Version} : les migrations doivent être dans l'ordre.",
                    nameof(migrations));

            if (!names.Add(migration.Name))
                throw new ArgumentException($"Nom de migration en double : « {migration.Name} ».", nameof(migrations));
        }
    }

    // Erreurs de l'environnement (SQLite, disque, droits). Les erreurs de programmation ne sont jamais masquées.
    private static bool IsStorageError(Exception e) =>
        e is SqliteException or IOException or UnauthorizedAccessException;

    private static int ReadVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return checked((int)Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture));
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }
}
