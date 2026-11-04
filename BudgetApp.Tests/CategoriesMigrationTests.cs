using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Protège le schéma de la migration 2 (catégories) en écrivant directement en SQL : les contraintes de la base doivent tenir
// même si le code qui l'écrit se trompe. Vérifie aussi que la migration s'applique, avec copie de sécurité, à une base en version 1
// qui contient déjà des comptes.
public class CategoriesMigrationTests
{
    private static void Insert(SqliteConnection connection, string name = "Courses", string? key = "COURSES", object? kind = null, object? inactive = null, long? id = null)
    {
        connection.Execute(
            """
            INSERT INTO categories (id, name, name_key, kind, is_inactive, color_key, icon_key)
            VALUES ($id, $name, $key, $kind, $inactive, NULL, NULL)
            """,
            ("$id", id.HasValue ? id.Value : DBNull.Value),
            ("$name", name),
            ("$key", key ?? (object)DBNull.Value),
            ("$kind", kind ?? 0L),
            ("$inactive", inactive ?? 0L));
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

    // ---- Structure

    [Fact]
    public void La_migration_2_cree_la_table_et_le_catalogue_complet_passe_la_version_a_la_derniere()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Equal(ProductionMigrations.All.Count, connection.Scalar<long>("PRAGMA user_version"));
        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'categories'"));
    }

    [Fact]
    public void Les_colonnes_de_la_table_categories_sont_celles_du_schema_valide()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Equal(
            new[] { "id:INTEGER", "name:TEXT", "name_key:TEXT", "kind:INTEGER", "is_inactive:INTEGER", "color_key:TEXT", "icon_key:TEXT" },
            ReadColumns(connection, "categories"));
    }

    [Fact]
    public void Aucune_colonne_n_est_a_virgule_flottante()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.DoesNotContain(ReadColumns(connection, "categories"), column => column.EndsWith(":REAL", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void La_table_des_categories_ne_reference_aucune_autre_table_pour_l_instant()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Equal(0, connection.Scalar<long>("SELECT count(*) FROM pragma_foreign_key_list('categories')"));
    }

    // ---- Type et état

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    public void Les_deux_types_sont_acceptes(long kind)
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Insert(connection, kind: kind);

        Assert.Equal(kind, connection.Scalar<long>("SELECT kind FROM categories"));
    }

    [Theory]
    [InlineData(2L)]
    [InlineData(-1L)]
    [InlineData(long.MaxValue)]
    public void Un_type_hors_de_zero_et_un_est_refuse(long kind)
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Throws<SqliteException>(() => Insert(connection, kind: kind));
    }

    [Fact]
    public void Un_type_a_virgule_ou_textuel_est_refuse()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Throws<SqliteException>(() => Insert(connection, kind: 0.5));
        Assert.Throws<SqliteException>(() => Insert(connection, key: "A", kind: "depense"));
    }

    [Fact]
    public void L_etat_vaut_zero_ou_un_et_zero_par_defaut()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Insert(connection, "A", "A", inactive: 0L);
        Insert(connection, "B", "B", inactive: 1L);
        connection.Execute("INSERT INTO categories (name, name_key, kind) VALUES ('C', 'C', 0)");

        Assert.Equal(2, connection.Scalar<long>("SELECT count(*) FROM categories WHERE is_inactive = 0"));
        Assert.Throws<SqliteException>(() => Insert(connection, "D", "D", inactive: 2L));
        Assert.Throws<SqliteException>(() => Insert(connection, "E", "E", inactive: -1L));
    }

    // ---- Noms

    [Fact]
    public void Un_nom_vide_ou_absent_est_refuse()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Assert.Throws<SqliteException>(() => Insert(connection, name: "", key: "K"));
        Assert.Throws<SqliteException>(() => Insert(connection, name: "A", key: null));
        Assert.Throws<SqliteException>(() => connection.Execute("INSERT INTO categories (name, name_key, kind) VALUES (NULL, 'K', 0)"));
    }

    [Fact]
    public void La_cle_du_nom_est_unique_dans_un_meme_type()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();
        Insert(connection, "Courses", "COURSES", kind: 0L);

        Assert.Throws<SqliteException>(() => Insert(connection, "courses", "COURSES", kind: 0L));
    }

    [Fact]
    public void La_meme_cle_est_permise_dans_l_autre_type()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Insert(connection, "Autre", "AUTRE", kind: 0L);
        Insert(connection, "Autre", "AUTRE", kind: 1L);

        Assert.Equal(2, connection.Scalar<long>("SELECT count(*) FROM categories"));
    }

    [Fact]
    public void La_couleur_et_l_icone_sont_facultatives()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        Insert(connection);

        Assert.Equal(1, connection.Scalar<long>("SELECT count(*) FROM categories WHERE color_key IS NULL AND icon_key IS NULL"));
    }

    // ---- Identifiants

    [Fact]
    public void Un_identifiant_supprime_n_est_jamais_reattribue()
    {
        using var db = new CategoriesDatabase();
        using var connection = db.Database.OpenConnection();

        connection.Execute("INSERT INTO categories (name, name_key, kind) VALUES ('A', 'A', 0)");
        var first = connection.Scalar<long>("SELECT max(id) FROM categories");
        connection.Execute("DELETE FROM categories");
        connection.Execute("INSERT INTO categories (name, name_key, kind) VALUES ('B', 'B', 0)");

        Assert.True(connection.Scalar<long>("SELECT max(id) FROM categories") > first);
    }

    // ---- Application de la migration à une base existante

    [Fact]
    public void Une_base_en_version_1_avec_des_comptes_recoit_les_migrations_suivantes_apres_une_copie_de_securite()
    {
        using var temp = new TemporaryDatabase();
        var versionOne = new MigrationRunner(ProductionMigrations.All.Take(1).ToList());
        var created = new DatabaseOpener(temp.Location, versionOne).Open();
        Assert.Equal(DatabaseOpenStatus.Initialized, created.Status);

        using (var connection = temp.Database.OpenConnection())
        {
            connection.Execute("INSERT INTO account_types (id, name, name_key) VALUES (1, 'Courant', 'COURANT')");
            connection.Execute(
                """
                INSERT INTO accounts (id, name, name_key, type_id, initial_balance_cents, created_on, is_archived, color_key)
                VALUES (1, 'Compte courant', 'COMPTE COURANT', 1, 12345, '2026-11-03', 0, 'blue')
                """);
        }

        var migrated = new DatabaseOpener(temp.Location, new MigrationRunner(ProductionMigrations.All)).Open();

        Assert.Equal(DatabaseOpenStatus.Migrated, migrated.Status);
        Assert.NotNull(migrated.SafetyCopyPath);
        Assert.True(File.Exists(migrated.SafetyCopyPath));
        using var after = temp.Database.OpenConnection();
        Assert.Equal(ProductionMigrations.All.Count, after.Scalar<long>("PRAGMA user_version"));
        Assert.Equal(12345, after.Scalar<long>("SELECT initial_balance_cents FROM accounts WHERE id = 1"));
        Assert.Equal(0, after.Scalar<long>("SELECT count(*) FROM categories"));
    }
}
