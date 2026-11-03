using System.Security.Cryptography;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Données de test partagées par les tests d'ouverture et de copie de sécurité (tables test_*, jamais de table métier).
internal static class StoredDatabase
{
    // Trois migrations fictives. La 1 crée deux tables (dont une au nom à espace, pour les noms à protéger par des guillemets)
    // et y insère des lignes ; la 2 dépend de la 1 ; la 3 modifie une table existante.
    public static Migration[] Catalog(int count)
    {
        Migration[] all =
        [
            new(1, "creation_a", "CREATE TABLE test_a (id INTEGER PRIMARY KEY, label TEXT NOT NULL); " +
                "INSERT INTO test_a (id, label) VALUES (1, 'un'), (2, 'deux'); " +
                "CREATE TABLE \"test table\" (id INTEGER PRIMARY KEY); " +
                "INSERT INTO \"test table\" (id) VALUES (1), (2), (3);"),
            new(2, "creation_b", "CREATE TABLE test_b (id INTEGER PRIMARY KEY, a_id INTEGER NOT NULL REFERENCES test_a(id)); " +
                "CREATE INDEX test_b_a_id ON test_b(a_id); " +
                "INSERT INTO test_b (id, a_id) VALUES (1, 1);"),
            new(3, "ajout_colonne", "ALTER TABLE test_a ADD COLUMN note TEXT;"),
        ];

        return all.Take(count).ToArray();
    }

    // Crée la base à la version donnée avec le catalogue de test.
    public static void Seed(TemporaryDatabase temp, int version)
    {
        var result = new MigrationRunner(Catalog(version)).Migrate(temp.Database);
        Assert.Equal(MigrationStatus.Migrated, result.Status);
        Assert.Equal(version, result.FinalVersion);
    }

    public static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    public static SqliteConnection OpenReadOnly(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    public static long Scalar(string path, string sql)
    {
        using var connection = OpenReadOnly(path);
        return connection.Scalar<long>(sql);
    }

    public static string[] Files(string directory, string pattern) =>
        Directory.Exists(directory) ? Directory.GetFiles(directory, pattern) : [];
}

// Tous ces tests travaillent dans une TemporaryDatabase : aucun n'ouvre ou ne modifie %LOCALAPPDATA%\BudgetApp.
public class DatabaseOpenerTests
{
    private static DatabaseOpener OpenerFor(TemporaryDatabase temp, Migration[] catalog, TimeSpan? timeout = null) =>
        new(temp.Location, new MigrationRunner(catalog), timeout);

    private static void CorruptDataPages(string path)
    {
        var bytes = File.ReadAllBytes(path);
        for (var i = 8192; i < Math.Min(bytes.Length, 8192 + 4096 * 3); i++)
            bytes[i] = 0xFF;
        File.WriteAllBytes(path, bytes);
    }

    private static void AddManyRows(TemporaryDatabase temp)
    {
        temp.Database.InTransaction((connection, _) => connection.Execute(
            "WITH RECURSIVE c(x) AS (SELECT 3 UNION ALL SELECT x + 1 FROM c WHERE x < 800) " +
            "INSERT INTO test_a (id, label) SELECT x, printf('%0100d', x) FROM c;"));
    }

    // ---- Fichier absent ou vide

