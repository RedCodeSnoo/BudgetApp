using System.Diagnostics;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Chaque test travaille dans sa propre TemporaryDatabase (dossier unique sous le dossier temporaire),
// supprimée à la fin du test même en cas d'échec : aucun test n'ouvre de base dans %LOCALAPPDATA%\BudgetApp.
// Les tables créées ici sont des tables de test, jamais des tables métier.
public class SqliteDatabaseTests
{
    private sealed class OriginalFailureException : Exception
    {
        public OriginalFailureException() : base("origine")
        {
        }
    }

    private static void CreateTestTable(SqliteDatabase database)
    {
        using var connection = database.OpenConnection();
        connection.Execute("CREATE TABLE test_values (id INTEGER PRIMARY KEY, value TEXT NOT NULL)");
    }

    private static long CountRows(SqliteDatabase database)
    {
        using var connection = database.OpenConnection();
        return connection.Scalar<long>("SELECT COUNT(*) FROM test_values");
    }

    [Fact]
    public void La_construction_ne_cree_aucun_fichier_ni_dossier()
    {
        using var temp = new TemporaryDatabase();

        Assert.False(Directory.Exists(temp.Directory));
        Assert.False(File.Exists(temp.Database.DatabasePath));
    }

    [Fact]
    public void Le_chemin_de_la_base_vient_de_DataLocation_et_reste_dans_le_dossier_temporaire()
    {
        using var temp = new TemporaryDatabase();

        Assert.Equal(temp.Location.DatabasePath, temp.Database.DatabasePath);
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), Path.GetFullPath(temp.Database.DatabasePath), StringComparison.OrdinalIgnoreCase);
        Assert.False(Path.GetFullPath(temp.Database.DatabasePath).StartsWith(
            Path.GetFullPath(DataLocation.Default.RootDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Une_localisation_nulle_est_refusee()
    {
        Assert.Throws<ArgumentNullException>(() => new SqliteDatabase(null!));
    }

    [Fact]
    public void L_ouverture_cree_le_dossier_temporaire_absent_et_la_connexion_est_ouverte()
    {
        using var temp = new TemporaryDatabase();
        Assert.False(Directory.Exists(temp.Directory));

        using var connection = temp.Database.OpenConnection();

        Assert.Equal(System.Data.ConnectionState.Open, connection.State);
        Assert.True(Directory.Exists(temp.Directory));
    }

    [Fact]
    public void Les_cles_etrangeres_sont_actives_sur_chaque_connexion()
    {
        using var temp = new TemporaryDatabase();

        for (var i = 0; i < 3; i++)
        {
            using var connection = temp.Database.OpenConnection();
            Assert.Equal(1, connection.Scalar<long>("PRAGMA foreign_keys;"));
        }
    }

    [Fact]
    public void Une_violation_de_cle_etrangere_est_refusee()
    {
        using var temp = new TemporaryDatabase();
        temp.Database.InTransaction((setup, _) =>
        {
            setup.Execute("CREATE TABLE test_parent (id INTEGER PRIMARY KEY)");
            setup.Execute("CREATE TABLE test_child (id INTEGER PRIMARY KEY, parent_id INTEGER NOT NULL REFERENCES test_parent(id))");
        });

        using var connection = temp.Database.OpenConnection();
        var exception = Assert.Throws<SqliteException>(() =>
            connection.Execute("INSERT INTO test_child (id, parent_id) VALUES (1, 999)"));

        Assert.Equal(19, exception.SqliteErrorCode);
        Assert.Equal(0, connection.Scalar<long>("SELECT COUNT(*) FROM test_child"));
    }

    [Fact]
    public void La_version_de_sqlite_est_lisible()
    {
        using var temp = new TemporaryDatabase();
        using var connection = temp.Database.OpenConnection();

        var version = connection.Scalar<string>("SELECT sqlite_version();");

        Assert.True(Version.TryParse(version, out var parsed));
        Assert.True(parsed!.Major >= 3);
    }

    [Fact]
    public void Le_journal_est_celui_par_defaut_sans_WAL_et_synchronous_est_FULL()
    {
        using var temp = new TemporaryDatabase();
        using var connection = temp.Database.OpenConnection();

        Assert.Equal("delete", connection.Scalar<string>("PRAGMA journal_mode;"));
        Assert.Equal(2, connection.Scalar<long>("PRAGMA synchronous;"));
    }

    [Fact]
    public void Le_delai_par_defaut_est_de_cinq_secondes_et_transmis_a_sqlite()
    {
        using var temp = new TemporaryDatabase();

        Assert.Equal(TimeSpan.FromSeconds(5), SqliteDatabase.DefaultTimeout);
        Assert.Equal(TimeSpan.FromSeconds(5), temp.Database.Timeout);

        using var connection = temp.Database.OpenConnection();
        Assert.Equal(5000, connection.Scalar<long>("PRAGMA busy_timeout;"));
    }

    [Fact]
    public void Un_delai_personnalise_est_conserve_et_transmis_a_sqlite()
    {
        using var temp = new TemporaryDatabase();
        var database = new SqliteDatabase(temp.Location, TimeSpan.FromMilliseconds(1500));

        Assert.Equal(TimeSpan.FromMilliseconds(1500), database.Timeout);

        using var connection = database.OpenConnection();
        Assert.Equal(1500, connection.Scalar<long>("PRAGMA busy_timeout;"));
    }

    [Theory]
    [InlineData(5000, 5)]
    [InlineData(1500, 2)]
    [InlineData(1000, 1)]
    [InlineData(200, 1)]
    public void Le_delai_de_commande_du_pilote_est_arrondi_a_la_seconde_superieure(double milliseconds, int expectedSeconds)
    {
        using var temp = new TemporaryDatabase();
        var database = new SqliteDatabase(temp.Location, TimeSpan.FromMilliseconds(milliseconds));

        using var connection = database.OpenConnection();
        using var command = connection.CreateCommand();

        Assert.Equal(expectedSeconds, command.CommandTimeout);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-5000)]
    public void Un_delai_nul_ou_negatif_est_refuse(double milliseconds)
    {
        using var temp = new TemporaryDatabase();

        Assert.Throws<ArgumentOutOfRangeException>(
            () => new SqliteDatabase(temp.Location, TimeSpan.FromMilliseconds(milliseconds)));
    }

    [Fact]
    public void Une_base_verrouillee_echoue_apres_le_delai_court_sans_attendre_indefiniment()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        using var holder = temp.Database.OpenConnection();
        using var holderTransaction = holder.BeginTransaction(deferred: false);

        var contender = new SqliteDatabase(temp.Location, TimeSpan.FromSeconds(1));
        var stopwatch = Stopwatch.StartNew();
        var exception = Assert.Throws<SqliteException>(() =>
            contender.InTransaction((connection, _) =>
                connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')")));
        stopwatch.Stop();

        Assert.Equal(5, exception.SqliteErrorCode);
        Assert.InRange(stopwatch.ElapsedMilliseconds, 500, 5000);
    }

    [Fact]
    public void Une_transaction_reussie_est_validee()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        temp.Database.InTransaction((connection, _) =>
        {
            connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')");
            connection.Execute("INSERT INTO test_values (id, value) VALUES (2, 'b')");
        });

        Assert.Equal(2, CountRows(temp.Database));
    }

    [Fact]
    public void Une_transaction_en_echec_annule_tout_et_relance_l_exception_d_origine()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        var exception = Assert.Throws<OriginalFailureException>(() =>
            temp.Database.InTransaction((work, _) =>
            {
                work.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')");
                work.Execute("CREATE TABLE test_ghost (id INTEGER)");
                throw new OriginalFailureException();
            }));

        Assert.Equal("origine", exception.Message);
        Assert.Equal(0, CountRows(temp.Database));

        using var connection = temp.Database.OpenConnection();
        Assert.Equal(0, connection.Scalar<long>("SELECT COUNT(*) FROM sqlite_master WHERE name = 'test_ghost'"));
    }

    [Fact]
    public void Une_erreur_sqlite_dans_la_transaction_annule_tout_et_remonte_telle_quelle()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        var exception = Assert.Throws<SqliteException>(() =>
            temp.Database.InTransaction((connection, _) =>
            {
                connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')");
                connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'doublon')");
            }));

        Assert.Equal(19, exception.SqliteErrorCode);
        Assert.Equal(0, CountRows(temp.Database));
    }

    [Fact]
    public void L_exception_d_origine_est_conservee_si_l_annulation_echoue()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        // La transaction est annulée par le travail lui-même : l'annulation faite ensuite par InTransaction échoue
        // (transaction déjà terminée), mais c'est bien l'exception d'origine qui doit remonter.
        var exception = Assert.Throws<OriginalFailureException>(() =>
            temp.Database.InTransaction((connection, transaction) =>
            {
                connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')");
                transaction.Rollback();
                throw new OriginalFailureException();
            }));

        Assert.Equal("origine", exception.Message);
        Assert.Equal(0, CountRows(temp.Database));
    }

    [Fact]
    public void InTransaction_generique_retourne_la_valeur_du_travail_apres_validation()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        var result = temp.Database.InTransaction((connection, _) =>
        {
            connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')");
            return connection.Scalar<long>("SELECT COUNT(*) FROM test_values") + 41;
        });

        Assert.Equal(42, result);
        Assert.Equal(1, CountRows(temp.Database));
    }

    [Fact]
    public void Un_travail_nul_est_refuse()
    {
        using var temp = new TemporaryDatabase();

        Assert.Throws<ArgumentNullException>(() => temp.Database.InTransaction((Action<SqliteConnection, SqliteTransaction>)null!));
        Assert.Throws<ArgumentNullException>(() => temp.Database.InTransaction((Func<SqliteConnection, SqliteTransaction, int>)null!));
    }

    [Fact]
    public void Le_fichier_peut_etre_supprime_immediatement_apres_la_fermeture_de_la_connexion()
    {
        using var temp = new TemporaryDatabase();

        using (var connection = temp.Database.OpenConnection())
        {
            connection.Execute("CREATE TABLE test_values (id INTEGER PRIMARY KEY, value TEXT NOT NULL)");
            connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')");
        }

        File.Delete(temp.Database.DatabasePath);

        Assert.False(File.Exists(temp.Database.DatabasePath));
    }

    [Fact]
    public void Le_fichier_peut_etre_supprime_immediatement_apres_une_transaction_reussie_ou_en_echec()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        temp.Database.InTransaction((connection, _) => connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')"));
        Assert.Throws<OriginalFailureException>(() =>
            temp.Database.InTransaction((connection, _) => throw new OriginalFailureException()));

        File.Delete(temp.Database.DatabasePath);

        Assert.False(File.Exists(temp.Database.DatabasePath));
    }

    [Fact]
    public void Les_donnees_persistent_apres_fermeture_et_reouverture_par_une_autre_instance()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);
        temp.Database.InTransaction((writer, _) =>
            writer.Execute("INSERT INTO test_values (id, value) VALUES (1, 'conservé')"));

        var reopened = new SqliteDatabase(new DataLocation(temp.Directory));
        using var connection = reopened.OpenConnection();

        Assert.Equal("conservé", connection.Scalar<string>("SELECT value FROM test_values WHERE id = 1"));
    }

    [Fact]
    public void Le_dossier_temporaire_est_supprime_a_la_fin_du_test_meme_apres_usage()
    {
        string directory;

        using (var temp = new TemporaryDatabase())
        {
            directory = temp.Directory;
            CreateTestTable(temp.Database);
            temp.Database.InTransaction((connection, _) =>
                connection.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')"));
            Assert.True(Directory.Exists(directory));
        }

        Assert.False(Directory.Exists(directory));
    }

    // ---- Ouverture en lecture seule (phase 4.3)

    [Fact]
    public void L_ouverture_en_lecture_seule_d_une_base_absente_echoue_sans_rien_creer()
    {
        using var temp = new TemporaryDatabase();

        var exception = Assert.Throws<SqliteException>(() => temp.Database.OpenReadOnlyConnection());

        Assert.Equal(14, exception.SqliteErrorCode);
        Assert.False(Directory.Exists(temp.Directory));
        Assert.False(File.Exists(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_connexion_en_lecture_seule_lit_les_donnees_et_refuse_toute_ecriture()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);
        temp.Database.InTransaction((writer, _) => writer.Execute("INSERT INTO test_values (id, value) VALUES (1, 'a')"));

        using var connection = temp.Database.OpenReadOnlyConnection();

        Assert.Equal("a", connection.Scalar<string>("SELECT value FROM test_values WHERE id = 1"));
        var exception = Assert.Throws<SqliteException>(() =>
            connection.Execute("INSERT INTO test_values (id, value) VALUES (2, 'b')"));
        Assert.Equal(8, exception.SqliteErrorCode);
        Assert.Equal(1, CountRows(temp.Database));
    }

    [Fact]
    public void La_connexion_en_lecture_seule_applique_les_memes_reglages()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        using var connection = temp.Database.OpenReadOnlyConnection();

        Assert.Equal(1, connection.Scalar<long>("PRAGMA foreign_keys;"));
        Assert.Equal(2, connection.Scalar<long>("PRAGMA synchronous;"));
        Assert.Equal(5000, connection.Scalar<long>("PRAGMA busy_timeout;"));
    }

    [Fact]
    public void Un_fichier_vide_s_ouvre_en_lecture_seule_comme_une_base_sans_objet_et_reste_vide()
    {
        using var temp = new TemporaryDatabase();
        Directory.CreateDirectory(temp.Directory);
        File.WriteAllBytes(temp.Database.DatabasePath, []);

        using (var connection = temp.Database.OpenReadOnlyConnection())
        {
            Assert.Equal(0, connection.Scalar<long>("PRAGMA user_version;"));
            Assert.Equal(0, connection.Scalar<long>("SELECT COUNT(*) FROM sqlite_master"));
        }

        Assert.Equal(0, new FileInfo(temp.Database.DatabasePath).Length);
    }

    [Fact]
    public void Le_fichier_est_libere_apres_la_fermeture_d_une_connexion_en_lecture_seule()
    {
        using var temp = new TemporaryDatabase();
        CreateTestTable(temp.Database);

        using (var connection = temp.Database.OpenReadOnlyConnection())
            Assert.Equal(0, connection.Scalar<long>("SELECT COUNT(*) FROM test_values"));

        File.Delete(temp.Database.DatabasePath);

        Assert.False(File.Exists(temp.Database.DatabasePath));
    }
}
