using BudgetApp.Desktop.Startup;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;

namespace BudgetApp.Tests;

// La décision de démarrage est séparée de la fenêtre : l'application ne crée sa fenêtre principale que si la décision est
// ContinueStartup (voir App.axaml.cs). Les cas d'échec sont donc vérifiés ici sans lancer d'interface.
// Les ouvertures de base utilisent --data-dir vers un dossier temporaire ; l'emplacement réel n'est jamais ouvert.
public class StartupGateTests
{
    private static string NewTemporaryPath() =>
        Path.Combine(Path.GetTempPath(), "BudgetAppTests-" + Guid.NewGuid().ToString("N"));

    private sealed class FakeOpen
    {
        private readonly DatabaseOpenStatus _status;

        public FakeOpen(DatabaseOpenStatus status) => _status = status;

        public int Calls { get; private set; }

        public DataLocation? LastLocation { get; private set; }

        public DatabaseOpenResult Open(DataLocation location)
        {
            Calls++;
            LastLocation = location;
            return new DatabaseOpenResult(_status, null, null, null);
        }
    }

    [Theory]
    [InlineData(DatabaseOpenStatus.Ready, true)]
    [InlineData(DatabaseOpenStatus.Initialized, true)]
    [InlineData(DatabaseOpenStatus.Migrated, true)]
    [InlineData(DatabaseOpenStatus.TooNew, false)]
    [InlineData(DatabaseOpenStatus.Unrecognized, false)]
    [InlineData(DatabaseOpenStatus.Corrupt, false)]
    [InlineData(DatabaseOpenStatus.Inaccessible, false)]
    [InlineData(DatabaseOpenStatus.SafetyCopyFailed, false)]
    [InlineData(DatabaseOpenStatus.MigrationFailed, false)]
    [InlineData((DatabaseOpenStatus)999, false)]
    public void Seul_un_statut_utilisable_laisse_continuer_et_la_base_n_est_ouverte_qu_une_fois(DatabaseOpenStatus status, bool shouldContinue)
    {
        var open = new FakeOpen(status);

        var decision = StartupGate.Evaluate(["--data-dir", NewTemporaryPath()], open.Open);

        Assert.Equal(1, open.Calls);
        if (shouldContinue)
            Assert.IsType<ContinueStartup>(decision);
        else
            Assert.IsType<BlockStartup>(decision);
    }

    [Fact]
    public void Un_blocage_donne_le_probleme_a_afficher_et_jamais_la_fenetre_principale()
    {
        var decision = StartupGate.Evaluate(["--data-dir", NewTemporaryPath()], new FakeOpen(DatabaseOpenStatus.Corrupt).Open);

        var blocked = Assert.IsType<BlockStartup>(decision);
        Assert.Equal("Données endommagées", blocked.Problem.Title);
    }

    [Fact]
    public void Sans_parametre_la_base_par_defaut_est_demandee_a_l_ouverture_et_rien_n_est_lu_sur_le_disque_ici()
    {
        var open = new FakeOpen(DatabaseOpenStatus.Ready);

        var decision = StartupGate.Evaluate([], open.Open);

        var continued = Assert.IsType<ContinueStartup>(decision);
        Assert.Same(DataLocation.Default, open.LastLocation);
        Assert.Same(DataLocation.Default, continued.Location);
    }

    [Fact]
    public void Avec_data_dir_l_ouverture_porte_sur_le_dossier_indique_sans_rien_creer()
    {
        var path = NewTemporaryPath();
        var open = new FakeOpen(DatabaseOpenStatus.Ready);

        var decision = StartupGate.Evaluate(["--data-dir", path], open.Open);

        var continued = Assert.IsType<ContinueStartup>(decision);
        Assert.Equal(path, open.LastLocation!.RootDirectory);
        Assert.Equal(path, continued.Location.RootDirectory);
        Assert.False(Directory.Exists(path));
    }

    [Theory]
    [InlineData("--data-dir")]
    [InlineData("--data-dir=C:\\Donnees")]
    public void Un_parametre_invalide_bloque_le_demarrage_sans_ouvrir_la_base(string argument)
    {
        var open = new FakeOpen(DatabaseOpenStatus.Ready);

        var decision = StartupGate.Evaluate([argument], open.Open);

        var blocked = Assert.IsType<BlockStartup>(decision);
        Assert.Equal(0, open.Calls);
        Assert.Equal("Paramètre de démarrage invalide", blocked.Problem.Title);
    }

    [Fact]
    public void Un_chemin_relatif_bloque_le_demarrage_sans_ouvrir_la_base()
    {
        var open = new FakeOpen(DatabaseOpenStatus.Ready);

        var decision = StartupGate.Evaluate(["--data-dir", "donnees"], open.Open);

        Assert.IsType<BlockStartup>(decision);
        Assert.Equal(0, open.Calls);
    }

