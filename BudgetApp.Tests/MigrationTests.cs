using BudgetApp.Infrastructure.Persistence.Migrations;

namespace BudgetApp.Tests;

// Validation des objets Migration et du catalogue accepté par MigrationRunner.
// Ces tests n'ouvrent aucune base : ils ne vérifient que des règles de forme.
public class MigrationTests
{
    private static Migration M(int version, string? name = null) =>
        new(version, name ?? "migration_" + version, "CREATE TABLE test_" + version + " (id INTEGER PRIMARY KEY);");

    private static Migration[] Sequence(params int[] versions) => versions.Select(version => M(version)).ToArray();

    [Fact]
    public void Une_migration_valide_conserve_sa_version_son_nom_et_son_sql()
    {
        var migration = new Migration(3, "ajout_colonne", "ALTER TABLE test_a ADD COLUMN note TEXT;");

        Assert.Equal(3, migration.Version);
        Assert.Equal("ajout_colonne", migration.Name);
        Assert.Equal("ALTER TABLE test_a ADD COLUMN note TEXT;", migration.Sql);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Une_version_inferieure_a_1_est_refusee(int version)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Migration(version, "nom", "SELECT 1;"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t")]
    public void Un_nom_nul_vide_ou_blanc_est_refuse(string? name)
    {
        Assert.ThrowsAny<ArgumentException>(() => new Migration(1, name!, "SELECT 1;"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n")]
    public void Un_sql_nul_vide_ou_blanc_est_refuse(string? sql)
    {
        Assert.ThrowsAny<ArgumentException>(() => new Migration(1, "nom", sql!));
    }

    [Fact]
    public void Un_catalogue_vide_est_accepte()
    {
        var runner = new MigrationRunner([]);

        Assert.Equal(0, runner.LatestVersion);
        Assert.Empty(runner.Migrations);
    }

    [Fact]
    public void Une_sequence_de_1_a_3_est_acceptee_et_conservee_dans_l_ordre()
    {
        var catalog = Sequence(1, 2, 3);

        var runner = new MigrationRunner(catalog);

        Assert.Equal(3, runner.LatestVersion);
        Assert.Equal(new[] { 1, 2, 3 }, runner.Migrations.Select(migration => migration.Version));
        Assert.Equal(catalog, runner.Migrations);
    }

    [Fact]
    public void Un_catalogue_nul_est_refuse()
    {
        Assert.Throws<ArgumentNullException>(() => new MigrationRunner(null!));
    }

    [Fact]
    public void Un_catalogue_contenant_une_migration_nulle_est_refuse()
    {
        Assert.Throws<ArgumentException>(() => new MigrationRunner(new Migration[] { M(1), null! }));
    }

    [Theory]
    [InlineData(new[] { 2, 3 })]
    [InlineData(new[] { 2 })]
    [InlineData(new[] { 1, 3 })]
    [InlineData(new[] { 1, 2, 4 })]
    public void Une_sequence_qui_ne_commence_pas_a_1_ou_avec_un_trou_est_refusee(int[] versions)
    {
        Assert.Throws<ArgumentException>(() => new MigrationRunner(Sequence(versions)));
    }

    [Theory]
    [InlineData(new[] { 1, 1 })]
    [InlineData(new[] { 1, 1, 2 })]
    [InlineData(new[] { 1, 2, 2 })]
    [InlineData(new[] { 1, 2, 3, 2 })]
    public void Une_version_en_double_est_refusee(int[] versions)
    {
        var exception = Assert.Throws<ArgumentException>(() => new MigrationRunner(Sequence(versions)));

        Assert.Contains("double", exception.Message);
    }

    [Theory]
    [InlineData(new[] { 2, 1 })]
    [InlineData(new[] { 1, 3, 2 })]
    [InlineData(new[] { 3, 2, 1 })]
    public void Une_sequence_desordonnee_est_refusee_sans_tri_automatique(int[] versions)
    {
        Assert.Throws<ArgumentException>(() => new MigrationRunner(Sequence(versions)));
    }

    [Fact]
    public void Deux_migrations_de_meme_nom_sont_refusees_meme_si_la_casse_differe()
    {
        var catalog = new[] { M(1, "creation"), M(2, "CREATION") };

        var exception = Assert.Throws<ArgumentException>(() => new MigrationRunner(catalog));

        Assert.Contains("double", exception.Message);
    }

    [Fact]
    public void Le_catalogue_est_copie_une_modification_ulterieure_de_la_liste_d_origine_est_sans_effet()
    {
        var source = new List<Migration> { M(1), M(2) };
        var runner = new MigrationRunner(source);

        source.Add(M(3));
        source.RemoveAt(0);
        source.Clear();

        Assert.Equal(2, runner.LatestVersion);
        Assert.Equal(new[] { 1, 2 }, runner.Migrations.Select(migration => migration.Version));
    }

    [Fact]
    public void Le_catalogue_expose_par_le_runner_ne_peut_pas_etre_modifie()
    {
        var runner = new MigrationRunner(Sequence(1, 2));

        var list = Assert.IsAssignableFrom<IList<Migration>>(runner.Migrations);

        Assert.True(list.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => list.Add(M(3)));
        Assert.Throws<NotSupportedException>(() => list[0] = M(1, "autre"));
        Assert.Throws<NotSupportedException>(() => list.RemoveAt(0));
        Assert.Equal(2, runner.LatestVersion);
    }
}
