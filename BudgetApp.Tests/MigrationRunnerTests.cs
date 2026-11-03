using System.Security.Cryptography;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Les migrations utilisées ici sont fictives (tables test_*) et propres aux tests : aucune table métier n'existe.
// Chaque test travaille dans sa TemporaryDatabase ; aucun test n'ouvre de base dans %LOCALAPPDATA%\BudgetApp.
public class MigrationRunnerTests
{
    private sealed class OriginalFailureException : Exception
    {
    }

    private static Migration M(int version, string sql) => new(version, "migration_" + version, sql);

    // Trois migrations successives : la 2 dépend de la table créée par la 1 (clé étrangère et insertion),
    // la 3 modifie une table existante. Sans IF NOT EXISTS : une migration rejouée à tort échouerait.
    private static Migration[] ThreeMigrations() =>
    [
        M(1, "CREATE TABLE test_a (id INTEGER PRIMARY KEY, label TEXT NOT NULL);"),
        M(2, """
            CREATE TABLE test_b (id INTEGER PRIMARY KEY, a_id INTEGER NOT NULL REFERENCES test_a(id));
            CREATE INDEX test_b_a_id ON test_b(a_id);
            INSERT INTO test_a (id, label) VALUES (1, 'premier');
            """),
        M(3, "ALTER TABLE test_a ADD COLUMN note TEXT;"),
    ];

    private static long ReadUserVersion(SqliteDatabase database)
    {
        using var connection = database.OpenConnection();
        return connection.Scalar<long>("PRAGMA user_version;");
    }

    private static void SetUserVersion(SqliteDatabase database, int version)
    {
        using var connection = database.OpenConnection();
        connection.Execute("PRAGMA user_version = " + version + ";");
    }

