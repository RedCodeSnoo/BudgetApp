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
    public MainViewModel() : this(new AppSettings(), () => { }, null, null)
    {
    }

    /// <param name="accounts">Page « Comptes » ; <c>null</c> pour l'aperçu du concepteur, qui ne doit jamais ouvrir la base.</param>
    /// <param name="categories">Page « Catégories » ; <c>null</c> pour l'aperçu du concepteur, comme <paramref name="accounts"/>.</param>
    public MainViewModel(AppSettings appSettings, Action onSettingsChanged, AccountsViewModel? accounts, CategoriesViewModel? categories)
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

        // Navigation plate (cahier des charges §19) : les pages sont directement accessibles, sans groupe.
        // L'ordre suit celui du §19 pour les pages qui existent : tableau de bord, comptes, catégories, paramètres.
        var items = new List<NavigationItemViewModel> { dashboard };
        if (accounts is not null)
            items.Add(new NavigationItemViewModel("Comptes", "bank", accounts, Select));
        if (categories is not null)
            items.Add(new NavigationItemViewModel("Catégories", "category", categories, Select));
        items.Add(settings);
        Items = items;

        _selectedItem = dashboard;
        dashboard.IsSelected = true;
        CurrentPage = dashboard.Page;
    }

    public IReadOnlyList<NavigationItemViewModel> Items { get; }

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