    [Fact]
    public void Une_base_absente_avec_un_catalogue_vide_est_prete_et_rien_n_est_cree()
    {
        using var temp = new TemporaryDatabase();

        var result = OpenerFor(temp, []).Open();

        Assert.Equal(DatabaseOpenStatus.Ready, result.Status);
        Assert.Null(result.SafetyCopyPath);
        Assert.Null(result.Error);
        Assert.False(Directory.Exists(temp.Directory));
        Assert.False(File.Exists(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_base_absente_avec_des_migrations_est_initialisee_sans_copie_de_securite()
    {
        using var temp = new TemporaryDatabase();

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Initialized, result.Status);
        Assert.Equal(MigrationStatus.Migrated, result.Migration!.Status);
        Assert.Null(result.SafetyCopyPath);
        Assert.Null(result.Error);
        Assert.Equal(3, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Un_fichier_vide_avec_un_catalogue_vide_reste_vide_et_est_pret()
    {
        using var temp = new TemporaryDatabase();
        Directory.CreateDirectory(temp.Directory);
        File.WriteAllBytes(temp.Database.DatabasePath, []);

        var result = OpenerFor(temp, []).Open();

        Assert.Equal(DatabaseOpenStatus.Ready, result.Status);
        Assert.Equal(0, new FileInfo(temp.Database.DatabasePath).Length);
        Assert.Empty(StoredDatabase.Files(temp.Directory, "*journal*"));
    }

    [Fact]
    public void Un_fichier_vide_avec_des_migrations_est_initialise_sans_copie_de_securite()
    {
        using var temp = new TemporaryDatabase();
        Directory.CreateDirectory(temp.Directory);
        File.WriteAllBytes(temp.Database.DatabasePath, []);

        var result = OpenerFor(temp, StoredDatabase.Catalog(2)).Open();

        Assert.Equal(DatabaseOpenStatus.Initialized, result.Status);
        Assert.Equal(2, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_base_sqlite_valide_de_version_0_sans_objet_est_initialisee_sans_copie_de_securite()
    {
        using var temp = new TemporaryDatabase();
        using (var connection = temp.Database.OpenConnection())
        {
            connection.Execute("CREATE TABLE test_temporaire (id INTEGER)");
            connection.Execute("DROP TABLE test_temporaire");
        }

        var result = OpenerFor(temp, StoredDatabase.Catalog(2)).Open();

        Assert.Equal(DatabaseOpenStatus.Initialized, result.Status);
        Assert.Null(result.SafetyCopyPath);
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Un_echec_pendant_l_initialisation_est_rapporte_et_ne_laisse_aucune_table()
    {
        using var temp = new TemporaryDatabase();
        Migration[] catalog = [new(1, "cassee", "CREATE TABLE test_a (id INTEGER); INSERT INTO test_inexistante (id) VALUES (1);")];

        var result = OpenerFor(temp, catalog).Open();

        Assert.Equal(DatabaseOpenStatus.MigrationFailed, result.Status);
        Assert.IsType<SqliteException>(result.Error);
        Assert.Equal(1, result.Migration!.FailedMigration!.Version);
        Assert.Null(result.SafetyCopyPath);
        Assert.Equal(0, StoredDatabase.Scalar(temp.Database.DatabasePath, "SELECT COUNT(*) FROM sqlite_master"));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    // ---- Fichiers non reconnus, trop récents, corrompus

    [Fact]
    public void Un_fichier_qui_n_est_pas_une_base_sqlite_est_refuse_sans_aucune_modification()
    {
        using var temp = new TemporaryDatabase();
        Directory.CreateDirectory(temp.Directory);
        File.WriteAllText(temp.Database.DatabasePath, string.Concat(Enumerable.Repeat("ceci n'est pas une base SQLite. ", 100)));
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Unrecognized, result.Status);
        Assert.Null(result.Migration);
        Assert.Null(result.SafetyCopyPath);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
        Assert.Empty(StoredDatabase.Files(temp.Directory, "*journal*"));
    }

    [Fact]
    public void Un_fichier_court_qui_ressemble_a_peine_a_une_base_est_refuse()
    {
        using var temp = new TemporaryDatabase();
        Directory.CreateDirectory(temp.Directory);
        File.WriteAllText(temp.Database.DatabasePath, "SQLite");
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(1)).Open();

        Assert.Equal(DatabaseOpenStatus.Unrecognized, result.Status);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_base_trop_recente_est_refusee_sans_copie_ni_modification()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 3);
        using (var connection = temp.Database.OpenConnection())
            connection.Execute("PRAGMA user_version = 9;");
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.TooNew, result.Status);
        Assert.Null(result.Migration);
        Assert.Null(result.SafetyCopyPath);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_version_negative_est_refusee_sans_copie_ni_modification()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        using (var connection = temp.Database.OpenConnection())
            connection.Execute("PRAGMA user_version = -1;");
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Unrecognized, result.Status);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_base_de_version_0_contenant_des_objets_utilisateur_est_refusee_sans_copie_ni_modification()
    {
        using var temp = new TemporaryDatabase();
        using (var connection = temp.Database.OpenConnection())
        {
            connection.Execute("CREATE TABLE test_etrangere (id INTEGER PRIMARY KEY, valeur TEXT)");
            connection.Execute("INSERT INTO test_etrangere (id, valeur) VALUES (1, 'a')");
        }

        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Unrecognized, result.Status);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_base_corrompue_est_refusee_sans_copie_ni_migration_ni_modification()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        AddManyRows(temp);
        CorruptDataPages(temp.Database.DatabasePath);
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Corrupt, result.Status);
        Assert.NotNull(result.Error);
        Assert.Null(result.Migration);
        Assert.Null(result.SafetyCopyPath);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    // ---- Erreurs d'accès

    [Fact]
    public void Une_base_verrouillee_est_inaccessible_sans_modification_puis_s_ouvre_apres_liberation()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);
        var opener = OpenerFor(temp, StoredDatabase.Catalog(3), TimeSpan.FromSeconds(1));

        DatabaseOpenResult locked;
        using (var holder = temp.Database.OpenConnection())
        {
            holder.Execute("BEGIN EXCLUSIVE;");
            locked = opener.Open();
        }

        Assert.Equal(DatabaseOpenStatus.Inaccessible, locked.Status);
        var error = Assert.IsType<SqliteException>(locked.Error);
        Assert.Equal(5, error.SqliteErrorCode);
        Assert.Null(locked.Migration);
        Assert.Null(locked.SafetyCopyPath);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));

