using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Page Paramètres : choix du thème clair ou sombre et, dans l'application, section « Données » (sauvegarde, restauration, export).</summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly Action<bool>? _onDarkThemeChanged;

    public SettingsViewModel(bool isDark, Action<bool> onDarkThemeChanged, DataManagementViewModel? data = null, UpdatesViewModel? updates = null)
    {
        Data = data;
        Updates = updates;
        // État initial (par exemple le thème mémorisé) : il est déjà appliqué, donc rien à notifier ici.
        IsDark = isDark;
        _onDarkThemeChanged = onDarkThemeChanged;
    }

    /// <summary>Section « Données » ; <c>null</c> pour l'aperçu du concepteur, qui n'a pas de base.</summary>
    public DataManagementViewModel? Data { get; }

    public bool HasData => Data is not null;

    /// <summary>Section « Mises à jour » ; <c>null</c> pour l'aperçu du concepteur.</summary>
    public UpdatesViewModel? Updates { get; }

    public bool HasUpdates => Updates is not null;

    [ObservableProperty]
    public partial bool IsDark { get; set; }

    // Les deux boutons radio « Clair » et « Sombre » reposent sur la même valeur.
    public bool IsLight
    {
        get => !IsDark;
        set
        {
            if (value)
                IsDark = false;
        }
    }

    partial void OnIsDarkChanged(bool value)
    {
        OnPropertyChanged(nameof(IsLight));
        _onDarkThemeChanged?.Invoke(value);
    }
}
