using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Protège le schéma de la migration 3 (opérations) en écrivant directement en SQL : les contraintes de la base doivent tenir même si le code qui l'écrit
// se trompe (montants, types, comptes, mention « compte supprimé », catégorie, ajustement, dates). Vérifie aussi que la migration s'applique, avec copie
// de sécurité, à une base en version 2 qui contient déjà des comptes et des catégories.
public class OperationsMigrationTests
{
    private const string Date = "2026-11-04";

    // Comptes 1 et 2, catégorie 10 (dépense) créés dans la base.
    private static SqliteConnection Open(OperationsDatabase db)
    {
        var connection = db.Database.OpenConnection();
        connection.Execute("INSERT INTO account_types (id, name, name_key) VALUES (1, 'Courant', 'COURANT')");
        foreach (var id in new[] { 1, 2 })
        {
            connection.Execute(
                $"INSERT INTO accounts (id, name, name_key, type_id, initial_balance_cents, created_on, is_archived, color_key) VALUES ({id}, 'C{id}', 'C{id}', 1, 0, '{Date}', 0, 'blue')");
        }

        connection.Execute("INSERT INTO categories (id, name, name_key, kind) VALUES (10, 'Courses', 'COURSES', 0)");
        return connection;
    }

    private static void Insert(
        SqliteConnection connection,
        object? type = null,
        object? amount = null,
        object? account = null,
        object? destination = null,
        object? mark = null,
        object? category = null,
        object? observed = null,
        object? reason = null,
        string description = "Opération",
        string date = Date,
        string created = Date,
        string modified = Date,
        bool noAccount = false)
    {
        connection.Execute(
            """
            INSERT INTO operations (type, operation_date, description, amount_cents, account_id, destination_account_id, deleted_mark, category_id, observed_balance_cents, reason, created_on, modified_on)
            VALUES ($type, $date, $description, $amount, $account, $destination, $mark, $category, $observed, $reason, $created, $modified)
            """,
            ("$type", type ?? 0L),
            ("$date", date),
            ("$description", description),
            ("$amount", amount ?? 1000L),
            ("$account", noAccount ? DBNull.Value : account ?? 1L),
            ("$destination", destination ?? DBNull.Value),
            ("$mark", mark ?? 0L),
            ("$category", category ?? DBNull.Value),
            ("$observed", observed ?? DBNull.Value),
            ("$reason", reason ?? DBNull.Value),
            ("$created", created),
            ("$modified", modified));
    }

    private static List<string> ReadColumns(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(operations)";
        using var reader = command.ExecuteReader();

        var columns = new List<string>();
        while (reader.Read())
            columns.Add($"{reader.GetString(1)}:{reader.GetString(2)}");

        return columns;
    }

    // ---- Structure