        var afterRelease = opener.Open();

        Assert.Equal(DatabaseOpenStatus.Migrated, afterRelease.Status);
        Assert.Equal(3, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
    }

    [Fact]
    public void Un_chemin_de_base_qui_est_un_dossier_est_inaccessible_et_reste_intact()
    {
        using var temp = new TemporaryDatabase();
        Directory.CreateDirectory(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(2)).Open();

        Assert.Equal(DatabaseOpenStatus.Inaccessible, result.Status);
        Assert.IsType<IOException>(result.Error);
        Assert.True(Directory.Exists(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Un_fichier_en_lecture_seule_a_jour_est_pret_sans_ecriture()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 3);
        var path = temp.Database.DatabasePath;
        var hashBefore = StoredDatabase.Hash(path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

            Assert.Equal(DatabaseOpenStatus.Ready, result.Status);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        Assert.Equal(hashBefore, StoredDatabase.Hash(path));
    }

    [Fact]
    public void Un_fichier_en_lecture_seule_avec_migrations_en_attente_garde_sa_copie_et_echoue_proprement()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var path = temp.Database.DatabasePath;
        File.SetAttributes(path, FileAttributes.ReadOnly);
        DatabaseOpenResult result;
        try
        {
            result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        Assert.Equal(DatabaseOpenStatus.MigrationFailed, result.Status);
        Assert.NotNull(result.Error);
        Assert.NotNull(result.SafetyCopyPath);
        Assert.True(File.Exists(result.SafetyCopyPath));
        Assert.Equal(1, StoredDatabase.Scalar(path, "PRAGMA user_version;"));
        Assert.Equal(2, StoredDatabase.Scalar(path, "SELECT COUNT(*) FROM test_a"));
    }

    [Fact]
    public void Un_journal_a_rejouer_apres_un_arret_brutal_est_recupere_normalement_sans_faux_succes()
    {
        using var source = new TemporaryDatabase();
        StoredDatabase.Seed(source, 2);
        AddManyRows(source);
        using var crashed = new TemporaryDatabase();
        Directory.CreateDirectory(crashed.Directory);

        // On fabrique l'état d'une base interrompue en pleine écriture : on copie le fichier et son journal pendant qu'une
        // transaction est ouverte sur la source, dont le cache réduit force l'écriture de pages modifiées dans le fichier.
        using (var writer = source.Database.OpenConnection())
        {
            writer.Execute("PRAGMA cache_size = 2;");
            using var transaction = writer.BeginTransaction(deferred: false);
            writer.Execute("UPDATE test_a SET label = printf('%0100d', id + 1000)");
            File.Copy(source.Database.DatabasePath, crashed.Database.DatabasePath);
            File.Copy(source.Database.DatabasePath + "-journal", crashed.Database.DatabasePath + "-journal");
        }

        // Prémisse du test : une connexion en lecture seule ne peut pas ouvrir cette base (journal à rejouer).
        var premise = Assert.Throws<SqliteException>(() =>
        {
            using var readOnly = crashed.Database.OpenReadOnlyConnection();
            readOnly.Scalar<string>("PRAGMA quick_check;");
        });
        Assert.Equal(776, premise.SqliteExtendedErrorCode);
        Assert.True(File.Exists(crashed.Database.DatabasePath + "-journal"));

        var result = OpenerFor(crashed, StoredDatabase.Catalog(2)).Open();

        Assert.Equal(DatabaseOpenStatus.Ready, result.Status);
        Assert.Null(result.Error);
        Assert.False(File.Exists(crashed.Database.DatabasePath + "-journal"));
        Assert.Equal(2, StoredDatabase.Scalar(crashed.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.Equal(800, StoredDatabase.Scalar(crashed.Database.DatabasePath, "SELECT COUNT(*) FROM test_a"));
        // La transaction interrompue est annulée : les libellés sont ceux d'origine, pas ceux de la mise à jour.
        Assert.Equal(0, StoredDatabase.Scalar(crashed.Database.DatabasePath, "SELECT COUNT(*) FROM test_a WHERE id > 2 AND label <> printf('%0100d', id)"));
    }

    // ---- Copie de sécurité : ordre des opérations

    [Fact]
    public void Une_base_a_jour_est_prete_sans_copie_ni_modification()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 3);
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Ready, result.Status);
        Assert.Null(result.SafetyCopyPath);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_base_avec_migrations_en_attente_est_copiee_et_verifiee_puis_migree()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Migrated, result.Status);
        Assert.Equal(new[] { 2, 3 }, result.Migration!.AppliedVersions);
        Assert.Null(result.Error);
        Assert.Equal(Path.Combine(temp.Location.BackupDirectory, "budgetapp.avant-v1-vers-v3.db"), result.SafetyCopyPath);
        Assert.Equal(3, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.Equal(1, StoredDatabase.Scalar(result.SafetyCopyPath!, "PRAGMA user_version;"));
        Assert.Equal(2, StoredDatabase.Scalar(result.SafetyCopyPath!, "SELECT COUNT(*) FROM test_a"));
        Assert.Empty(StoredDatabase.Files(temp.Location.BackupDirectory, "*.partial"));
    }

    [Fact]
    public void La_copie_contient_l_etat_d_avant_la_migration_et_non_celui_d_apres()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        Migration[] catalog = [.. StoredDatabase.Catalog(1), new(2, "vidage", "DELETE FROM test_a;")];

        var result = OpenerFor(temp, catalog).Open();

        Assert.Equal(DatabaseOpenStatus.Migrated, result.Status);
        Assert.Equal(0, StoredDatabase.Scalar(temp.Database.DatabasePath, "SELECT COUNT(*) FROM test_a"));
        Assert.Equal(2, StoredDatabase.Scalar(result.SafetyCopyPath!, "SELECT COUNT(*) FROM test_a"));
        Assert.Equal(1, StoredDatabase.Scalar(result.SafetyCopyPath!, "PRAGMA user_version;"));
    }

