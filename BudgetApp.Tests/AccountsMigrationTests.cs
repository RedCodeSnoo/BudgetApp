using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Protège le schéma de la migration 1 (comptes et types de comptes) en écrivant directement en SQL :
// les contraintes de la base doivent tenir même si le code qui l'écrit se trompe.
public class AccountsMigrationTests
{
    private const string ValidDate = "2026-11-03";

    private static void InsertType(SqliteConnection connection, long id, string name, string key) =>
        connection.Execute(
            "INSERT INTO account_types (id, name, name_key) VALUES ($id, $name, $key)",
            ("$id", id), ("$name", name), ("$key", key));

    private static void InsertAccount(
        SqliteConnection connection,
        long id,
        string name,
        string key,
        long typeId = 1,
        object? initial = null,
        string createdOn = ValidDate,
        long isArchived = 0,
        object? limit = null)
    {
        connection.Execute(
            """
            INSERT INTO accounts (id, name, name_key, type_id, initial_balance_cents, created_on, is_archived, color_key, icon_key, overdraft_limit_cents)
            VALUES ($id, $name, $key, $typeId, $initial, $createdOn, $archived, 'blue', NULL, $limit)
            """,
            ("$id", id), ("$name", name), ("$key", key), ("$typeId", typeId),
            ("$initial", initial ?? 0L), ("$createdOn", createdOn), ("$archived", isArchived), ("$limit", limit ?? DBNull.Value));
    }

    private static SqliteConnection OpenWithOneType(AccountsDatabase db)
    {
        var connection = db.Database.OpenConnection();
        InsertType(connection, 1, "Courant", "COURANT");
        return connection;
    }

    // ---- Structure

    [Fact]
    public void La_migration_1_cree_les_deux_tables_et_le_catalogue_complet_passe_la_version_a_la_derniere()
    {
        using var db = new AccountsDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Equal(BudgetApp.Infrastructure.Persistence.Migrations.ProductionMigrations.All.Count, connection.Scalar<long>("PRAGMA user_version"));
        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'accounts'"));
        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'account_types'"));
        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'index' AND name = 'accounts_type_id'"));
    }

    [Fact]
    public void Les_colonnes_de_la_table_accounts_sont_celles_du_schema_valide()
    {
        using var db = new AccountsDatabase();
        using var connection = db.Database.OpenConnection();

        var columns = ReadColumns(connection, "accounts");

        Assert.Equal(
            new[]
            {
                "id:INTEGER", "name:TEXT", "name_key:TEXT", "type_id:INTEGER", "initial_balance_cents:INTEGER",
                "created_on:TEXT", "is_archived:INTEGER", "color_key:TEXT", "icon_key:TEXT", "overdraft_limit_cents:INTEGER",
            },
            columns);
    }

    [Fact]
    public void Les_colonnes_de_la_table_account_types_sont_celles_du_schema_valide()
    {
        using var db = new AccountsDatabase();
        using var connection = db.Database.OpenConnection();

        // is_savings : ajoutée par la migration 6 (phase 12, décision D12.1).
        Assert.Equal(new[] { "id:INTEGER", "name:TEXT", "name_key:TEXT", "is_savings:INTEGER" }, ReadColumns(connection, "account_types"));
    }

    [Fact]
    public void Aucune_colonne_n_est_a_virgule_flottante()
    {
        using var db = new AccountsDatabase();
        using var connection = db.Database.OpenConnection();

        var all = ReadColumns(connection, "accounts").Concat(ReadColumns(connection, "account_types"));

        Assert.DoesNotContain(all, column => column.EndsWith(":REAL", StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> ReadColumns(SqliteConnection connection, string table)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({table})";
        using var reader = command.ExecuteReader();

        var columns = new List<string>();
        while (reader.Read())
            columns.Add($"{reader.GetString(1)}:{reader.GetString(2)}");

        return columns;
    }

    // ---- Montants : entiers uniquement

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(-1L)]
    [InlineData(0L)]
    [InlineData(long.MaxValue)]
    public void Le_solde_initial_entier_fait_l_aller_retour_exact(long cents)
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        InsertAccount(connection, 1, "A", "A", initial: cents);

        Assert.Equal(cents, connection.Scalar<long>("SELECT initial_balance_cents FROM accounts WHERE id = 1"));
        Assert.Equal("integer", connection.Scalar<string>("SELECT typeof(initial_balance_cents) FROM accounts WHERE id = 1"));
    }

