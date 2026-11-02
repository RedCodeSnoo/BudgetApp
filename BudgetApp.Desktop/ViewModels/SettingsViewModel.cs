using System;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Page Paramètres. Pour l'instant : choix manuel du thème clair ou sombre.</summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly Action<bool>? _onDarkThemeChanged;

    public SettingsViewModel(bool isDark, Action<bool> onDarkThemeChanged)
    {
        // État initial (par exemple le thème mémorisé) : il est déjà appliqué, donc rien à notifier ici.
        IsDark = isDark;
        _onDarkThemeChanged = onDarkThemeChanged;
    }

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