    [Fact]
    public void La_migration_3_cree_la_table_les_index_et_passe_la_version_a_la_derniere()
    {
        using var db = new OperationsDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Equal(ProductionMigrations.All.Count, connection.Scalar<long>("PRAGMA user_version"));
        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'operations'"));
        Assert.Equal(4, connection.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'index' AND name LIKE 'operations_%'"));
    }

    [Fact]
    public void Les_colonnes_de_la_table_operations_sont_celles_du_schema_valide()
    {
        using var db = new OperationsDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Equal(
            new[]
            {
                "id:INTEGER", "type:INTEGER", "operation_date:TEXT", "description:TEXT", "amount_cents:INTEGER", "account_id:INTEGER",
                "destination_account_id:INTEGER", "deleted_mark:INTEGER", "category_id:INTEGER", "note:TEXT", "observed_balance_cents:INTEGER",
                "reason:TEXT", "created_on:TEXT", "modified_on:TEXT",
            },
            ReadColumns(connection));
    }

    [Fact]
    public void Aucune_colonne_n_est_a_virgule_flottante()
    {
        using var db = new OperationsDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.DoesNotContain(ReadColumns(connection), column => column.EndsWith(":REAL", StringComparison.OrdinalIgnoreCase));
    }

    // ---- Type, montant, dates, description

    [Theory]
    [InlineData(4L)]
    [InlineData(-1L)]
    public void Un_type_hors_de_zero_a_trois_est_refuse(long type)
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, type: type));
    }

    [Fact]
    public void Un_type_textuel_ou_a_virgule_est_refuse()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, type: "depense"));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 0.5));
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(2L)]
    public void Le_montant_d_une_depense_d_un_revenu_ou_d_un_virement_doit_etre_strictement_positif(long type)
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);
        var destination = type == 2 ? 2L : (object?)null;

        Insert(connection, type: type, amount: 1L, destination: destination);
        Insert(connection, type: type, amount: long.MaxValue, destination: destination);
        Assert.Throws<SqliteException>(() => Insert(connection, type: type, amount: 0L, destination: destination));
        Assert.Throws<SqliteException>(() => Insert(connection, type: type, amount: -1L, destination: destination));
    }

    [Fact]
    public void Un_ajustement_est_signe_et_non_nul()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Insert(connection, type: 3L, amount: -5000L, observed: 115000L);
        Insert(connection, type: 3L, amount: 5000L, observed: 125000L);
        Insert(connection, type: 3L, amount: long.MinValue, observed: 0L);
        Assert.Throws<SqliteException>(() => Insert(connection, type: 3L, amount: 0L, observed: 100L));
    }

    [Fact]
    public void Un_montant_a_virgule_ou_textuel_est_refuse()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, amount: 12.5));
        Assert.Throws<SqliteException>(() => Insert(connection, amount: "douze euros"));
    }

    [Theory]
    [InlineData("04/11/2026")]
    [InlineData("2026-1-4")]
    [InlineData("")]
    public void Une_date_mal_formee_est_refusee_pour_la_date_la_creation_et_la_modification(string date)
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, date: date));
        Assert.Throws<SqliteException>(() => Insert(connection, created: date));
        Assert.Throws<SqliteException>(() => Insert(connection, modified: date));
    }

    [Fact]
    public void Une_description_vide_est_refusee()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, description: ""));
    }

    // ---- Comptes et mention « compte supprimé »

    [Fact]
    public void Une_depense_un_revenu_ou_un_ajustement_exigent_un_compte_et_n_ont_pas_de_destinataire()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, type: 0L, noAccount: true));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 0L, destination: 2L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 1L, mark: 1L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 3L, amount: -5L, observed: 1L, mark: 2L));
    }

    [Fact]
    public void Un_virement_relie_deux_comptes_differents_sans_mention()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Insert(connection, type: 2L, account: 1L, destination: 2L);
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, account: 1L, destination: 1L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, account: 1L, destination: 2L, mark: 1L));
    }

    [Fact]
    public void Un_virement_dont_un_compte_est_supprime_porte_la_mention_correspondante()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Insert(connection, type: 2L, noAccount: true, destination: 2L, mark: 1L);
        Insert(connection, type: 2L, account: 1L, mark: 2L);
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, noAccount: true, destination: 2L, mark: 0L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, noAccount: true, destination: 2L, mark: 2L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, account: 1L, mark: 0L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, account: 1L, mark: 1L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, noAccount: true, mark: 1L));
    }

    [Fact]
    public void Une_mention_inconnue_est_refusee()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, mark: 3L));
        Assert.Throws<SqliteException>(() => Insert(connection, mark: -1L));
    }

    [Fact]
    public void Un_compte_ou_une_categorie_inexistants_sont_refuses_par_les_cles_etrangeres()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Assert.Throws<SqliteException>(() => Insert(connection, account: 99L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, account: 1L, destination: 99L));
        Assert.Throws<SqliteException>(() => Insert(connection, category: 99L));
    }

    // ---- Catégorie, ajustement

    [Fact]
    public void Une_categorie_n_est_permise_que_pour_une_depense_ou_un_revenu()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Insert(connection, type: 0L, category: 10L);
        Insert(connection, type: 1L, category: 10L);
        Assert.Throws<SqliteException>(() => Insert(connection, type: 2L, destination: 2L, category: 10L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 3L, amount: -1L, observed: 1L, category: 10L));
    }

    [Fact]
    public void Le_solde_constate_et_le_motif_n_existent_que_pour_un_ajustement()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);

        Insert(connection, type: 3L, amount: -1L, observed: 100L, reason: "Oubli de ticket");
        Assert.Throws<SqliteException>(() => Insert(connection, type: 3L, amount: -1L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 0L, observed: 100L));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 0L, reason: "Oubli"));
        Assert.Throws<SqliteException>(() => Insert(connection, type: 3L, amount: -1L, observed: 1.5));
    }

    // ---- Suppressions

    [Fact]
    public void Supprimer_une_categorie_rend_ses_operations_sans_categorie_sans_les_supprimer()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);
        Insert(connection, type: 0L, category: 10L);
        Insert(connection, type: 1L, category: 10L);

        connection.Execute("DELETE FROM categories WHERE id = 10");

        Assert.Equal(2, connection.Scalar<long>("SELECT count(*) FROM operations WHERE category_id IS NULL"));
        Assert.Equal(2, connection.Scalar<long>("SELECT count(*) FROM operations"));
    }

    [Fact]
    public void La_base_refuse_de_supprimer_un_compte_qui_a_une_depense_ou_un_virement_sans_mention()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);
        Insert(connection, type: 0L, account: 1L);
        Insert(connection, type: 2L, account: 2L, destination: 1L);

        Assert.Throws<SqliteException>(() => connection.Execute("DELETE FROM accounts WHERE id = 1"));

        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM accounts WHERE id = 1"));
        Assert.Equal(2, connection.Scalar<long>("SELECT count(*) FROM operations"));
    }

    [Fact]
    public void La_base_accepte_de_supprimer_un_compte_sans_operation()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);
        Insert(connection, type: 0L, account: 1L);

        connection.Execute("DELETE FROM accounts WHERE id = 2");

        Assert.Equal(0, connection.Scalar<long>("SELECT count(*) FROM accounts WHERE id = 2"));
    }

    [Fact]
    public void Un_identifiant_supprime_n_est_jamais_reattribue()
    {
        using var db = new OperationsDatabase();
        using var connection = Open(db);
        Insert(connection);
        var first = connection.Scalar<long>("SELECT max(id) FROM operations");
        connection.Execute("DELETE FROM operations");
        Insert(connection);

        Assert.True(connection.Scalar<long>("SELECT max(id) FROM operations") > first);
    }

    // ---- Application de la migration à une base existante

    [Fact]
    public void Une_base_en_version_2_avec_des_comptes_et_des_categories_recoit_la_migration_3_apres_une_copie_de_securite()
    {
        using var temp = new TemporaryDatabase();
        var versionTwo = new MigrationRunner(ProductionMigrations.All.Take(2).ToList());
        Assert.Equal(DatabaseOpenStatus.Initialized, new DatabaseOpener(temp.Location, versionTwo).Open().Status);

        using (var connection = temp.Database.OpenConnection())
        {
            connection.Execute("INSERT INTO account_types (id, name, name_key) VALUES (1, 'Courant', 'COURANT')");
            connection.Execute(
                "INSERT INTO accounts (id, name, name_key, type_id, initial_balance_cents, created_on, is_archived, color_key) VALUES (1, 'Compte courant', 'COMPTE COURANT', 1, 12345, '2026-11-03', 0, 'blue')");
            connection.Execute("INSERT INTO categories (id, name, name_key, kind) VALUES (1, 'Courses', 'COURSES', 0)");
        }

        var migrated = new DatabaseOpener(temp.Location, new MigrationRunner(ProductionMigrations.All)).Open();

        Assert.Equal(DatabaseOpenStatus.Migrated, migrated.Status);
        Assert.NotNull(migrated.SafetyCopyPath);
        Assert.True(File.Exists(migrated.SafetyCopyPath));
        using var after = temp.Database.OpenConnection();
        Assert.Equal(ProductionMigrations.All.Count, after.Scalar<long>("PRAGMA user_version"));
        Assert.Equal(12345, after.Scalar<long>("SELECT initial_balance_cents FROM accounts WHERE id = 1"));
        Assert.Equal(1, after.Scalar<long>("SELECT count(*) FROM categories"));
        Assert.Equal(0, after.Scalar<long>("SELECT count(*) FROM operations"));
    }
}
