using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using BudgetApp.Infrastructure.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Section « Mises à jour » des Paramètres (demande de l'utilisateur du 2026-11-28) : version installée, recherche d'une nouvelle version sur
/// GitHub (au démarrage et à la demande), notes de version, installation en un clic pour l'application publiée, sinon lien vers la page.
/// </summary>
public partial class UpdatesViewModel : ViewModelBase
{
    private readonly Func<Task<UpdateCheckResult>> _check;
    private readonly Func<ReleaseInfo, Task<string>> _download;
    private readonly Action<string> _install;
    private readonly Action<string> _openPage;
    private readonly bool _canInstall;

    public UpdatesViewModel(
        string currentVersion,
        Func<Task<UpdateCheckResult>> check,
        Func<ReleaseInfo, Task<string>> download,
        Action<string> install,
        Action<string> openPage,
        bool canInstall)
    {
        CurrentVersionText = currentVersion;
        _check = check;
        _download = download;
        _install = install;
        _openPage = openPage;
        _canInstall = canInstall;
        StatusText = "Pas encore vérifié.";
    }

    /// <summary>Prévient le reste de l'application qu'une version est disponible (bandeau en haut de la fenêtre).</summary>
    public event Action<UpdatesViewModel>? UpdateFound;

    public string CurrentVersionText { get; }

    public string RepositoryText => $"github.com/{UpdateChecker.Repository}";

    [ObservableProperty]
    public partial string StatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsAvailable { get; set; }

    [ObservableProperty]
    public partial string LatestVersionText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ReleaseNotes { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ReleaseInfo? Release { get; set; }

    public bool HasNotes => ReleaseNotes.Length > 0;

    /// <summary>L'installation en un clic n'est possible que pour l'application publiée, et si la version contient l'exécutable vérifiable.</summary>
    public bool CanInstall => IsAvailable && _canInstall && Release is { ExeUrl: not null, Sha256Url: not null };

    public bool ShowPageOnly => IsAvailable && !CanInstall;

    partial void OnReleaseNotesChanged(string value) => OnPropertyChanged(nameof(HasNotes));

    partial void OnIsAvailableChanged(bool value) => Refresh();

    partial void OnReleaseChanged(ReleaseInfo? value) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(CanInstall));
        OnPropertyChanged(nameof(ShowPageOnly));
    }

    [RelayCommand]
    public async Task CheckAsync()
    {
        if (IsBusy)
            return;
        IsBusy = true;
        StatusText = "Recherche d'une nouvelle version…";
        try
        {
            var result = await _check();
            Release = result.Release;
            IsAvailable = result.IsAvailable;
            switch (result.Status)
            {
                case UpdateCheckStatus.Available:
                    LatestVersionText = result.Release!.Version.ToString(3);
                    ReleaseNotes = result.Release.Notes.Trim();
                    StatusText = $"La version {LatestVersionText} est disponible (vous avez la {CurrentVersionText}).";
                    UpdateFound?.Invoke(this);
                    break;
                case UpdateCheckStatus.UpToDate:
                    ReleaseNotes = string.Empty;
                    StatusText = $"BudgetApp est à jour (version {CurrentVersionText}).";
                    break;
                default:
                    ReleaseNotes = string.Empty;
                    StatusText = "Vérification impossible : " + (result.Error ?? "erreur inconnue.");
                    break;
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        if (Release is null || IsBusy)
            return;
        IsBusy = true;
        StatusText = "Téléchargement de la nouvelle version…";
        try
        {
            var file = await _download(Release);
            StatusText = "Installation : BudgetApp va se fermer puis se relancer.";
            _install(file);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            StatusText = "La mise à jour n'a pas pu être installée : " + e.Message + " Vous pouvez la télécharger depuis la page de la version.";
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenPage() => _openPage(Release?.PageUrl ?? $"https://github.com/{UpdateChecker.Repository}/releases");

    /// <summary>Ouvre une adresse dans le navigateur de l'utilisateur.</summary>
    public static void OpenInBrowser(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
}
