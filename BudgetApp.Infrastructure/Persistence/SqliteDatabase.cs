using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Persistence;

/// <summary>
/// Ouvre des connexions SQLite correctement réglées et exécute des opérations dans une transaction.
/// L'objet ne garde aucune connexion : chaque appelant ouvre la sienne et la ferme avec <c>using</c>.
/// Le pool de connexions est désactivé pour que le fichier soit libéré dès la fermeture
/// (sous Windows, un fichier encore ouvert ne peut être ni supprimé ni remplacé).
/// Les exceptions SQLite remontent telles quelles.
/// </summary>
public sealed class SqliteDatabase
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly string _connectionString;
    private readonly string _readOnlyConnectionString;

    public SqliteDatabase(DataLocation location, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(location);

        var effectiveTimeout = timeout ?? DefaultTimeout;
        if (effectiveTimeout <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(timeout), "Le délai d'attente doit être strictement positif.");

        DatabasePath = location.DatabasePath;
        Timeout = effectiveTimeout;
        RootDirectory = location.RootDirectory;

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,

            // Le pilote retente une commande bloquée jusqu'à la fin de son délai de commande (30 s par défaut,
            // en secondes entières) : sans cela, le délai demandé ici ne serait pas respecté.
            DefaultTimeout = (int)Math.Ceiling(effectiveTimeout.TotalSeconds),
        }.ToString();

        _readOnlyConnectionString = new SqliteConnectionStringBuilder(_connectionString)
        {
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString();
    }

    public string DatabasePath { get; }

    public TimeSpan Timeout { get; }

    private string RootDirectory { get; }

    /// <summary>
    /// Ouvre une connexion (le dossier racine est créé s'il est absent). Réglages appliqués à chaque connexion :
    /// clés étrangères actives, délai d'attente d'un verrou, <c>synchronous=FULL</c>. Chaque réglage est relu.
    /// Le délai est transmis à SQLite en millisecondes (<c>busy_timeout</c>) et au pilote comme délai de commande,
    /// qui ne compte qu'en secondes entières : l'attente effective d'un verrou est donc arrondie à la seconde supérieure.
    /// L'appelant doit fermer la connexion.
    /// </summary>
    public SqliteConnection OpenConnection()
    {
        Directory.CreateDirectory(RootDirectory);

        return Open(_connectionString);
    }

    /// <summary>
    /// Ouvre une connexion en lecture seule, pour inspecter une base existante sans risquer de l'écrire.
    /// Ni le dossier ni le fichier ne sont créés : si la base n'existe pas, l'ouverture échoue avec une
    /// <see cref="SqliteException"/>. Les mêmes réglages et vérifications que <see cref="OpenConnection"/> s'appliquent.
    /// L'appelant doit fermer la connexion.
    /// </summary>
    public SqliteConnection OpenReadOnlyConnection() => Open(_readOnlyConnectionString);

    // Contrôle d'intégrité rapide (PRAGMA quick_check) : null si tout va bien, sinon le début du rapport d'erreurs.
    internal static string? QuickCheck(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check;";

        var messages = new List<string>();
        using var reader = command.ExecuteReader();
        while (reader.Read() && messages.Count < 5)
            messages.Add(reader.GetString(0));

        return messages is ["ok"] ? null : string.Join(" | ", messages);
    }

    private SqliteConnection Open(string connectionString)
    {
        var connection = new SqliteConnection(connectionString);
        try
        {
            connection.Open();

            var busyTimeoutMilliseconds = (long)Math.Ceiling(Timeout.TotalMilliseconds);
            Execute(connection, "PRAGMA foreign_keys = ON;");
            Execute(connection, $"PRAGMA busy_timeout = {busyTimeoutMilliseconds};");
            Execute(connection, "PRAGMA synchronous = FULL;");

            Verify(connection, "foreign_keys", 1);
            Verify(connection, "busy_timeout", busyTimeoutMilliseconds);
            Verify(connection, "synchronous", 2);

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Exécute <paramref name="work"/> dans une transaction sur une connexion dédiée : validation si tout réussit,
    /// annulation sinon (l'exception d'origine est relancée). Les transactions imbriquées ne sont pas prises en charge.
    /// </summary>
    public void InTransaction(Action<SqliteConnection, SqliteTransaction> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        InTransaction<object?>((connection, transaction) =>
        {
            work(connection, transaction);
            return null;
        });
    }

    /// <summary>Comme <see cref="InTransaction(Action{SqliteConnection, SqliteTransaction})"/>, avec une valeur de retour.</summary>
    public T InTransaction<T>(Func<SqliteConnection, SqliteTransaction, T> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        using var connection = OpenConnection();
        using var transaction = connection.BeginTransaction(deferred: false);

        try
        {
            var result = work(connection, transaction);
            transaction.Commit();
            return result;
        }
        catch
        {
            TryRollback(transaction);
            throw;
        }
    }

    // Un échec de l'annulation ne doit jamais masquer l'exception d'origine, qui est celle qui explique le problème.
    private static void TryRollback(SqliteTransaction transaction)
    {
        try
        {
            transaction.Rollback();
        }
        catch (Exception e) when (e is SqliteException or InvalidOperationException)
        {
        }
    }

    private static void Execute(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static void Verify(SqliteConnection connection, string pragma, long expected)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA {pragma};";
        var actual = Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);

        if (actual != expected)
            throw new InvalidOperationException($"Le réglage SQLite « {pragma} » vaut {actual} au lieu de {expected}.");
    }
}
