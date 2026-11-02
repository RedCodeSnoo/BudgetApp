using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private NavigationItemViewModel _selectedItem;

    public MainViewModel()
    {
        // Seules les pages qui existent réellement apparaissent dans la navigation.
        var dashboard = new NavigationItemViewModel("Tableau de bord", "layout-dashboard", new DashboardViewModel(), Select);

        var settings = new NavigationItemViewModel("Paramètres", "settings", new SettingsViewModel(App.SetDarkTheme), Select);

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
