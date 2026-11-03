using BudgetApp.Infrastructure.Persistence;

namespace BudgetApp.Tests;

// DataLocation ne fait que calculer des chemins : ces tests n'écrivent rien sur le disque.
// Les chemins injectés pointent vers un dossier temporaire qui n'est jamais créé.
public class DataLocationTests
{
    private static string NewTemporaryRoot() =>
        Path.Combine(Path.GetTempPath(), "BudgetAppTests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Le_chemin_par_defaut_est_dans_LocalAppData_BudgetApp()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "BudgetApp");

        Assert.Equal(expected, DataLocation.Default.RootDirectory);
    }

    [Fact]
    public void Les_chemins_par_defaut_sont_la_base_et_les_sauvegardes_sous_la_racine()
    {
        var root = DataLocation.Default.RootDirectory;

        Assert.Equal(Path.Combine(root, "budgetapp.db"), DataLocation.Default.DatabasePath);
        Assert.Equal(Path.Combine(root, "backups"), DataLocation.Default.BackupDirectory);
    }

    [Fact]
    public void Les_chemins_sont_calcules_a_partir_de_la_racine_injectee()
    {
        var root = NewTemporaryRoot();

        var location = new DataLocation(root);

        Assert.Equal(root, location.RootDirectory);
        Assert.Equal(root + "\\budgetapp.db", location.DatabasePath);
        Assert.Equal(root + "\\backups", location.BackupDirectory);
    }

    [Fact]
    public void La_base_et_les_sauvegardes_sont_dans_la_racine()
    {
        var root = NewTemporaryRoot();

        var location = new DataLocation(root);

        Assert.Equal(root, Path.GetDirectoryName(location.DatabasePath));
        Assert.Equal(root, Path.GetDirectoryName(location.BackupDirectory));
        Assert.Equal("budgetapp.db", Path.GetFileName(location.DatabasePath));
        Assert.Equal("backups", Path.GetFileName(location.BackupDirectory));
    }

    [Fact]
    public void Une_racine_nulle_est_refusee()
    {
        Assert.ThrowsAny<ArgumentException>(() => new DataLocation(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("\t")]
    [InlineData("data")]
    [InlineData("BudgetApp\\data")]
    [InlineData("..\\data")]
    [InlineData(".\\data")]
    [InlineData("\\data")]
    [InlineData("C:data")]
    public void Une_racine_vide_blanche_ou_relative_est_refusee(string root)
    {
        Assert.ThrowsAny<ArgumentException>(() => new DataLocation(root));
    }

    [Fact]
    public void La_construction_et_la_lecture_des_chemins_ne_creent_aucun_dossier()
    {
        var root = NewTemporaryRoot();

        var location = new DataLocation(root);
        _ = location.RootDirectory;
        _ = location.DatabasePath;
        _ = location.BackupDirectory;

        Assert.False(Directory.Exists(root));
        Assert.False(File.Exists(location.DatabasePath));
        Assert.False(Directory.Exists(location.BackupDirectory));
    }

    [Fact]
    public void La_lecture_de_Default_ne_cree_ni_ne_modifie_les_donnees_reelles()
    {
        var existedBefore = (
            Directory.Exists(DataLocation.Default.RootDirectory),
            File.Exists(DataLocation.Default.DatabasePath),
            Directory.Exists(DataLocation.Default.BackupDirectory));

        var location = DataLocation.Default;
        _ = location.RootDirectory;
        _ = location.DatabasePath;
        _ = location.BackupDirectory;

        var existedAfter = (
            Directory.Exists(location.RootDirectory),
            File.Exists(location.DatabasePath),
            Directory.Exists(location.BackupDirectory));

        Assert.Equal(existedBefore, existedAfter);
    }
}
