using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Settings;

namespace BudgetApp.Tests;

// L'analyse de --data-dir ne crée jamais de dossier ni de fichier. Les chemins utilisés ici sont dans le dossier
// temporaire de Windows ; aucun test ne désigne %LOCALAPPDATA%\BudgetApp.
public class DataDirectoryOptionTests
{
    private static string NewTemporaryPath() =>
        Path.Combine(Path.GetTempPath(), "BudgetAppTests-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Sans_le_parametre_l_emplacement_par_defaut_s_applique()
    {
        var empty = DataDirectoryOption.Parse([]);
        var blanks = DataDirectoryOption.Parse(["", "   "]);

        Assert.Equal(DataDirectoryOptionStatus.NotProvided, empty.Status);
        Assert.Equal(DataDirectoryOptionStatus.NotProvided, blanks.Status);
        Assert.Null(empty.Location);
        Assert.Null(blanks.Problem);
    }

    [Fact]
    public void Un_chemin_absolu_valide_donne_une_localisation_sans_rien_creer()
    {
        var path = NewTemporaryPath();

        var result = DataDirectoryOption.Parse(["--data-dir", path]);

        Assert.Equal(DataDirectoryOptionStatus.Valid, result.Status);
        Assert.Null(result.Problem);
        Assert.Equal(path, result.Location!.RootDirectory);
        Assert.Equal(Path.Combine(path, "budgetapp.db"), result.Location.DatabasePath);
        Assert.Equal(Path.Combine(path, "backups"), result.Location.BackupDirectory);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public void Le_nom_du_parametre_ignore_la_casse_et_les_arguments_vides_sont_ignores()
    {
        var path = NewTemporaryPath();

        var result = DataDirectoryOption.Parse(["", "--DATA-DIR", path, "   "]);

        Assert.Equal(DataDirectoryOptionStatus.Valid, result.Status);
        Assert.Equal(path, result.Location!.RootDirectory);
    }

    // ---- Options inconnues : jamais ignorées, jamais de retour silencieux à l'emplacement par défaut

    [Theory]
    [InlineData("--datadir")]
    [InlineData("--data_dir")]
    [InlineData("-data-dir")]
    [InlineData("--data-dri")]
    [InlineData("--dir")]
    [InlineData("--DataDir")]
    [InlineData("-d")]
    [InlineData("-")]
    [InlineData("--")]
    [InlineData("--autre")]
    public void Une_option_inconnue_est_refusee_sans_localisation(string argument)
    {
        var result = DataDirectoryOption.Parse([argument]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.UnknownOption, result.Problem);
        Assert.Equal(argument, result.Value);
        Assert.Null(result.Location);
    }

    [Theory]
    [InlineData("C:\\Donnees")]
    [InlineData("donnees")]
    [InlineData("valeur")]
    [InlineData("/data-dir")]
    public void Un_argument_qui_n_est_pas_une_option_est_refuse_car_aucun_n_est_attendu(string argument)
    {
        var result = DataDirectoryOption.Parse([argument]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.UnexpectedArgument, result.Problem);
        Assert.Equal(argument, result.Value);
        Assert.Null(result.Location);
    }

    [Fact]
    public void Une_option_inconnue_suivie_d_une_valeur_est_refusee_et_la_valeur_n_est_pas_prise_pour_un_dossier()
    {
        var path = NewTemporaryPath();

        var result = DataDirectoryOption.Parse(["--datadir", path]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.UnknownOption, result.Problem);
        Assert.Equal("--datadir", result.Value);
        Assert.Null(result.Location);
        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public void Une_option_inconnue_avant_data_dir_est_refusee_meme_si_data_dir_est_valide()
    {
        var result = DataDirectoryOption.Parse(["--inconnue", "--data-dir", NewTemporaryPath()]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.UnknownOption, result.Problem);
        Assert.Equal("--inconnue", result.Value);
        Assert.Null(result.Location);
    }

    [Fact]
    public void Une_option_inconnue_apres_data_dir_est_refusee_meme_si_data_dir_est_valide()
    {
        var result = DataDirectoryOption.Parse(["--data-dir", NewTemporaryPath(), "--inconnue"]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.UnknownOption, result.Problem);
        Assert.Null(result.Location);
    }

    [Fact]
    public void Un_argument_superflu_apres_une_valeur_valide_est_refuse()
    {
        var result = DataDirectoryOption.Parse(["--data-dir", NewTemporaryPath(), "superflu"]);

        Assert.Equal(DataDirectoryProblem.UnexpectedArgument, result.Problem);
        Assert.Null(result.Location);
    }

    [Theory]
    [InlineData("--inconnue")]
    [InlineData("-x")]
    [InlineData("--data-dir")]
    public void Une_valeur_manquante_apres_data_dir_reste_un_probleme_de_valeur_manquante(string next)
    {
        var result = DataDirectoryOption.Parse(["--data-dir", next]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.MissingValue, result.Problem);
    }

    [Fact]
    public void Une_valeur_de_chemin_valide_n_est_jamais_prise_pour_une_option_inconnue()
    {
        var path = NewTemporaryPath();

        var result = DataDirectoryOption.Parse(["--data-dir", path]);

        Assert.Equal(DataDirectoryOptionStatus.Valid, result.Status);
        Assert.Null(result.Problem);
        Assert.Equal(path, result.Location!.RootDirectory);
    }

    [Fact]
    public void Un_dossier_existant_est_accepte()
    {
        var path = NewTemporaryPath();
        Directory.CreateDirectory(path);
        try
        {
            var result = DataDirectoryOption.Parse(["--data-dir", path]);

            Assert.Equal(DataDirectoryOptionStatus.Valid, result.Status);
        }
        finally
        {
            Directory.Delete(path);
        }
    }

    [Theory]
    [InlineData("data")]
    [InlineData("BudgetApp\\data")]
    [InlineData("..\\data")]
    [InlineData(".\\data")]
    [InlineData("\\data")]
    [InlineData("C:data")]
    public void Un_chemin_relatif_est_refuse(string value)
    {
        var result = DataDirectoryOption.Parse(["--data-dir", value]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.NotAbsolute, result.Problem);
        Assert.Equal(value, result.Value);
        Assert.Null(result.Location);
    }

    [Theory]
    [InlineData("--data-dir")]
    public void Un_parametre_sans_valeur_est_refuse_en_fin_de_ligne(string option)
    {
        Assert.Equal(DataDirectoryProblem.MissingValue, DataDirectoryOption.Parse([option]).Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData("--autre")]
    public void Une_valeur_vide_blanche_ou_qui_est_un_autre_parametre_est_refusee(string value)
    {
        var result = DataDirectoryOption.Parse(["--data-dir", value]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.MissingValue, result.Problem);
    }

    [Fact]
    public void Un_parametre_indique_deux_fois_est_refuse()
    {
        var result = DataDirectoryOption.Parse(["--data-dir", NewTemporaryPath(), "--data-dir", NewTemporaryPath()]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.Duplicate, result.Problem);
    }

    [Theory]
    [InlineData("--data-dir=C:\\Donnees")]
    [InlineData("--data-dir:C:\\Donnees")]
    [InlineData("--data-dirs")]
    [InlineData("--DATA-DIR=C:\\Donnees")]
    public void Une_ecriture_proche_mais_non_reconnue_est_refusee_au_lieu_d_etre_ignoree(string argument)
    {
        var result = DataDirectoryOption.Parse([argument]);

        Assert.Equal(DataDirectoryOptionStatus.Invalid, result.Status);
        Assert.Equal(DataDirectoryProblem.UnrecognizedForm, result.Problem);
        Assert.Null(result.Location);
    }

    [Theory]
    [InlineData("a|b")]
    [InlineData("a<b")]
    [InlineData("a>b")]
    [InlineData("a*b")]
    [InlineData("a\"b")]
    public void Un_chemin_avec_des_caracteres_non_valides_est_refuse(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), name);

        var result = DataDirectoryOption.Parse(["--data-dir", path]);

        Assert.Equal(DataDirectoryProblem.InvalidCharacters, result.Problem);
    }

    [Fact]
    public void Un_chemin_qui_designe_un_fichier_est_refuse_et_le_fichier_reste_intact()
    {
        var path = NewTemporaryPath() + ".txt";
        File.WriteAllText(path, "contenu");
        try
        {
            var result = DataDirectoryOption.Parse(["--data-dir", path]);

            Assert.Equal(DataDirectoryProblem.IsFile, result.Problem);
            Assert.Equal("contenu", File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Le_parametre_ne_change_ni_l_emplacement_des_reglages_ni_celui_par_defaut()
    {
        var defaultRootBefore = DataLocation.Default.RootDirectory;
        var settingsBefore = SettingsStore.DefaultFilePath;

        var result = DataDirectoryOption.Parse(["--data-dir", NewTemporaryPath()]);

        Assert.Equal(DataDirectoryOptionStatus.Valid, result.Status);
        Assert.Equal(defaultRootBefore, DataLocation.Default.RootDirectory);
        Assert.Equal(settingsBefore, SettingsStore.DefaultFilePath);
        Assert.Equal(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BudgetApp", "settings.json"),
            SettingsStore.DefaultFilePath);
        Assert.NotEqual(defaultRootBefore, result.Location!.RootDirectory);
    }

    [Fact]
    public void Une_liste_d_arguments_nulle_est_une_erreur_de_programmation()
    {
        Assert.Throws<ArgumentNullException>(() => DataDirectoryOption.Parse(null!));
    }
}
