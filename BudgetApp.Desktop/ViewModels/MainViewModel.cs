using System;
using System.Collections.Generic;
using BudgetApp.Infrastructure.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private NavigationItemViewModel _selectedItem;

    // Constructeur utilisé uniquement par l'aperçu du concepteur Avalonia.
    public MainViewModel() : this(new AppSettings(), () => { })
    {
    }

    public MainViewModel(AppSettings appSettings, Action onSettingsChanged)
    {
        IsSidebarCollapsed = appSettings.IsSidebarCollapsed;

        // Seules les pages qui existent réellement apparaissent dans la navigation.
        var dashboard = new NavigationItemViewModel("Tableau de bord", "layout-dashboard", new DashboardViewModel(), Select);

        var settingsPage = new SettingsViewModel(appSettings.IsDarkTheme, dark =>
        {
            App.SetDarkTheme(dark);
            appSettings.IsDarkTheme = dark;
            onSettingsChanged();
        });
        var settings = new NavigationItemViewModel("Paramètres", "settings", settingsPage, Select);

        Groups = new List<NavigationGroupViewModel>
        {
            new("Principal", new List<NavigationItemViewModel> { dashboard }),
            new("Configuration", new List<NavigationItemViewModel> { settings }),
        };

        _selectedItem = dashboard;
        dashboard.IsSelected = true;
        CurrentPage = dashboard.Page;
    }

    public IReadOnlyList<NavigationGroupViewModel> Groups { get; }

    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; }

    [ObservableProperty]
    public partial bool IsSidebarCollapsed { get; set; }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    private void Select(NavigationItemViewModel item)
    {
        _selectedItem.IsSelected = false;
        _selectedItem = item;
        item.IsSelected = true;
        CurrentPage = item.Page;
    }
}
