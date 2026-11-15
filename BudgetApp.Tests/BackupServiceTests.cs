using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la sauvegarde et la restauration à la demande (phase 10, §17.1 et §17.2) : aller-retour fidèle, informations de la sauvegarde,
// copie de sécurité avant remplacement, refus des fichiers invalides, trop récents ou étrangers sans rien modifier, mise à niveau d'une
// sauvegarde ancienne. Tous les fichiers sont dans des dossiers temporaires.
public sealed class BackupServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), TemporaryDatabase.DirectoryPrefix + Guid.NewGuid().ToString("N"));

    public BackupServiceTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static BackupService Service(OperationsDatabase db) => new(db.Database, db.Location, ProductionMigrations.All);

    private string PathFor(string name) => Path.Combine(_folder, name);

    private static long Count(OperationsDatabase db, string table)
    {
        using var connection = db.Database.OpenConnection();
        return connection.Scalar<long>($"SELECT COUNT(*) FROM {table}");
    }

    [Fact]
    public void Une_sauvegarde_puis_une_restauration_retrouvent_exactement_les_donnees()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 100000);
        var category = db.NewCategory("Courses");
        db.SaveExpense(account.Id, 2500, category.Id);
        var service = Service(db);
        var file = PathFor("ma.budgetapp");

        var backup = service.CreateBackup(file, "1.0.0", new DateTime(2026, 11, 15, 10, 0, 0), "{\"IsDarkTheme\":true}");
        Assert.True(backup.IsSuccess);

        // Les données changent après la sauvegarde.
        db.SaveExpense(account.Id, 9999);
        db.NewAccount("Autre");

        var restore = service.Restore(file);

        Assert.True(restore.IsSuccess, restore.Error?.ToString());
        Assert.Equal(1, Count(db, "accounts"));
        Assert.Equal(1, Count(db, "operations"));
        Assert.Equal(2500, db.Operations.GetOperations().Single().Amount.Cents);
        Assert.Equal("{\"IsDarkTheme\":true}", restore.SettingsJson);
        Assert.Equal(0, Count(db, "sqlite_master WHERE name = 'backup_info'"));
    }

    [Fact]
    public void La_copie_de_securite_contient_les_donnees_remplacees()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var service = Service(db);
        var file = PathFor("a.budgetapp");
        service.CreateBackup(file, "1.0.0", DateTime.Now, null);
        db.SaveExpense(account.Id, 4242);

        var restore = service.Restore(file);

        Assert.NotNull(restore.SafetyCopyPath);
        Assert.Contains("avant-restauration", restore.SafetyCopyPath);
        using var copy = new SqliteConnection($"Data Source={restore.SafetyCopyPath};Mode=ReadOnly;Pooling=False");
        copy.Open();
        Assert.Equal(1L, copy.Scalar<long>("SELECT COUNT(*) FROM operations WHERE amount_cents = 4242"));
    }

    [Fact]
    public void Les_informations_de_la_sauvegarde_sont_lisibles_et_le_fichier_est_sain()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var file = PathFor("b.budgetapp");

        Service(db).CreateBackup(file, "1.2.3", new DateTime(2026, 11, 15, 9, 30, 0), null);

        var info = BackupService.ReadInfo(file)!;
        Assert.Equal("1.2.3", info["app_version"]);
        Assert.Equal("2026-11-15T09:30:00", info["created_at"]);
        Assert.Equal(ProductionMigrations.All.Count.ToString(), info["schema_version"]);
        Assert.Equal("1", info["format_version"]);
        Assert.Empty(Directory.GetFiles(_folder, "*.partial"));
    }

    [Fact]
    public void Une_sauvegarde_remplace_un_fichier_existant_choisi_par_l_utilisateur()
    {
        using var db = new OperationsDatabase();
        var file = PathFor("c.budgetapp");
        File.WriteAllText(file, "ancien contenu");

        Assert.True(Service(db).CreateBackup(file, "1.0.0", DateTime.Now, null).IsSuccess);

        Assert.NotNull(BackupService.ReadInfo(file));
    }

    [Fact]
    public void Le_nom_propose_contient_la_date()
    {
        Assert.Equal("BudgetApp-sauvegarde-2026-11-15.budgetapp", BackupService.SuggestedFileName(new DateOnly(2026, 11, 15)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ceci n'est pas une base")]
    public void Un_fichier_absent_vide_ou_texte_est_refuse_sans_rien_modifier(string? content)
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var file = PathFor("x.budgetapp");
        if (content is not null)
            File.WriteAllText(file, content);

        var restore = Service(db).Restore(file);

        Assert.Equal(RestoreStatus.NotABackup, restore.Status);
        Assert.Equal(1, Count(db, "accounts"));
        Assert.Empty(Directory.GetDirectories(db.Location.RootDirectory, "restauration-*"));
    }

    [Fact]
    public void Une_base_sqlite_etrangere_est_refusee_sans_rien_modifier()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var file = PathFor("etranger.db");
        using (var other = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            other.Open();
            other.Execute("CREATE TABLE photos (id INTEGER PRIMARY KEY, nom TEXT); INSERT INTO photos (nom) VALUES ('vacances');");
        }

        var restore = Service(db).Restore(file);

        Assert.Equal(RestoreStatus.Unrecognized, restore.Status);
        Assert.Equal(1, Count(db, "accounts"));
    }

    [Fact]
    public void Une_base_sqlite_vide_est_refusee_et_ne_remplace_pas_les_donnees_par_une_base_vide()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var file = PathFor("vide.db");
        using (var empty = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            empty.Open();
            empty.Execute("CREATE TABLE t (x INTEGER); DROP TABLE t;");
        }

        var restore = Service(db).Restore(file);

        Assert.Equal(RestoreStatus.Unrecognized, restore.Status);
        Assert.Equal(1, Count(db, "accounts"));
    }

    [Fact]
    public void Une_sauvegarde_d_une_version_plus_recente_est_refusee()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var file = PathFor("futur.budgetapp");
        Service(db).CreateBackup(file, "9.9.9", DateTime.Now, null);
        using (var connection = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            connection.Open();
            connection.Execute("PRAGMA user_version = 999;");
        }

        var restore = Service(db).Restore(file);

        Assert.Equal(RestoreStatus.TooNew, restore.Status);
        Assert.Equal(1, Count(db, "accounts"));
    }

    [Fact]
    public void Un_fichier_sqlite_endommage_est_refuse_sans_rien_modifier()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var file = PathFor("abime.budgetapp");
        Service(db).CreateBackup(file, "1.0.0", DateTime.Now, null);
        var bytes = File.ReadAllBytes(file);
        for (var i = 200; i < bytes.Length; i += 7)
            bytes[i] ^= 0x5A;
        File.WriteAllBytes(file, bytes);

        var restore = Service(db).Restore(file);

        Assert.False(restore.IsSuccess);
        Assert.Equal(1, Count(db, "accounts"));
    }

    [Fact]
    public void Une_sauvegarde_d_une_version_anterieure_est_mise_a_niveau_puis_restauree()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Actuel");
        var file = PathFor("ancienne.budgetapp");
        var oldLocation = new DataLocation(Path.Combine(_folder, "ancienne"));
        var oldDatabase = new SqliteDatabase(oldLocation);
        new MigrationRunner(ProductionMigrations.All.Take(3).ToList()).Migrate(oldDatabase);
        using (var connection = oldDatabase.OpenConnection())
        {
            connection.Execute("INSERT INTO account_types (id, name, name_key) VALUES (1, 'Courant', 'COURANT')");
            connection.Execute("INSERT INTO accounts (id, name, name_key, type_id, initial_balance_cents, created_on, is_archived, color_key) VALUES (1, 'Ancien', 'ANCIEN', 1, 500, '2026-01-01', 0, 'blue')");
        }
        SqliteConnection.ClearAllPools();
        File.Copy(oldLocation.DatabasePath, file);

        var restore = Service(db).Restore(file);

        Assert.True(restore.IsSuccess, restore.Error?.ToString());
        Assert.Equal("Ancien", db.Accounts.GetAccounts().Single().Name);
        using var after = db.Database.OpenConnection();
        Assert.Equal(ProductionMigrations.All.Count, after.Scalar<long>("PRAGMA user_version"));
        Assert.Null(restore.SettingsJson);
    }

    [Fact]
    public void Une_restauration_sur_une_installation_neuve_n_a_pas_de_copie_de_securite()
    {
        using var source = new OperationsDatabase();
        source.NewAccount("Courant");
        var file = PathFor("neuve.budgetapp");
        Service(source).CreateBackup(file, "1.0.0", DateTime.Now, null);
        var freshLocation = new DataLocation(Path.Combine(_folder, "neuve"));
        Directory.CreateDirectory(freshLocation.RootDirectory);
        var fresh = new SqliteDatabase(freshLocation);

        var restore = new BackupService(fresh, freshLocation, ProductionMigrations.All).Restore(file);

        Assert.True(restore.IsSuccess, restore.Error?.ToString());
        Assert.Null(restore.SafetyCopyPath);
        using var connection = fresh.OpenConnection();
        Assert.Equal(1L, connection.Scalar<long>("SELECT COUNT(*) FROM accounts"));
    }

    [Fact]
    public void Une_restauration_rend_les_operations_lisibles_par_les_depots()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        db.SaveTransfer(a.Id, b.Id, 1000);
        var file = PathFor("d.budgetapp");
        Service(db).CreateBackup(file, "1.0.0", DateTime.Now, null);
        db.Operations.DeleteOperation(db.Operations.GetOperations().Single().Id);

        Service(db).Restore(file);

        Assert.Equal(OperationType.Transfer, db.Operations.GetOperations().Single().Type);
    }

    [Fact]
    public void Les_arguments_invalides_levent_une_exception()
    {
        using var db = new OperationsDatabase();

        Assert.Throws<ArgumentNullException>(() => new BackupService(null!, db.Location, ProductionMigrations.All));
        Assert.Throws<ArgumentException>(() => Service(db).CreateBackup(" ", "1", DateTime.Now, null));
        Assert.Throws<ArgumentException>(() => Service(db).Restore(""));
        _ = Today;
    }
}
