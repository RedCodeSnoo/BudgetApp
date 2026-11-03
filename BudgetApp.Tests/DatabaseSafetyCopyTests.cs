using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Tests de la copie de sécurité faite avant une migration. Tous travaillent dans une TemporaryDatabase.
public class DatabaseSafetyCopyTests
{
    private static DatabaseSafetyCopy CopierFor(TemporaryDatabase temp) => new(temp.Database, temp.Location);

    private static string[] SchemaOf(string path)
    {
        using var connection = StoredDatabase.OpenReadOnly(path);
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT type || '|' || name || '|' || ifnull(sql, '') FROM sqlite_master WHERE name NOT LIKE 'sqlite\\_%' ESCAPE '\\' ORDER BY type, name";
        using var reader = command.ExecuteReader();
        var rows = new List<string>();
        while (reader.Read())
            rows.Add(reader.GetString(0));
        return rows.ToArray();
    }

    [Fact]
    public void La_copie_est_creee_sous_le_nom_attendu_et_reproduit_version_schema_et_donnees()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        temp.Database.InTransaction((connection, _) =>
            connection.Execute("INSERT INTO test_a (id, label) VALUES (3, 'trois'); INSERT INTO test_b (id, a_id) VALUES (2, 3);"));

        var result = CopierFor(temp).CreateBeforeMigration(2, 3);

        Assert.Null(result.Error);
        Assert.Equal(Path.Combine(temp.Location.BackupDirectory, "budgetapp.avant-v2-vers-v3.db"), result.Path);
        Assert.True(File.Exists(result.Path));
        Assert.Equal(2, StoredDatabase.Scalar(result.Path!, "PRAGMA user_version;"));
        Assert.Equal(SchemaOf(temp.Database.DatabasePath), SchemaOf(result.Path!));
        Assert.Equal(3, StoredDatabase.Scalar(result.Path!, "SELECT COUNT(*) FROM test_a"));
        Assert.Equal(2, StoredDatabase.Scalar(result.Path!, "SELECT COUNT(*) FROM test_b"));
        Assert.Equal(3, StoredDatabase.Scalar(result.Path!, "SELECT COUNT(*) FROM \"test table\""));

        using var connection = StoredDatabase.OpenReadOnly(result.Path!);
        Assert.Equal("ok", connection.Scalar<string>("PRAGMA quick_check;"));
    }

    [Fact]
    public void La_base_d_origine_est_inchangee_et_aucun_fichier_partial_ne_subsiste_apres_un_succes()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = CopierFor(temp).CreateBeforeMigration(2, 3);

        Assert.Null(result.Error);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.Empty(StoredDatabase.Files(temp.Location.BackupDirectory, "*.partial"));
        Assert.Single(StoredDatabase.Files(temp.Location.BackupDirectory, "*"));
    }

    [Fact]
    public void Le_dossier_de_sauvegardes_n_est_cree_qu_au_moment_de_la_copie()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var copier = CopierFor(temp);
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));

        copier.CreateBeforeMigration(1, 2);

        Assert.True(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_copie_existante_n_est_jamais_ecrasee_les_suivantes_prennent_un_suffixe()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        Directory.CreateDirectory(temp.Location.BackupDirectory);
        var existing = Path.Combine(temp.Location.BackupDirectory, "budgetapp.avant-v2-vers-v3.db");
        File.WriteAllText(existing, "contenu d'une copie plus ancienne");
        var hashExisting = StoredDatabase.Hash(existing);
        var copier = CopierFor(temp);

        var second = copier.CreateBeforeMigration(2, 3);
        var third = copier.CreateBeforeMigration(2, 3);

        Assert.Equal(Path.Combine(temp.Location.BackupDirectory, "budgetapp.avant-v2-vers-v3-2.db"), second.Path);
        Assert.Equal(Path.Combine(temp.Location.BackupDirectory, "budgetapp.avant-v2-vers-v3-3.db"), third.Path);
        Assert.Equal(hashExisting, StoredDatabase.Hash(existing));
        Assert.Equal(2, StoredDatabase.Scalar(second.Path!, "PRAGMA user_version;"));
        Assert.Equal(2, StoredDatabase.Scalar(third.Path!, "PRAGMA user_version;"));
        Assert.Equal(3, StoredDatabase.Files(temp.Location.BackupDirectory, "*").Length);
        Assert.Empty(StoredDatabase.Files(temp.Location.BackupDirectory, "*.partial"));
    }

    [Fact]
    public void Un_echec_de_creation_du_dossier_est_rapporte_sans_copie_et_sans_toucher_a_la_base()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        File.WriteAllText(temp.Location.BackupDirectory, "occupe");
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var result = CopierFor(temp).CreateBeforeMigration(1, 2);

        Assert.Null(result.Path);
        Assert.IsType<IOException>(result.Error);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.Equal("occupe", File.ReadAllText(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_copie_qui_ne_correspond_pas_a_la_version_attendue_est_rejetee_et_son_fichier_partial_supprime()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        // La base est en version 2 : demander une copie « avant la version 1 » doit échouer à la vérification.
        var result = CopierFor(temp).CreateBeforeMigration(1, 3);

        Assert.Null(result.Path);
        var error = Assert.IsType<InvalidDataException>(result.Error);
        Assert.Contains("version", error.Message);
        Assert.Empty(StoredDatabase.Files(temp.Location.BackupDirectory, "*"));
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Une_base_source_absente_donne_une_erreur_sans_rien_creer()
    {
        using var temp = new TemporaryDatabase();

        var result = CopierFor(temp).CreateBeforeMigration(1, 2);

        Assert.Null(result.Path);
        var error = Assert.IsType<SqliteException>(result.Error);
        Assert.Equal(14, error.SqliteErrorCode);
        Assert.False(File.Exists(temp.Database.DatabasePath));
        Assert.Empty(StoredDatabase.Files(temp.Location.BackupDirectory, "*"));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    public void Des_versions_incoherentes_sont_des_erreurs_de_programmation(int from, int to)
    {
        using var temp = new TemporaryDatabase();

        Assert.Throws<ArgumentOutOfRangeException>(() => CopierFor(temp).CreateBeforeMigration(from, to));
    }

    [Fact]
    public void Les_arguments_nuls_sont_refuses()
    {
        using var temp = new TemporaryDatabase();

        Assert.Throws<ArgumentNullException>(() => new DatabaseSafetyCopy(null!, temp.Location));
        Assert.Throws<ArgumentNullException>(() => new DatabaseSafetyCopy(temp.Database, null!));
    }

    [Fact]
    public void Le_fichier_source_et_la_copie_sont_liberes_apres_l_operation()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);

        var result = CopierFor(temp).CreateBeforeMigration(1, 2);

        File.Delete(result.Path!);
        File.Delete(temp.Database.DatabasePath);
        Assert.False(File.Exists(result.Path));
        Assert.False(File.Exists(temp.Database.DatabasePath));
    }
}