    public static TheoryData<string[]> UnknownOrUnexpectedArguments => new()
    {
        new[] { "--datadir" },
        new[] { "--data_dir" },
        new[] { "-data-dir" },
        new[] { "--data-dri" },
        new[] { "--datadir", @"C:\Donnees" },
        new[] { "--inconnue", "--data-dir", @"C:\Donnees" },
        new[] { "--data-dir", @"C:\Donnees", "--inconnue" },
        new[] { @"C:\Donnees" },
    };

    [Theory]
    [MemberData(nameof(UnknownOrUnexpectedArguments))]
    public void Une_option_inconnue_bloque_le_demarrage_sans_ouvrir_la_base_ni_utiliser_l_emplacement_par_defaut(string[] arguments)
    {
        var open = new FakeOpen(DatabaseOpenStatus.Ready);

        var decision = StartupGate.Evaluate(arguments, open.Open);

        var blocked = Assert.IsType<BlockStartup>(decision);
        Assert.Equal(0, open.Calls);
        Assert.Null(open.LastLocation);
        Assert.Equal("Paramètre de démarrage invalide", blocked.Problem.Title);
    }

    [Fact]
    public void Une_option_inconnue_n_ouvre_pas_une_base_existante_avec_le_vrai_ouvreur()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);
        var openerCalls = 0;

        var decision = StartupGate.Evaluate(
            ["--datadir", temp.Directory],
            location =>
            {
                openerCalls++;
                return OpenInTemporaryFolderOnly(location, StoredDatabase.Catalog(3));
            });

        Assert.IsType<BlockStartup>(decision);
        Assert.Equal(0, openerCalls);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.Equal(1, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Les_arguments_reconnus_ne_regressent_pas()
    {
        var path = NewTemporaryPath();
        var open = new FakeOpen(DatabaseOpenStatus.Ready);

        var withOption = StartupGate.Evaluate(["--data-dir", path], open.Open);
        var withoutArguments = new FakeOpen(DatabaseOpenStatus.Ready);
        var withoutOption = StartupGate.Evaluate([], withoutArguments.Open);

        Assert.IsType<ContinueStartup>(withOption);
        Assert.Equal(path, open.LastLocation!.RootDirectory);
        Assert.IsType<ContinueStartup>(withoutOption);
        Assert.Same(DataLocation.Default, withoutArguments.LastLocation);
    }

    [Fact]
    public void Une_erreur_de_programmation_pendant_l_ouverture_n_est_pas_masquee()
    {
        Assert.Throws<InvalidOperationException>(() =>
            StartupGate.Evaluate(["--data-dir", NewTemporaryPath()], _ => throw new InvalidOperationException("bug")));
    }

    [Fact]
    public void Des_arguments_nuls_sont_des_erreurs_de_programmation()
    {
        Assert.Throws<ArgumentNullException>(() => StartupGate.Evaluate(null!, _ => throw new InvalidOperationException()));
        Assert.Throws<ArgumentNullException>(() => StartupGate.Evaluate([], null!));
    }

    // ---- Avec le vrai DatabaseOpener, sur des bases temporaires

    // Garde-fou : même si le code testé se trompait d'emplacement (par exemple en ignorant --data-dir), ce test ne doit jamais
    // ouvrir ni créer quoi que ce soit hors du dossier temporaire, et surtout pas dans %LOCALAPPDATA%\BudgetApp.
    private static DatabaseOpenResult OpenInTemporaryFolderOnly(DataLocation location, Migration[] catalog)
    {
        var root = Path.GetFullPath(location.RootDirectory);
        var temporaryRoot = Path.GetFullPath(Path.GetTempPath());
        var realRoot = Path.GetFullPath(DataLocation.Default.RootDirectory);

        if (!root.StartsWith(temporaryRoot, StringComparison.OrdinalIgnoreCase)
            || root.StartsWith(realRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Test interrompu : l'ouverture visait un dossier hors du dossier temporaire.");
        }

        return new DatabaseOpener(location, new MigrationRunner(catalog)).Open();
    }

    private static StartupDecision EvaluateWithRealOpener(TemporaryDatabase temp, int catalogSize) =>
        StartupGate.Evaluate(
            ["--data-dir", temp.Directory],
            location => OpenInTemporaryFolderOnly(location, StoredDatabase.Catalog(catalogSize)));

    [Fact]
    public void Une_premiere_initialisation_sur_un_dossier_temporaire_laisse_continuer()
    {
        using var temp = new TemporaryDatabase();

        var decision = EvaluateWithRealOpener(temp, 2);

        var continued = Assert.IsType<ContinueStartup>(decision);
        Assert.Equal(temp.Directory, continued.Location.RootDirectory);
        Assert.Equal(2, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
    }

    [Fact]
    public void Une_migration_reussie_laisse_continuer_et_conserve_la_copie_de_securite()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);

        var decision = EvaluateWithRealOpener(temp, 3);

        Assert.IsType<ContinueStartup>(decision);
        Assert.Equal(3, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
        Assert.Single(StoredDatabase.Files(temp.Location.BackupDirectory, "*.db"));
    }

    [Fact]
    public void Une_base_corrompue_bloque_le_demarrage_et_le_fichier_n_est_pas_modifie()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        temp.Database.InTransaction((connection, _) => connection.Execute(
            "WITH RECURSIVE c(x) AS (SELECT 3 UNION ALL SELECT x + 1 FROM c WHERE x < 800) " +
            "INSERT INTO test_a (id, label) SELECT x, printf('%0100d', x) FROM c;"));
        var bytes = File.ReadAllBytes(temp.Database.DatabasePath);
        for (var i = 8192; i < Math.Min(bytes.Length, 8192 + 4096 * 3); i++)
            bytes[i] = 0xFF;
        File.WriteAllBytes(temp.Database.DatabasePath, bytes);
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var decision = EvaluateWithRealOpener(temp, 3);

        var blocked = Assert.IsType<BlockStartup>(decision);
        Assert.Equal("Données endommagées", blocked.Problem.Title);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
        Assert.False(Directory.Exists(temp.Location.BackupDirectory));
    }

    [Fact]
    public void Une_base_trop_recente_bloque_le_demarrage_et_le_fichier_n_est_pas_modifie()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 2);
        using (var connection = temp.Database.OpenConnection())
            connection.Execute("PRAGMA user_version = 9;");
        var hashBefore = StoredDatabase.Hash(temp.Database.DatabasePath);

        var decision = EvaluateWithRealOpener(temp, 2);

        var blocked = Assert.IsType<BlockStartup>(decision);
        Assert.Equal("Données créées par une version plus récente", blocked.Problem.Title);
        Assert.Equal(hashBefore, StoredDatabase.Hash(temp.Database.DatabasePath));
    }

    [Fact]
    public void Un_echec_de_copie_de_securite_bloque_le_demarrage_sans_lancer_la_migration()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        File.WriteAllText(temp.Location.BackupDirectory, "occupe");

        var decision = EvaluateWithRealOpener(temp, 3);

        var blocked = Assert.IsType<BlockStartup>(decision);
        Assert.Equal("Mise à jour des données non lancée", blocked.Problem.Title);
        Assert.Equal(1, StoredDatabase.Scalar(temp.Database.DatabasePath, "PRAGMA user_version;"));
    }

    [Fact]
    public void Un_echec_de_migration_bloque_le_demarrage_et_presente_la_copie()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        Migration[] broken = [.. StoredDatabase.Catalog(1), new(2, "cassee", "INSERT INTO test_inexistante (id) VALUES (1);")];

        var decision = StartupGate.Evaluate(
            ["--data-dir", temp.Directory],
            location => OpenInTemporaryFolderOnly(location, broken));

        var blocked = Assert.IsType<BlockStartup>(decision);
        Assert.Equal("La mise à jour des données a échoué", blocked.Problem.Title);
        var copy = Assert.Single(StoredDatabase.Files(temp.Location.BackupDirectory, "*.db"));
        Assert.Contains(copy, blocked.Problem.Message);
    }

    [Fact]
    public void Le_garde_fou_refuse_le_dossier_reel_et_tout_dossier_hors_du_dossier_temporaire_avant_toute_ouverture()
    {
        var real = DataLocation.Default;
        var before = (Directory.Exists(real.RootDirectory), File.Exists(real.DatabasePath), Directory.Exists(real.BackupDirectory));

        // L'exception est levée avant que le moindre DatabaseOpener ne soit construit : aucun accès au disque réel.
        Assert.Throws<InvalidOperationException>(() => OpenInTemporaryFolderOnly(real, StoredDatabase.Catalog(3)));
        Assert.Throws<InvalidOperationException>(() => OpenInTemporaryFolderOnly(new DataLocation(@"C:\BudgetAppTests-hors-temp"), StoredDatabase.Catalog(3)));

        var after = (Directory.Exists(real.RootDirectory), File.Exists(real.DatabasePath), Directory.Exists(real.BackupDirectory));
        Assert.Equal(before, after);
        Assert.False(Directory.Exists(@"C:\BudgetAppTests-hors-temp"));
    }

    [Fact]
    public void Le_dossier_reel_des_donnees_n_est_jamais_touche_par_ces_ouvertures()
    {
        var real = DataLocation.Default;
        var before = (Directory.Exists(real.RootDirectory), File.Exists(real.DatabasePath), Directory.Exists(real.BackupDirectory));

        using var temp = new TemporaryDatabase();
        EvaluateWithRealOpener(temp, 2);
        StartupGate.Evaluate(["--data-dir", "relatif"], new FakeOpen(DatabaseOpenStatus.Ready).Open);

        var after = (Directory.Exists(real.RootDirectory), File.Exists(real.DatabasePath), Directory.Exists(real.BackupDirectory));
        Assert.Equal(before, after);
    }
}