    private static bool Exists(SqliteDatabase database, string type, string name)
    {
        using var connection = database.OpenConnection();
        return connection.Scalar<long>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = $type AND name = $name",
            ("$type", type), ("$name", name)) == 1;
    }

    private static string FileHash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public void Une_base_inexistante_avec_un_catalogue_vide_est_a_jour_et_rien_n_est_cree()
    {
        using var temp = new TemporaryDatabase();

        var result = new MigrationRunner([]).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.UpToDate, result.Status);
        Assert.Equal(0, result.FinalVersion);
        Assert.Empty(result.AppliedVersions);
        Assert.False(Directory.Exists(temp.Directory));
        Assert.False(File.Exists(temp.Database.DatabasePath));
    }

    [Fact]
    public void Inspect_sur_une_base_inexistante_ne_cree_rien_et_la_considere_vide()
    {
        using var temp = new TemporaryDatabase();

        var inspection = new MigrationRunner(ThreeMigrations()).Inspect(temp.Database);

        Assert.Equal(new MigrationInspection(0, 3, false), inspection);
        Assert.Equal(3, inspection.PendingCount);
        Assert.False(inspection.IsTooNew);
        Assert.False(inspection.IsUnrecognized);
        Assert.False(Directory.Exists(temp.Directory));
    }

    [Fact]
    public void Une_base_vide_recoit_toutes_les_migrations_dans_l_ordre()
    {
        using var temp = new TemporaryDatabase();

        var result = new MigrationRunner(ThreeMigrations()).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Migrated, result.Status);
        Assert.Equal(0, result.InitialVersion);
        Assert.Equal(3, result.FinalVersion);
        Assert.Equal(new[] { 1, 2, 3 }, result.AppliedVersions);
        Assert.Null(result.FailedMigration);
        Assert.Null(result.Error);
        Assert.Equal(3, ReadUserVersion(temp.Database));
        Assert.True(Exists(temp.Database, "table", "test_a"));
        Assert.True(Exists(temp.Database, "table", "test_b"));
        Assert.True(Exists(temp.Database, "index", "test_b_a_id"));

        using var connection = temp.Database.OpenConnection();
        Assert.Equal("premier", connection.Scalar<string>("SELECT label FROM test_a WHERE id = 1"));
        Assert.Equal(1, connection.Scalar<long>("SELECT COUNT(*) FROM pragma_table_info('test_a') WHERE name = 'note'"));
    }

    [Fact]
    public void Les_migrations_s_executent_exactement_dans_l_ordre_du_catalogue()
    {
        using var temp = new TemporaryDatabase();
        Migration[] catalog =
        [
            M(1, "CREATE TABLE test_log (id INTEGER PRIMARY KEY AUTOINCREMENT, step TEXT NOT NULL); INSERT INTO test_log (step) VALUES ('un');"),
            M(2, "INSERT INTO test_log (step) VALUES ('deux');"),
            M(3, "INSERT INTO test_log (step) VALUES ('trois');"),
        ];

        new MigrationRunner(catalog).Migrate(temp.Database);

        using var connection = temp.Database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT step FROM test_log ORDER BY id";
        using var reader = command.ExecuteReader();
        var steps = new List<string>();
        while (reader.Read())
            steps.Add(reader.GetString(0));

        Assert.Equal(new[] { "un", "deux", "trois" }, steps);
    }

    [Fact]
    public void Une_seconde_execution_ne_change_rien()
    {
        using var temp = new TemporaryDatabase();
        var runner = new MigrationRunner(ThreeMigrations());
        runner.Migrate(temp.Database);
        var hashBefore = FileHash(temp.Database.DatabasePath);

        var second = runner.Migrate(temp.Database);

        Assert.Equal(MigrationStatus.UpToDate, second.Status);
        Assert.Equal(3, second.InitialVersion);
        Assert.Equal(3, second.FinalVersion);
        Assert.Empty(second.AppliedVersions);
        Assert.Equal(hashBefore, FileHash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_base_deja_partiellement_migree_recoit_seulement_les_migrations_manquantes()
    {
        using var temp = new TemporaryDatabase();
        var all = ThreeMigrations();
        new MigrationRunner(all.Take(1).ToArray()).Migrate(temp.Database);
        Assert.Equal(1, ReadUserVersion(temp.Database));

        var result = new MigrationRunner(all).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Migrated, result.Status);
        Assert.Equal(1, result.InitialVersion);
        Assert.Equal(3, result.FinalVersion);
        Assert.Equal(new[] { 2, 3 }, result.AppliedVersions);
        Assert.Equal(3, ReadUserVersion(temp.Database));
    }

    [Fact]
    public void Un_sql_a_plusieurs_instructions_est_entierement_execute()
    {
        using var temp = new TemporaryDatabase();

        var result = new MigrationRunner(ThreeMigrations().Take(2).ToArray()).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Migrated, result.Status);
        Assert.True(Exists(temp.Database, "table", "test_b"));
        Assert.True(Exists(temp.Database, "index", "test_b_a_id"));

        using var connection = temp.Database.OpenConnection();
        Assert.Equal(1, connection.Scalar<long>("SELECT COUNT(*) FROM test_a"));
    }

    [Fact]
    public void Un_declencheur_contenant_BEGIN_et_END_est_accepte_et_fonctionne()
    {
        using var temp = new TemporaryDatabase();
        Migration[] catalog =
        [
            M(1, """
                CREATE TABLE test_items (id INTEGER PRIMARY KEY, label TEXT NOT NULL);
                CREATE TABLE test_audit (id INTEGER PRIMARY KEY AUTOINCREMENT, item_id INTEGER NOT NULL);
                CREATE TRIGGER test_items_after_insert AFTER INSERT ON test_items
                BEGIN
                    INSERT INTO test_audit (item_id) VALUES (NEW.id);
                END;
                """),
        ];

        var result = new MigrationRunner(catalog).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Migrated, result.Status);
        using var connection = temp.Database.OpenConnection();
        connection.Execute("INSERT INTO test_items (id, label) VALUES (7, 'x')");
        Assert.Equal(7, connection.Scalar<long>("SELECT item_id FROM test_audit"));
    }

    [Fact]
    public void Une_migration_qui_echoue_est_annulee_en_entier_et_les_precedentes_sont_conservees()
    {
        using var temp = new TemporaryDatabase();
        var all = ThreeMigrations();
        Migration[] catalog =
        [
            all[0],
            M(2, "CREATE TABLE test_partial (id INTEGER PRIMARY KEY); INSERT INTO test_inexistante (id) VALUES (1);"),
            M(3, "CREATE TABLE test_after (id INTEGER PRIMARY KEY);"),
        ];

        var result = new MigrationRunner(catalog).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Failed, result.Status);
        Assert.Equal(0, result.InitialVersion);
        Assert.Equal(1, result.FinalVersion);
        Assert.Equal(new[] { 1 }, result.AppliedVersions);
        Assert.Equal(2, result.FailedMigration!.Version);
        Assert.IsType<SqliteException>(result.Error);
        Assert.Equal(1, ReadUserVersion(temp.Database));
        Assert.True(Exists(temp.Database, "table", "test_a"));
        Assert.False(Exists(temp.Database, "table", "test_partial"));
        Assert.False(Exists(temp.Database, "table", "test_after"));
    }

    [Fact]
    public void Une_migration_en_echec_laisse_les_donnees_existantes_intactes()
    {
        using var temp = new TemporaryDatabase();
        var all = ThreeMigrations();
        new MigrationRunner(all.Take(2).ToArray()).Migrate(temp.Database);
        Migration[] catalog = [.. all.Take(2), M(3, "DELETE FROM test_a; INSERT INTO test_inexistante (id) VALUES (1);")];

        var result = new MigrationRunner(catalog).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Failed, result.Status);
        Assert.Equal(2, ReadUserVersion(temp.Database));
        using var connection = temp.Database.OpenConnection();
        Assert.Equal(1, connection.Scalar<long>("SELECT COUNT(*) FROM test_a"));
    }

    [Fact]
    public void Une_migration_peut_etre_rejouee_apres_correction_d_un_echec_qui_n_a_rien_valide()
    {
        using var temp = new TemporaryDatabase();
        var all = ThreeMigrations();
        Migration[] broken = [all[0], M(2, "INSERT INTO test_inexistante (id) VALUES (1);"), all[2]];
        var failed = new MigrationRunner(broken).Migrate(temp.Database);
        Assert.Equal(MigrationStatus.Failed, failed.Status);

        var resumed = new MigrationRunner(all).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Migrated, resumed.Status);
        Assert.Equal(1, resumed.InitialVersion);
        Assert.Equal(new[] { 2, 3 }, resumed.AppliedVersions);
        Assert.Equal(3, ReadUserVersion(temp.Database));
    }

    [Fact]
    public void Le_changement_de_user_version_est_annule_avec_la_transaction()
    {
        using var temp = new TemporaryDatabase();
        SetUserVersion(temp.Database, 0);

        Assert.Throws<OriginalFailureException>(() =>
            temp.Database.InTransaction((connection, _) =>
            {
                connection.Execute("PRAGMA user_version = 5;");
                Assert.Equal(5, connection.Scalar<long>("PRAGMA user_version;"));
                throw new OriginalFailureException();
            }));

        Assert.Equal(0, ReadUserVersion(temp.Database));

        temp.Database.InTransaction((connection, _) => connection.Execute("PRAGMA user_version = 7;"));

        Assert.Equal(7, ReadUserVersion(temp.Database));
    }

    [Fact]
    public void Une_base_de_version_future_est_refusee_et_n_est_pas_modifiee()
    {
        using var temp = new TemporaryDatabase();
        SetUserVersion(temp.Database, 5);
        var hashBefore = FileHash(temp.Database.DatabasePath);
        var runner = new MigrationRunner(ThreeMigrations());

        var inspection = runner.Inspect(temp.Database);
        var result = runner.Migrate(temp.Database);

        Assert.True(inspection.IsTooNew);
        Assert.Equal(0, inspection.PendingCount);
        Assert.Equal(MigrationStatus.DatabaseTooNew, result.Status);
        Assert.Equal(5, result.InitialVersion);
        Assert.Equal(5, result.FinalVersion);
        Assert.Empty(result.AppliedVersions);
        Assert.Equal(5, ReadUserVersion(temp.Database));
        Assert.False(Exists(temp.Database, "table", "test_a"));
        Assert.Equal(hashBefore, FileHash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Un_catalogue_vide_refuse_une_base_deja_versionnee()
    {
        using var temp = new TemporaryDatabase();
        SetUserVersion(temp.Database, 1);

        var result = new MigrationRunner([]).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.DatabaseTooNew, result.Status);
        Assert.Equal(1, ReadUserVersion(temp.Database));
    }

    [Fact]
    public void Une_version_negative_est_refusee_sans_modification()
    {
        using var temp = new TemporaryDatabase();
        SetUserVersion(temp.Database, -1);
        var hashBefore = FileHash(temp.Database.DatabasePath);
        var runner = new MigrationRunner(ThreeMigrations());

        var result = runner.Migrate(temp.Database);

        Assert.True(runner.Inspect(temp.Database).IsUnrecognized);
        Assert.Equal(MigrationStatus.UnrecognizedDatabase, result.Status);
        Assert.Equal(-1, result.InitialVersion);
        Assert.Empty(result.AppliedVersions);
        Assert.Equal(hashBefore, FileHash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_base_de_version_0_contenant_des_objets_est_refusee_sans_modification()
    {
        using var temp = new TemporaryDatabase();
        using (var connection = temp.Database.OpenConnection())
        {
            connection.Execute("CREATE TABLE test_etrangere (id INTEGER PRIMARY KEY, valeur TEXT)");
            connection.Execute("INSERT INTO test_etrangere (id, valeur) VALUES (1, 'a')");
        }

        var hashBefore = FileHash(temp.Database.DatabasePath);
        var runner = new MigrationRunner(ThreeMigrations());

        var inspection = runner.Inspect(temp.Database);
        var result = runner.Migrate(temp.Database);

        Assert.True(inspection.HasUserObjects);
        Assert.True(inspection.IsUnrecognized);
        Assert.Equal(MigrationStatus.UnrecognizedDatabase, result.Status);
        Assert.Equal(0, ReadUserVersion(temp.Database));
        Assert.False(Exists(temp.Database, "table", "test_a"));
        Assert.Equal(hashBefore, FileHash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Les_objets_internes_sqlite_ne_comptent_pas_comme_objets_utilisateur()
    {
        using var temp = new TemporaryDatabase();
        using (var connection = temp.Database.OpenConnection())
        {
            // AUTOINCREMENT crée la table interne sqlite_sequence ; elle subsiste après la suppression de la table.
            connection.Execute("CREATE TABLE test_temporaire (id INTEGER PRIMARY KEY AUTOINCREMENT)");
            connection.Execute("DROP TABLE test_temporaire");
            Assert.Equal(1, connection.Scalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'sqlite_sequence'"));
        }

        var runner = new MigrationRunner(ThreeMigrations());

        var inspection = runner.Inspect(temp.Database);
        var result = runner.Migrate(temp.Database);

        Assert.False(inspection.HasUserObjects);
        Assert.False(inspection.IsUnrecognized);
        Assert.Equal(MigrationStatus.Migrated, result.Status);
        Assert.Equal(3, ReadUserVersion(temp.Database));
    }

    [Fact]
    public void Les_cles_etrangeres_restent_actives_pendant_et_apres_les_migrations()
    {
        using var temp = new TemporaryDatabase();
        var all = ThreeMigrations();
        Migration[] violating = [all[0], M(2, "CREATE TABLE test_c (id INTEGER PRIMARY KEY, a_id INTEGER NOT NULL REFERENCES test_a(id)); INSERT INTO test_c (id, a_id) VALUES (1, 999);")];

        var failed = new MigrationRunner(violating).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Failed, failed.Status);
        var error = Assert.IsType<SqliteException>(failed.Error);
        Assert.Equal(19, error.SqliteErrorCode);
        Assert.False(Exists(temp.Database, "table", "test_c"));

        new MigrationRunner(all).Migrate(temp.Database);
        using var connection = temp.Database.OpenConnection();
        Assert.Equal(1, connection.Scalar<long>("PRAGMA foreign_keys;"));
        Assert.Throws<SqliteException>(() => connection.Execute("INSERT INTO test_b (id, a_id) VALUES (1, 999)"));
    }

    [Fact]
    public void Inspect_decrit_l_etat_sans_modifier_la_base()
    {
        using var temp = new TemporaryDatabase();
        var all = ThreeMigrations();
        new MigrationRunner(all.Take(2).ToArray()).Migrate(temp.Database);
        var hashBefore = FileHash(temp.Database.DatabasePath);

        var inspection = new MigrationRunner(all).Inspect(temp.Database);

        Assert.Equal(new MigrationInspection(2, 3, true), inspection);
        Assert.Equal(1, inspection.PendingCount);
        Assert.False(inspection.IsTooNew);
        Assert.False(inspection.IsUnrecognized);
        Assert.Equal(hashBefore, FileHash(temp.Database.DatabasePath));
        Assert.Equal(2, ReadUserVersion(temp.Database));
    }

    [Fact]
    public void Un_fichier_qui_n_est_pas_une_base_donne_un_echec_rapporte_sans_modification()
    {
        using var temp = new TemporaryDatabase();
        Directory.CreateDirectory(temp.Directory);
        File.WriteAllText(temp.Database.DatabasePath, string.Concat(Enumerable.Repeat("ceci n'est pas une base SQLite. ", 100)));
        var hashBefore = FileHash(temp.Database.DatabasePath);

        var result = new MigrationRunner(ThreeMigrations()).Migrate(temp.Database);

        Assert.Equal(MigrationStatus.Failed, result.Status);
        Assert.Null(result.FailedMigration);
        Assert.IsType<SqliteException>(result.Error);
        Assert.Empty(result.AppliedVersions);
        Assert.Equal(hashBefore, FileHash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_base_nulle_est_une_erreur_de_programmation_et_leve_une_exception()
    {
        var runner = new MigrationRunner(ThreeMigrations());

        Assert.Throws<ArgumentNullException>(() => runner.Migrate(null!));
        Assert.Throws<ArgumentNullException>(() => runner.Inspect(null!));
    }

    [Fact]
    public void Le_fichier_est_libere_apres_une_migration_reussie_ou_en_echec()
    {
        using var succeeded = new TemporaryDatabase();
        new MigrationRunner(ThreeMigrations()).Migrate(succeeded.Database);
        File.Delete(succeeded.Database.DatabasePath);
        Assert.False(File.Exists(succeeded.Database.DatabasePath));

        using var failed = new TemporaryDatabase();
        new MigrationRunner([ThreeMigrations()[0], M(2, "INSERT INTO test_inexistante (id) VALUES (1);")]).Migrate(failed.Database);
        File.Delete(failed.Database.DatabasePath);
        Assert.False(File.Exists(failed.Database.DatabasePath));
    }

    [Fact]
    public async Task Deux_executions_simultanees_appliquent_chaque_migration_une_seule_fois()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var temp = new TemporaryDatabase();
            var catalog = ThreeMigrations();
            using var start = new ManualResetEventSlim(initialState: false);

            var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
            {
                var database = new SqliteDatabase(temp.Location);
                var runner = new MigrationRunner(catalog);
                start.Wait();
                return runner.Migrate(database);
            })).ToArray();
            start.Set();
            var results = await Task.WhenAll(tasks);

            Assert.All(results, result => Assert.True(
                result.Status is MigrationStatus.Migrated or MigrationStatus.UpToDate,
                $"Statut inattendu : {result.Status} ({result.Error?.Message})"));
            Assert.Equal(new[] { 1, 2, 3 }, results.SelectMany(result => result.AppliedVersions).Order().ToArray());
            Assert.All(results, result => Assert.Equal(3, result.FinalVersion));
            Assert.Equal(3, ReadUserVersion(temp.Database));
            Assert.True(Exists(temp.Database, "table", "test_b"));
        }
    }
}
