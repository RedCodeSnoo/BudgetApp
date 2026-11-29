using System.Security.Cryptography;
using System.Text;
using BudgetApp.Infrastructure.Persistence.Migrations;

namespace BudgetApp.Tests;

// Garde du catalogue livré. Ces tests n'ouvrent aucune base.
//
// Comment ajouter une migration de production :
//  1. ajouter la migration à la fin de ProductionMigrations.All ;
//  2. calculer son empreinte avec Fingerprint et l'ajouter à ShippedFingerprints ci-dessous.
// Une migration déjà livrée ne se modifie jamais : toute correction est une nouvelle migration.
public class ProductionMigrationsTests
{
    // Version -> empreinte SHA-256 (hexadécimale, minuscules) du SQL de la migration, fins de ligne normalisées en LF.
    private static readonly Dictionary<int, string> ShippedFingerprints = new()
    {
        [1] = "779b9c3ccd1862308d22b9c8695338c69371d808fb0d740a67f8ff8c6a8e74e8", // CreateAccounts (phase 5.2)
        [2] = "bc62bf45feb14977a4bc409ae005241fb4e07f39cd7033e4aeefcf55a980d1d8", // CreateCategories (phase 6.2)
        [3] = "8225c7d3ed2bfa95819d289121340a7cd6cda846a055fff1871a690cdcf64fbd", // CreateOperations (phase 7.2)
        [4] = "f945614dd349ddb6e9f16c4fd4fb398d12383fe3db287e47bcca280a715a1e13", // CreateBudgets (phase 8)
        [5] = "7ab5aedf8fdd08ba48452c972a375a33249150090c9e38ea053844c1103c909e", // CreateSeries (phase 11)
        [6] = "e3a717688cb7bab93b71de3a08024df64feab022402a149bb9ef2fb7b636fe5f", // CreateSavingsAndEnvelopes (phase 12)
        [7] = "06fa75313ff6d10007d7305b2f1c45cd584573516bf67226491eac86cf3c9eef", // CreateOperationSplits (phase 13)
        [8] = "371ca2206c4f713e99b85a1b07e1d510394d92ac61bdefe57a060da7c6dfbed1", // CreateChecksGoalsAndRollover (2026-11-25)
        [9] = "a6aef489e5021549f7b79c14630e169095d7e8a76177627f1f00fdc57d20ff6f", // LinkProjectsToAccounts (projets, 2026-11-29)
    };

    // Empreinte SHA-256 du SQL, les fins de ligne CRLF et CR étant d'abord ramenées à LF pour que l'empreinte
    // ne dépende pas de la configuration de fins de ligne de Git.
    private static string Fingerprint(string sql)
    {
        var normalized = sql.Replace("\r\n", "\n").Replace("\r", "\n");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
    }

    [Fact]
    public void Le_catalogue_de_production_est_une_sequence_valide()
    {
        var runner = new MigrationRunner(ProductionMigrations.All);

        Assert.Equal(ProductionMigrations.All.Count, runner.LatestVersion);
    }

    [Fact]
    public void Le_catalogue_de_production_ne_peut_pas_etre_modifie()
    {
        var list = Assert.IsAssignableFrom<IList<Migration>>(ProductionMigrations.All);

        Assert.True(list.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => list.Add(new Migration(1, "intruse", "SELECT 1;")));
    }

    [Fact]
    public void La_migration_1_cree_les_comptes_et_les_types()
    {
        var first = ProductionMigrations.All[0];

        Assert.Equal(1, first.Version);
        Assert.Equal("CreateAccounts", first.Name);
    }

    [Fact]
    public void La_migration_2_cree_les_categories()
    {
        var second = ProductionMigrations.All[1];

        Assert.Equal(2, second.Version);
        Assert.Equal("CreateCategories", second.Name);
    }

    [Fact]
    public void La_migration_3_cree_les_operations()
    {
        var third = ProductionMigrations.All[2];

        Assert.Equal(3, third.Version);
        Assert.Equal("CreateOperations", third.Name);
    }

    [Fact]
    public void Le_catalogue_de_production_contient_les_migrations_attendues_dans_l_ordre()
    {
        Assert.Equal(ExpectedNames, ProductionMigrations.All.Select(migration => migration.Name));
    }

    // Les migrations livrées, dans l'ordre : toute nouvelle migration s'ajoute à la fin de cette liste et des empreintes.
    private static readonly string[] ExpectedNames = ["CreateAccounts", "CreateCategories", "CreateOperations", "CreateBudgets", "CreateSeries", "CreateSavingsAndEnvelopes", "CreateOperationSplits", "CreateChecksGoalsAndRollover", "LinkProjectsToAccounts"];

    [Fact]
    public void Chaque_migration_livree_a_son_empreinte_et_ne_change_jamais()
    {
        Assert.Equal(
            ProductionMigrations.All.Select(migration => migration.Version).OrderBy(version => version),
            ShippedFingerprints.Keys.OrderBy(version => version));

        foreach (var migration in ProductionMigrations.All)
        {
            Assert.True(
                Fingerprint(migration.Sql) == ShippedFingerprints[migration.Version],
                $"La migration {migration.Version} ({migration.Name}) a été modifiée : une migration livrée est immuable.");
        }
    }

    [Fact]
    public void Le_calcul_d_empreinte_suit_la_definition_SHA_256_connue()
    {
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", Fingerprint("abc"));
    }

    [Fact]
    public void L_empreinte_ne_depend_pas_des_fins_de_ligne()
    {
        var lf = Fingerprint("CREATE TABLE test_a (\n  id INTEGER\n);\n");

        Assert.Equal(lf, Fingerprint("CREATE TABLE test_a (\r\n  id INTEGER\r\n);\r\n"));
        Assert.Equal(lf, Fingerprint("CREATE TABLE test_a (\r  id INTEGER\r);\r"));
    }

    [Fact]
    public void L_empreinte_change_si_le_sql_change_meme_d_un_seul_caractere()
    {
        var original = Fingerprint("CREATE TABLE test_a (id INTEGER);");

        Assert.NotEqual(original, Fingerprint("CREATE TABLE test_a (id INTEGER) ;"));
        Assert.NotEqual(original, Fingerprint("CREATE TABLE test_b (id INTEGER);"));
        Assert.NotEqual(original, Fingerprint("create table test_a (id INTEGER);"));
    }
}