    [Fact]
    public void Un_echec_de_migration_apres_la_copie_conserve_la_copie_et_laisse_la_base_coherente()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        Migration[] catalog =
        [
            .. StoredDatabase.Catalog(1),
            new(2, "cassee", "DELETE FROM test_a; INSERT INTO test_inexistante (id) VALUES (1);"),
        ];

        var result = OpenerFor(temp, catalog).Open();

        Assert.Equal(DatabaseOpenStatus.MigrationFailed, result.Status);
        Assert.IsType<SqliteException>(result.Error);
        Assert.Equal(2, result.Migration!.FailedMigration!.Version);
        Assert.NotNull(result.SafetyCopyPath);
        Assert.True(File.Exists(result.SafetyCopyPath));
        Assert.Equal(1, StoredDatabase.Scalar(result.SafetyCopyPath!, "PRAGMA user_version;"));
        Assert.Equal(2, StoredDatabase.Scalar(result.SafetyCopyPath!, "SELECT COUNT(*) FROM test_a"));
        Assert.Equal(1, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.Equal(2, StoredDatabase.Scalar(temp.Database.DatabasePath, "SELECT COUNT(*) FROM test_a"));
        Assert.Empty(StoredDatabase.Files(temp.Location.BackupDirectory, "*.partial"));
    }

