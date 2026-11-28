using System;
using System.Collections.Generic;
using BudgetApp.Infrastructure.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Pages ajoutées à partir de la phase 8, toutes facultatives : une page absente n'apparaît pas dans la navigation (§19 : seules les pages qui
/// fonctionnent y figurent). <see cref="Dashboard"/> remplace le tableau de bord vide quand il est fourni.
/// </summary>
public sealed record MainPages(
    ViewModelBase? Dashboard = null,
    ViewModelBase? Recurring = null,
    ViewModelBase? Savings = null,
    ViewModelBase? Budgets = null,
    ViewModelBase? BudgetSavings = null,
    ViewModelBase? Forecasts = null,
    ViewModelBase? Statistics = null,
    ViewModelBase? Calendar = null);

public partial class MainViewModel : ViewModelBase
{
    private NavigationItemViewModel _selectedItem;

    // Constructeur utilisé uniquement par l'aperçu du concepteur Avalonia.
    public MainViewModel() : this(new AppSettings(), () => { }, null, null, null)
    {
    }

    /// <param name="accounts">Page « Comptes » ; <c>null</c> pour l'aperçu du concepteur, qui ne doit jamais ouvrir la base.</param>
    /// <param name="categories">Page « Catégories » ; <c>null</c> pour l'aperçu du concepteur, comme <paramref name="accounts"/>.</param>
    /// <param name="operations">Page « Opérations » ; <c>null</c> pour l'aperçu du concepteur, comme <paramref name="accounts"/>.</param>
    /// <param name="pages">Pages des phases 8 et suivantes ; <c>null</c> : aucune.</param>
    /// <param name="settingsPage">Page « Paramètres » fournie par l'application (sauvegarde, export) ; <c>null</c> : page du thème seule.</param>
    public MainViewModel(
        AppSettings appSettings,
        Action onSettingsChanged,
        AccountsViewModel? accounts,
        CategoriesViewModel? categories,
        OperationsViewModel? operations,
        MainPages? pages = null,
        SettingsViewModel? settingsPage = null)
    {
        IsSidebarCollapsed = appSettings.IsSidebarCollapsed;
        pages ??= new MainPages();

        // Seules les pages qui existent réellement apparaissent dans la navigation.
        var dashboard = new NavigationItemViewModel("Tableau de bord", "layout-dashboard", pages.Dashboard ?? new DashboardViewModel(), Select);

        settingsPage ??= new SettingsViewModel(appSettings.IsDarkTheme, dark =>
        {
            App.SetDarkTheme(dark);
            appSettings.IsDarkTheme = dark;
            onSettingsChanged();
        });
        var settings = new NavigationItemViewModel("Paramètres", "settings", settingsPage, Select);

        // Navigation plate (cahier des charges §19) : les pages sont directement accessibles, sans groupe, dans l'ordre du §19.
        var items = new List<NavigationItemViewModel> { dashboard };
        void Add(string title, string icon, ViewModelBase? page)
        {
            if (page is not null)
                items.Add(new NavigationItemViewModel(title, icon, page, Select));
        }

        Add("Opérations", "wallet", operations);
        Add("Opérations récurrentes", "repeat", pages.Recurring);
        Add("Calendrier", "calendar", pages.Calendar);
        Add("Comptes", "bank", accounts);
        Add("Épargne", "piggy-bank", pages.Savings);
        Add("Budgets", "target", pages.Budgets);
        Add("Économies budgétaires", "scale", pages.BudgetSavings);
        Add("Prévisions et cash flow", "trending-up", pages.Forecasts);
        Add("Statistiques", "chart-bar", pages.Statistics);
        Add("Catégories", "category", categories);
        items.Add(settings);
        Items = items;

        _selectedItem = dashboard;
        dashboard.IsSelected = true;
        CurrentPage = dashboard.Page;
        if (dashboard.Page is IRefreshablePage refreshable)
            refreshable.Refresh();
    }

    public IReadOnlyList<NavigationItemViewModel> Items { get; }

    [ObservableProperty]
    public partial ViewModelBase CurrentPage { get; set; }

    [ObservableProperty]
    public partial bool IsSidebarCollapsed { get; set; }

    /// <summary>
    /// Fenêtre affichée par-dessus toute l'application, fond flouté (détail d'une journée du calendrier). Un clic à côté ou Échap la ferme.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOverlay))]
    public partial ViewModelBase? Overlay { get; set; }

    public bool HasOverlay => Overlay is not null;

    public void ShowOverlay(ViewModelBase content) => Overlay = content;

    /// <summary>Bandeau « nouvelle version disponible », affiché quand la recherche de mises à jour en trouve une.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateBanner))]
    public partial string UpdateBannerText { get; set; } = string.Empty;

    public bool HasUpdateBanner => UpdateBannerText.Length > 0;

    public void ShowUpdateBanner(string version) =>
        UpdateBannerText = $"La version {version} de BudgetApp est disponible.";

    [RelayCommand]
    private void OpenUpdates()
    {
        UpdateBannerText = string.Empty;
        Select(Items[^1]);
    }

    [RelayCommand]
    private void DismissUpdateBanner() => UpdateBannerText = string.Empty;

    [RelayCommand]
    private void CloseOverlay() => Overlay = null;

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    /// <summary>
    /// Appelée avant qu'une page relise ses données (changement de page, actualisation) : l'application y génère les occurrences dues des
    /// opérations récurrentes, pour que la page affiche des données à jour (§8.5.3, vérification légère pendant l'utilisation).
    /// </summary>
    public Action? BeforePageRefresh { get; set; }

    /// <summary>Relit les données de la page affichée (après une restauration, par exemple).</summary>
    public void RefreshCurrentPage()
    {
        BeforePageRefresh?.Invoke();
        if (CurrentPage is IRefreshablePage page)
            page.Refresh();
    }

    private void Select(NavigationItemViewModel item)
    {
        Overlay = null;
        _selectedItem.IsSelected = false;
        _selectedItem = item;
        item.IsSelected = true;

        // Une opération créée, modifiée ou supprimée sur une page change les soldes d'une autre : la page qui s'ouvre relit ses données.
        BeforePageRefresh?.Invoke();
        if (item.Page is IRefreshablePage page)
            page.Refresh();

        CurrentPage = item.Page;
    }
}
