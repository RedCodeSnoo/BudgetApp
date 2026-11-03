using System.Security.Cryptography;
using System.Text;
using BudgetApp.Infrastructure.Persistence.Migrations;

namespace BudgetApp.Tests;

// Garde du catalogue livré. Ces tests n'ouvrent aucune base.
//
// Comment ajouter une migration de production (à partir de la phase 5) :
//  1. ajouter la migration à la fin de ProductionMigrations.All ;
//  2. calculer son empreinte avec Fingerprint et l'ajouter à ShippedFingerprints ci-dessous ;
//  3. supprimer le test La_phase_4_2_ne_livre_aucune_migration.
// Une migration déjà livrée ne se modifie jamais : toute correction est une nouvelle migration.
public class ProductionMigrationsTests
{
    // Version -> empreinte SHA-256 (hexadécimale, minuscules) du SQL de la migration, fins de ligne normalisées en LF.
    private static readonly Dictionary<int, string> ShippedFingerprints = new();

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

    // Documente l'état de la phase 4.2 : aucune table métier n'est créée. À supprimer avec l'arrivée de la première
    // migration de production (voir l'en-tête de la classe).
    [Fact]
    public void La_phase_4_2_ne_livre_aucune_migration()
    {
        Assert.Empty(ProductionMigrations.All);
        Assert.Empty(ShippedFingerprints);
    }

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
