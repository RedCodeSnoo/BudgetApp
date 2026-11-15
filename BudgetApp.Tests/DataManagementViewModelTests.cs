using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la section « Données » de la page Paramètres (phase 10) : sauvegarde au fichier choisi, annulation, confirmation avant restauration,
// restauration réussie (réglages transmis, message), fichier refusé avec un message clair.
public sealed class DataManagementViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), TemporaryDatabase.DirectoryPrefix + Guid.NewGuid().ToString("N"));
    private readonly OperationsDatabase _db = new();
    private readonly DialogLog _log = new();
    private string? _savePath;
    private string? _openPath;
    private readonly List<string?> _restored = [];

    public DataManagementViewModelTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private DataManagementViewModel Data() => new(
        new BackupService(_db.Database, _db.Location, ProductionMigrations.All),
        _db.Location.DatabasePath,
        _db.Location.BackupDirectory,
        "1.0.0",
        new FixedClock(Today),
        () => "{\"IsDarkTheme\":true}",
        (title, suggested) => Task.FromResult(_savePath),
        title => Task.FromResult(_openPath),
        _log.Confirm,
        _log.ShowMessage,
        json => _restored.Add(json));

    [Fact]
    public async Task Creer_une_sauvegarde_ecrit_le_fichier_choisi_et_l_annonce()
    {
        _db.NewAccount("Courant");
        _savePath = Path.Combine(_folder, "s.budgetapp");
        var data = Data();

        await data.CreateBackupCommand.ExecuteAsync(null);

        Assert.True(File.Exists(_savePath));
        Assert.Contains(_savePath, data.StatusText);
        Assert.Equal("1.0.0", BackupService.ReadInfo(_savePath)!["app_version"]);
    }

    [Fact]
    public async Task Annuler_le_choix_du_fichier_ne_fait_rien()
    {
        var data = Data();

        await data.CreateBackupCommand.ExecuteAsync(null);
        await data.RestoreCommand.ExecuteAsync(null);

        Assert.False(data.HasStatus);
        Assert.Empty(_log.Confirmations);
        Assert.Empty(_log.Messages);
    }

    [Fact]
    public async Task Une_sauvegarde_impossible_a_ecrire_est_annoncee()
    {
        _savePath = Path.Combine(_folder, "dossier-inexistant", "\0invalide.budgetapp");
        var data = Data();

        await data.CreateBackupCommand.ExecuteAsync(null);

        Assert.Equal("Sauvegarde non créée", Assert.Single(_log.Messages).Title);
        Assert.False(data.HasStatus);
    }

    [Fact]
    public async Task La_restauration_demande_confirmation_et_annuler_ne_change_rien()
    {
        _db.NewAccount("Courant");
        _savePath = _openPath = Path.Combine(_folder, "r.budgetapp");
        var data = Data();
        await data.CreateBackupCommand.ExecuteAsync(null);
        _db.NewAccount("Ajouté après");
        _log.ConfirmationAnswer = false;

        await data.RestoreCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(_log.Confirmations);
        Assert.Contains("remplacées", confirmation.Message);
        Assert.Contains("BudgetApp 1.0.0", confirmation.Message);
        Assert.Equal(2, _db.Accounts.GetAccounts().Count);
        Assert.Empty(_restored);
    }

    [Fact]
    public async Task La_restauration_confirmee_remplace_les_donnees_et_transmet_les_reglages()
    {
        _db.NewAccount("Courant");
        _savePath = _openPath = Path.Combine(_folder, "r2.budgetapp");
        var data = Data();
        await data.CreateBackupCommand.ExecuteAsync(null);
        _db.NewAccount("Ajouté après");
        _log.ConfirmationAnswer = true;

        await data.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(["Courant"], _db.Accounts.GetAccounts().Select(account => account.Name));
        Assert.Equal(["{\"IsDarkTheme\":true}"], _restored);
        Assert.Equal("Sauvegarde restaurée", _log.Messages.Single().Title);
        Assert.Contains("avant-restauration", data.StatusText);
    }

    [Fact]
    public async Task Un_fichier_qui_n_est_pas_une_sauvegarde_est_refuse_avec_un_message_clair()
    {
        _db.NewAccount("Courant");
        _openPath = Path.Combine(_folder, "texte.budgetapp");
        File.WriteAllText(_openPath, "bonjour");
        _log.ConfirmationAnswer = true;

        await Data().RestoreCommand.ExecuteAsync(null);

        var message = Assert.Single(_log.Messages);
        Assert.Equal("Restauration impossible", message.Title);
        Assert.Contains("n'est pas une sauvegarde", message.Message);
        Assert.Contains("pas été modifiées", message.Message);
        Assert.Single(_db.Accounts.GetAccounts());
        Assert.Empty(_restored);
    }

    [Theory]
    [InlineData(RestoreStatus.NotABackup)]
    [InlineData(RestoreStatus.Unrecognized)]
    [InlineData(RestoreStatus.TooNew)]
    [InlineData(RestoreStatus.Corrupt)]
    [InlineData(RestoreStatus.SafetyCopyFailed)]
    [InlineData(RestoreStatus.ReplaceFailed)]
    public void Chaque_refus_a_un_message_qui_dit_que_les_donnees_sont_conservees(RestoreStatus status)
    {
        var text = DataManagementViewModel.Explain(status);

        Assert.True(text.Contains("pas été modifiées") || text.Contains("conservées"), text);
    }

    [Fact]
    public void La_confirmation_d_un_fichier_sans_informations_le_dit()
    {
        Assert.Contains("ne contient pas les informations", DataManagementViewModel.RestoreConfirmation(null));
    }

    [Fact]
    public void La_page_parametres_expose_la_section_donnees()
    {
        var settings = new SettingsViewModel(false, _ => { }, Data());

        Assert.True(settings.HasData);
        Assert.False(new SettingsViewModel(false, _ => { }).HasData);
    }
}
