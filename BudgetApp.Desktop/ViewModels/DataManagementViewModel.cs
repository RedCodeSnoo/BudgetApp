using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Export;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Section « Données » de la page Paramètres (§17, §18) : emplacement de la base et des copies de sécurité, sauvegarde en un clic (choix du fichier),
/// restauration après une confirmation qui explique que les données actuelles seront remplacées, version de l'application. La sauvegarde et la
/// restauration elles-mêmes sont faites par <see cref="BackupService"/> ; ici, seulement le dialogue avec l'utilisateur.
/// </summary>
public partial class DataManagementViewModel : ViewModelBase
{
    private readonly BackupService _backups;
    private readonly TimeProvider _clock;
    private readonly Func<string> _settingsJson;
    private readonly Func<string, string, Task<string?>> _pickSaveFile;
    private readonly Func<string, Task<string?>> _pickOpenFile;
    private readonly Func<string, string, Task<bool>> _confirm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Action<string?> _onRestored;
    private readonly ExportService? _exports;
    private readonly Func<string, string, string, string, Task<string?>>? _pickExportFile;

    /// <param name="pickSaveFile">Choix du fichier à écrire (titre, nom proposé) ; <c>null</c> si l'utilisateur annule.</param>
    /// <param name="pickOpenFile">Choix du fichier à lire (titre) ; <c>null</c> si l'utilisateur annule.</param>
    /// <param name="onRestored">Appelée après une restauration réussie, avec les réglages contenus dans la sauvegarde (ou <c>null</c>).</param>
    /// <param name="exports">Exports CSV et JSON (phase 15) ; <c>null</c> : la section Export n'apparaît pas.</param>
    /// <param name="pickExportFile">Choix du fichier d'export (titre, nom proposé, nom du type, motif).</param>
    public DataManagementViewModel(
        BackupService backups,
        string databasePath,
        string backupDirectory,
        string appVersion,
        TimeProvider clock,
        Func<string> settingsJson,
        Func<string, string, Task<string?>> pickSaveFile,
        Func<string, Task<string?>> pickOpenFile,
        Func<string, string, Task<bool>> confirm,
        Func<string, string, Task> showMessage,
        Action<string?> onRestored,
        ExportService? exports = null,
        Func<string, string, string, string, Task<string?>>? pickExportFile = null)
    {
        _exports = exports;
        _pickExportFile = pickExportFile;
        _backups = backups;
        _clock = clock;
        _settingsJson = settingsJson;
        _pickSaveFile = pickSaveFile;
        _pickOpenFile = pickOpenFile;
        _confirm = confirm;
        _showMessage = showMessage;
        _onRestored = onRestored;
        DatabasePath = databasePath;
        BackupDirectory = backupDirectory;
        AppVersion = appVersion;
    }

    public string DatabasePath { get; }

    public string BackupDirectory { get; }

    public string AppVersion { get; }

    /// <summary>Résultat de la dernière action (sauvegarde ou restauration), affiché sous les boutons.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string StatusText { get; set; } = string.Empty;

    public bool HasStatus => StatusText.Length > 0;

    public bool CanExport => _exports is not null && _pickExportFile is not null;

    /// <summary>Export CSV des opérations (§17.3) : une ligne par opération, lisible dans un tableur.</summary>
    [RelayCommand]
    private async Task ExportCsvAsync()
    {
        if (!CanExport)
            return;
        var today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        var path = await _pickExportFile!("Exporter les opérations (CSV)", ExportService.SuggestedCsvName(today), "Fichier CSV", "*.csv");
        if (path is null)
            return;

        await Report(() => _exports!.ExportOperationsCsv(path, today), count => $"{count} opération{(count > 1 ? "s" : string.Empty)} exportée{(count > 1 ? "s" : string.Empty)}");
    }

    /// <summary>Export complet (§17.3) : toutes les données, au format JSON documenté.</summary>
    [RelayCommand]
    private async Task ExportJsonAsync()
    {
        if (!CanExport)
            return;
        var now = _clock.GetLocalNow().DateTime;
        var path = await _pickExportFile!("Exporter toutes les données (JSON)", ExportService.SuggestedJsonName(DateOnly.FromDateTime(now)), "Fichier JSON", "*.json");
        if (path is null)
            return;

        await Report(() => _exports!.ExportFull(path, AppVersion, now), count => $"Export complet ({count} ligne{(count > 1 ? "s" : string.Empty)} de données)");
    }