    [Fact]
    public void Si_la_copie_de_securite_echoue_aucune_migration_n_est_tentee_et_la_base_est_inchangee()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        File.WriteAllText(temp.Location.BackupDirectory, "ce fichier occupe la place du dossier de sauvegardes");
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.SafetyCopyFailed, result.Status);
        Assert.IsType<IOException>(result.Error);
        Assert.Null(result.Migration);
        Assert.Null(result.SafetyCopyPath);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.Equal(1, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.Equal("ce fichier occupe la place du dossier de sauvegardes", File.ReadAllText(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_seconde_ouverture_ne_cree_aucune_nouvelle_copie()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var opener = OpenerFor(temp, StoredDatabase.Catalog(3));
        var first = opener.Open();
        var hashAfterFirst = StoredDatabase.Hash(temp.Database.DatabasePath);

        var second = opener.Open();

        Assert.Equal(DatabaseOpenStatus.Migrated, first.Status);
        Assert.Equal(DatabaseOpenStatus.Ready, second.Status);
        Assert.Null(second.SafetyCopyPath);
        Assert.Single(StoredDatabase.Files(temp.Location.BackupDirectory, "*"));
        Assert.Equal(hashAfterFirst, StoredDatabase.Hash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_copie_existante_n_est_jamais_ecrasee_lors_d_une_nouvelle_migration()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        Directory.CreateDirectory(temp.Location.BackupDirectory);
        var existing = Path.Combine(temp.Location.BackupDirectory, "budgetapp.avant-v1-vers-v3.db");
        File.WriteAllText(existing, "copie plus ancienne");

        var result = OpenerFor(temp, StoredDatabase.Catalog(3)).Open();

        Assert.Equal(DatabaseOpenStatus.Migrated, result.Status);
        Assert.Equal(Path.Combine(temp.Location.BackupDirectory, "budgetapp.avant-v1-vers-v3-2.db"), result.SafetyCopyPath);
        Assert.Equal("copie plus ancienne", File.ReadAllText(existing));
    }

    // ---- Garde-fous généraux

    [Fact]
    public void Les_arguments_nuls_et_un_delai_invalide_sont_des_erreurs_de_programmation()
    {
        using var temp = new TemporaryDatabase();
        var runner = new MigrationRunner([]);

        Assert.Throws<ArgumentNullException>(() => new DatabaseOpener(null!, runner));
        Assert.Throws<ArgumentNullException>(() => new DatabaseOpener(temp.Location, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DatabaseOpener(temp.Location, runner, TimeSpan.Zero));
    }

    [Fact]
    public void L_ouvreur_travaille_uniquement_dans_le_dossier_temporaire_et_ne_touche_pas_au_dossier_reel()
    {
        var real = DataLocation.Default;
        var before = (Directory.Exists(real.RootDirectory), File.Exists(real.DatabasePath), Directory.Exists(real.BackupDirectory));

        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var opener = OpenerFor(temp, StoredDatabase.Catalog(3));
        var result = opener.Open();

        var after = (Directory.Exists(real.RootDirectory), File.Exists(real.DatabasePath), Directory.Exists(real.BackupDirectory));
        Assert.Equal(DatabaseOpenStatus.Migrated, result.Status);
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(opener.Database.DatabasePath), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(result.SafetyCopyPath!), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, after);
    }

    [Fact]
    public void Le_fichier_est_libere_apres_l_ouverture_reussie_ou_en_echec()
    {
        using var succeeded = new TemporaryDatabase();
        StoredDatabase.Seed(succeeded, 1);
        OpenerFor(succeeded, StoredDatabase.Catalog(3)).Open();
        File.Delete(succeeded.Database.DatabasePath);
        Assert.False(File.Exists(succeeded.Database.DatabasePath));

        using var failed = new TemporaryDatabase();
        StoredDatabase.Seed(failed, 1);
        Migration[] broken = [.. StoredDatabase.Catalog(1), new(2, "cassee", "INSERT INTO test_inexistante (id) VALUES (1);")];
        OpenerFor(failed, broken).Open();
        File.Delete(failed.Database.DatabasePath);
        Assert.False(File.Exists(failed.Database.DatabasePath));
    }
}