    [Theory]
    [InlineData(12.5)]
    [InlineData(0.01)]
    [InlineData(-3.7)]
    public void Un_solde_initial_a_virgule_est_refuse_par_la_base(double value)
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        Assert.Throws<SqliteException>(() => InsertAccount(connection, 1, "A", "A", initial: value));
    }

    [Fact]
    public void Un_solde_initial_absent_ou_textuel_est_refuse_par_la_base()
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        Assert.Throws<SqliteException>(() =>
            connection.Execute(
                "INSERT INTO accounts (name, name_key, type_id, initial_balance_cents, created_on, color_key) VALUES ('A', 'A', 1, NULL, '2026-11-03', 'blue')"));
        Assert.Throws<SqliteException>(() => InsertAccount(connection, 1, "A", "A", initial: "douze euros"));
    }

    // ---- Limite de découvert

    [Theory]
    [InlineData(null)]
    [InlineData(0L)]
    [InlineData(20000L)]
    [InlineData(long.MaxValue)]
    public void Une_limite_de_decouvert_absente_nulle_ou_positive_est_acceptee(object? limit)
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        InsertAccount(connection, 1, "A", "A", limit: limit);

        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM accounts"));
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    [InlineData(1.5)]
    public void Une_limite_de_decouvert_negative_ou_a_virgule_est_refusee(object limit)
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        Assert.Throws<SqliteException>(() => InsertAccount(connection, 1, "A", "A", limit: limit));
    }

    // ---- Dates, état archivé, noms

    [Theory]
    [InlineData("2026-11-03")]
    [InlineData("0001-01-01")]
    [InlineData("9999-12-31")]
    public void Une_date_au_format_ISO_est_acceptee(string date)
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        InsertAccount(connection, 1, "A", "A", createdOn: date);

        Assert.Equal(date, connection.Scalar<string>("SELECT created_on FROM accounts WHERE id = 1"));
    }

    [Theory]
    [InlineData("2026-1-5")]
    [InlineData("03/11/2026")]
    [InlineData("20261103")]
    [InlineData("abcd-ef-gh")]
    [InlineData("")]
    public void Une_date_hors_format_ISO_est_refusee(string date)
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        Assert.Throws<SqliteException>(() => InsertAccount(connection, 1, "A", "A", createdOn: date));
    }

    [Fact]
    public void L_etat_archive_vaut_zero_par_defaut_et_n_accepte_que_zero_ou_un()
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        connection.Execute("INSERT INTO accounts (name, name_key, type_id, initial_balance_cents, created_on, color_key) VALUES ('A', 'A', 1, 0, '2026-11-03', 'blue')");
        InsertAccount(connection, 2, "B", "B", isArchived: 1);

        Assert.Equal(0, connection.Scalar<long>("SELECT is_archived FROM accounts WHERE name = 'A'"));
        Assert.Throws<SqliteException>(() => InsertAccount(connection, 3, "C", "C", isArchived: 2));
        Assert.Throws<SqliteException>(() => InsertAccount(connection, 4, "D", "D", isArchived: -1));
    }

    [Fact]
    public void Un_nom_vide_est_refuse_par_la_base()
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        Assert.Throws<SqliteException>(() => InsertAccount(connection, 1, "", "K"));
        Assert.Throws<SqliteException>(() => InsertType(connection, 2, "", "K2"));
    }

    // ---- Unicité et clés étrangères

    [Fact]
    public void Deux_comptes_ne_peuvent_pas_avoir_la_meme_cle_de_nom()
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);
        InsertAccount(connection, 1, "Livret A", "LIVRET A");

        Assert.Throws<SqliteException>(() => InsertAccount(connection, 2, "livret a", "LIVRET A"));
        InsertAccount(connection, 3, "Livret B", "LIVRET B");
    }

    [Fact]
    public void Deux_types_ne_peuvent_pas_avoir_la_meme_cle_de_nom()
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        Assert.Throws<SqliteException>(() => InsertType(connection, 2, "courant", "COURANT"));
        InsertType(connection, 3, "Épargne", "ÉPARGNE");
        InsertType(connection, 4, "Epargne", "EPARGNE");
    }

    [Fact]
    public void Un_compte_doit_avoir_un_type_existant()
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);

        Assert.Throws<SqliteException>(() => InsertAccount(connection, 1, "A", "A", typeId: 99));
    }

    [Fact]
    public void Un_type_utilise_ne_peut_pas_etre_supprime_meme_directement_en_SQL()
    {
        using var db = new AccountsDatabase();
        using var connection = OpenWithOneType(db);
        InsertAccount(connection, 1, "A", "A", typeId: 1);

        Assert.Throws<SqliteException>(() => connection.Execute("DELETE FROM account_types WHERE id = 1"));
        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM account_types"));

        connection.Execute("DELETE FROM accounts WHERE id = 1");
        connection.Execute("DELETE FROM account_types WHERE id = 1");
        Assert.Equal(0, connection.Scalar<long>("SELECT count(*) FROM account_types"));
    }

    // ---- Identifiants

    [Fact]
    public void Un_identifiant_supprime_n_est_jamais_reutilise()
    {
        using var db = new AccountsDatabase();
        using var connection = db.Database.OpenConnection();

        connection.Execute("INSERT INTO account_types (name, name_key) VALUES ('A', 'A')");
        var first = connection.Scalar<long>("SELECT max(id) FROM account_types");
        connection.Execute("DELETE FROM account_types WHERE id = $id", ("$id", first));
        connection.Execute("INSERT INTO account_types (name, name_key) VALUES ('B', 'B')");
        var second = connection.Scalar<long>("SELECT max(id) FROM account_types");

        Assert.True(second > first);
    }

    // ---- Ouverture protégée avec le catalogue de production

    [Fact]
    public void L_ouverture_protegee_cree_la_base_a_la_derniere_version_puis_la_trouve_prete()
    {
        using var temp = new TemporaryDatabase();
        var runner = new MigrationRunner(ProductionMigrations.All);

        var first = new DatabaseOpener(temp.Location, runner).Open();
        var second = new DatabaseOpener(temp.Location, runner).Open();

        Assert.Equal(DatabaseOpenStatus.Initialized, first.Status);
        Assert.True(first.IsUsable);
        Assert.Equal(DatabaseOpenStatus.Ready, second.Status);
        Assert.True(second.IsUsable);
        Assert.Null(first.SafetyCopyPath);
    }
}
