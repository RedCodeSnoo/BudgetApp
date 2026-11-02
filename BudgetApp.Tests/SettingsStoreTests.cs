using BudgetApp.Infrastructure.Settings;

namespace BudgetApp.Tests;

// Tous les tests travaillent dans un dossier temporaire propre à chaque test :
// ils ne touchent jamais au vrai fichier %LOCALAPPDATA%\BudgetApp\settings.json.
public class SettingsStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "BudgetAppTests-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(_directory, "settings.json");

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private SettingsStore CreateStore() => new(FilePath);

    private void WriteRawFile(string content)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(FilePath, content);
    }

    [Fact]
    public void Le_chemin_par_defaut_est_dans_LocalAppData_BudgetApp()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BudgetApp", "settings.json");

        Assert.Equal(expected, SettingsStore.DefaultFilePath);
    }

    [Fact]
    public void Fichier_absent_donne_les_valeurs_par_defaut_sans_rien_creer()
    {
        var result = CreateStore().Load();

        Assert.Equal(SettingsLoadStatus.Missing, result.Status);
        Assert.Equal(new AppSettings(), result.Settings);
        Assert.False(File.Exists(FilePath));
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void Les_valeurs_par_defaut_sont_theme_clair_barre_depliee_fenetre_non_memorisee()
    {
        var defaults = new AppSettings();

        Assert.False(defaults.IsDarkTheme);
        Assert.False(defaults.IsSidebarCollapsed);
        Assert.False(defaults.IsWindowMaximized);
        Assert.Null(defaults.WindowX);
        Assert.Null(defaults.WindowY);
        Assert.Null(defaults.WindowWidth);
        Assert.Null(defaults.WindowHeight);
    }

    [Fact]
    public void Ecriture_puis_lecture_redonne_les_memes_reglages()
    {
        var settings = new AppSettings
        {
            IsDarkTheme = true,
            IsSidebarCollapsed = true,
            IsWindowMaximized = true,
            WindowX = -1500,
            WindowY = 40,
            WindowWidth = 1111.5,
            WindowHeight = 777,
        };

        CreateStore().Save(settings);
        var result = CreateStore().Load();

        Assert.Equal(SettingsLoadStatus.Loaded, result.Status);
        Assert.Equal(settings, result.Settings);
    }

    [Fact]
    public void Ecriture_cree_le_dossier_manquant()
    {
        Assert.False(Directory.Exists(_directory));

        CreateStore().Save(new AppSettings { IsDarkTheme = true });

        Assert.True(File.Exists(FilePath));
    }

    [Fact]
    public void Ecriture_remplace_le_fichier_existant_et_ne_laisse_aucun_fichier_temporaire()
    {
        var store = CreateStore();
        store.Save(new AppSettings { IsDarkTheme = false });

        store.Save(new AppSettings { IsDarkTheme = true });

        Assert.True(CreateStore().Load().Settings.IsDarkTheme);
        Assert.Equal(new[] { FilePath }, Directory.GetFiles(_directory));
    }

    [Fact]
    public void Ecriture_qui_echoue_laisse_l_ancien_fichier_intact()
    {
        var store = CreateStore();
        store.Save(new AppSettings { IsDarkTheme = true, WindowWidth = 1000, WindowHeight = 700 });
        var before = File.ReadAllText(FilePath);

        // Un dossier occupe l'emplacement du fichier temporaire : l'écriture ne peut pas aboutir.
        Directory.CreateDirectory(FilePath + ".tmp");

        Assert.ThrowsAny<Exception>(() => store.Save(new AppSettings { IsDarkTheme = false }));

        Assert.Equal(before, File.ReadAllText(FilePath));
        Assert.True(CreateStore().Load().Settings.IsDarkTheme);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("pas du json")]
    [InlineData("{ \"IsDarkTheme\": true")]
    [InlineData("[1, 2, 3]")]
    [InlineData("null")]
    [InlineData("{ \"IsDarkTheme\": \"oui\" }")]
    public void Fichier_corrompu_donne_les_valeurs_par_defaut_et_reste_intact(string content)
    {
        WriteRawFile(content);

        var result = CreateStore().Load();

        Assert.Equal(SettingsLoadStatus.Unreadable, result.Status);
        Assert.Equal(new AppSettings(), result.Settings);
        Assert.Equal(content, File.ReadAllText(FilePath));
    }

    [Fact]
    public void Ecriture_apres_un_fichier_corrompu_conserve_une_copie_du_fichier_corrompu()
    {
        WriteRawFile("contenu corrompu");
        var store = CreateStore();
        Assert.Equal(SettingsLoadStatus.Unreadable, store.Load().Status);

        store.Save(new AppSettings { IsDarkTheme = true });

        Assert.Equal("contenu corrompu", File.ReadAllText(FilePath + ".corrupt"));
        Assert.True(CreateStore().Load().Settings.IsDarkTheme);
    }

    [Fact]
    public void Fichier_incomplet_complete_les_valeurs_manquantes_par_defaut()
    {
        WriteRawFile("{ \"IsDarkTheme\": true }");

        var result = CreateStore().Load();

        Assert.Equal(SettingsLoadStatus.Loaded, result.Status);
        Assert.True(result.Settings.IsDarkTheme);
        Assert.False(result.Settings.IsSidebarCollapsed);
        Assert.Null(result.Settings.WindowWidth);
        Assert.Null(result.Settings.WindowX);
    }

    [Fact]
    public void Proprietes_inconnues_sont_ignorees()
    {
        WriteRawFile("{ \"IsDarkTheme\": true, \"ReglageDUneVersionFuture\": 42 }");

        var result = CreateStore().Load();

        Assert.Equal(SettingsLoadStatus.Loaded, result.Status);
        Assert.True(result.Settings.IsDarkTheme);
    }

    [Theory]
    [InlineData(-5, 700)]
    [InlineData(0, 0)]
    [InlineData(1000, 100)]
    [InlineData(999999, 700)]
    public void Taille_de_fenetre_aberrante_est_ecartee(double width, double height)
    {
        WriteRawFile($"{{ \"IsDarkTheme\": true, \"WindowWidth\": {width.ToString(System.Globalization.CultureInfo.InvariantCulture)}, \"WindowHeight\": {height.ToString(System.Globalization.CultureInfo.InvariantCulture)} }}");

        var settings = CreateStore().Load().Settings;

        Assert.True(settings.IsDarkTheme);
        Assert.Null(settings.WindowWidth);
        Assert.Null(settings.WindowHeight);
    }

    [Fact]
    public void Position_de_fenetre_aberrante_est_ecartee_mais_la_taille_valide_est_gardee()
    {
        WriteRawFile("{ \"WindowX\": 2000000000, \"WindowY\": 10, \"WindowWidth\": 1200, \"WindowHeight\": 800 }");

        var settings = CreateStore().Load().Settings;

        Assert.Null(settings.WindowX);
        Assert.Null(settings.WindowY);
        Assert.Equal(1200, settings.WindowWidth);
        Assert.Equal(800, settings.WindowHeight);
    }

    [Fact]
    public void Une_taille_ou_une_position_a_moitie_renseignee_est_ecartee_en_entier()
    {
        WriteRawFile("{ \"WindowX\": 10, \"WindowWidth\": 1200 }");

        var settings = CreateStore().Load().Settings;

        Assert.Null(settings.WindowX);
        Assert.Null(settings.WindowY);
        Assert.Null(settings.WindowWidth);
        Assert.Null(settings.WindowHeight);
    }
}