    private async Task Report(Func<ExportResult> export, Func<int, string> describe)
    {
        ExportResult result;
        try
        {
            result = export();
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or System.IO.IOException or UnauthorizedAccessException)
        {
            result = new ExportResult(false, null, 0);
        }

        if (result.IsSuccess)
        {
            StatusText = $"{describe(result.Count)} : {result.Path}";
        }
        else
        {
            StatusText = string.Empty;
            await _showMessage("Export non créé", "Le fichier n'a pas pu être écrit à cet emplacement. Vos données ne sont pas modifiées. Essayez un autre dossier.");
        }
    }

    [RelayCommand]
    private async Task CreateBackupAsync()
    {
        var now = _clock.GetLocalNow().DateTime;
        var path = await _pickSaveFile("Créer une sauvegarde", BackupService.SuggestedFileName(DateOnly.FromDateTime(now)));
        if (path is null)
            return;

        var result = _backups.CreateBackup(path, AppVersion, now, _settingsJson());
        if (result.IsSuccess)
        {
            StatusText = $"Sauvegarde créée : {result.Path}";
        }
        else
        {
            StatusText = string.Empty;
            await _showMessage("Sauvegarde non créée", "La sauvegarde n'a pas pu être écrite à cet emplacement. Vos données ne sont pas modifiées. Essayez un autre dossier.");
        }
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        var path = await _pickOpenFile("Restaurer une sauvegarde");
        if (path is null)
            return;

        if (!await _confirm("Restaurer une sauvegarde", RestoreConfirmation(BackupService.ReadInfo(path))))
            return;

        var result = _backups.Restore(path);
        if (result.IsSuccess)
        {
            StatusText = result.SafetyCopyPath is { } copy
                ? $"Sauvegarde restaurée. Vos données précédentes ont été conservées dans : {copy}"
                : "Sauvegarde restaurée.";
            _onRestored(result.SettingsJson);
            await _showMessage("Sauvegarde restaurée", StatusText);
        }
        else
        {
            await _showMessage("Restauration impossible", Explain(result.Status));
        }
    }

    internal static string RestoreConfirmation(IReadOnlyDictionary<string, string?>? info)
    {
        var origin = info is not null && info.TryGetValue("created_at", out var created) && created is not null
            ? $"Cette sauvegarde a été créée le {created.Replace('T', ' ')} (BudgetApp {info.GetValueOrDefault("app_version") ?? "?"}). "
            : "Ce fichier ne contient pas les informations d'une sauvegarde BudgetApp ; il sera vérifié avant toute restauration. ";
        return origin + "Toutes vos données actuelles (comptes, opérations, catégories, budgets…) seront remplacées par celles de la sauvegarde. "
            + "Une copie de sécurité des données actuelles sera faite juste avant, dans le dossier des copies de sécurité.";
    }

    internal static string Explain(RestoreStatus status) => status switch
    {
        RestoreStatus.NotABackup => "Ce fichier n'est pas une sauvegarde BudgetApp. Vos données n'ont pas été modifiées.",
        RestoreStatus.Unrecognized => "Ce fichier est une base de données qui ne vient pas de BudgetApp. Vos données n'ont pas été modifiées.",
        RestoreStatus.TooNew => "Cette sauvegarde vient d'une version plus récente de BudgetApp. Mettez l'application à jour avant de la restaurer. Vos données n'ont pas été modifiées.",
        RestoreStatus.Corrupt => "Cette sauvegarde est endommagée ou n'a pas pu être préparée. Vos données n'ont pas été modifiées.",
        RestoreStatus.SafetyCopyFailed => "La copie de sécurité de vos données actuelles a échoué : par prudence, rien n'a été restauré. Vos données n'ont pas été modifiées.",
        RestoreStatus.ReplaceFailed => "Le remplacement des données a échoué. Vos données actuelles sont conservées.",
        _ => "La restauration n'a pas pu se faire. Vos données n'ont pas été modifiées.",
    };
}
