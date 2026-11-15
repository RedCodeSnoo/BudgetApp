using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using BudgetApp.Desktop.Dialogs;
using BudgetApp.Desktop.Startup;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Desktop.Views;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using BudgetApp.Infrastructure.Settings;

namespace BudgetApp.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    /// <summary>Applique immédiatement le thème sombre ou clair, sans tenir compte du thème de Windows.</summary>
    public static void SetDarkTheme(bool dark)
    {
        if (Current is { } app)
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var store = new SettingsStore(SettingsStore.DefaultFilePath);
            var settings = store.Load().Settings;

            // Le thème mémorisé est appliqué avant la création de la fenêtre, pour éviter d'afficher le mauvais thème.
            SetDarkTheme(settings.IsDarkTheme);

            // Ouverture protégée de la base de données, une seule fois par lancement. Tant qu'elle n'est pas utilisable,
            // ni le tableau de bord ni la fenêtre principale ne sont créés : seule la fenêtre d'erreur apparaît.
            var decision = StartupGate.Evaluate(
                desktop.Args ?? [],
                location => new DatabaseOpener(location, new MigrationRunner(ProductionMigrations.All)).Open());

            if (decision is BlockStartup blocked)
            {
                ShowStartupError(desktop, blocked.Problem);
                base.OnFrameworkInitializationCompleted();
                return;
            }

            // La base est prête (ouverture protégée ci-dessus) : le dépôt des comptes lit et écrit au même emplacement.
            var started = (ContinueStartup)decision;
            var database = new SqliteDatabase(started.Location);
            var repository = new AccountRepository(database);
            var categoryRepository = new CategoryRepository(database);
            var operationRepository = new OperationRepository(database);
            var budgetRepository = new BudgetRepository(database);

            var window = new MainWindow();
            var dialogs = new DialogService(window);
            var accounts = new AccountsViewModel(
                repository,
                operationRepository,
                dialogs.ShowAccountFormAsync,
                dialogs.ShowTypeFormAsync,
                (title, message) => dialogs.ShowMessageAsync(title, message),
                (title, message) => dialogs.ConfirmAsync(title, message, "Supprimer", confirmIsDefault: false, isDestructive: true),
                (title, message, confirmLabel) => dialogs.ConfirmAsync(title, message, confirmLabel),
                (title, message, accountName) => dialogs.ConfirmAccountDeletionAsync(title, message, accountName),
                dialogs.ShowOperationFormAsync,
                (title, message) => dialogs.ConfirmAsync(title, message, "Enregistrer quand même", confirmIsDefault: false),
                TimeProvider.System);
            var operations = new OperationsViewModel(
                operationRepository,
                repository,
                categoryRepository,
                TimeProvider.System,
                dialogs.ShowOperationFormAsync,
                (title, message) => dialogs.ShowMessageAsync(title, message),
                (title, message) => dialogs.ConfirmAsync(title, message, "Supprimer", confirmIsDefault: false, isDestructive: true),
                (title, message) => dialogs.ConfirmAsync(title, message, "Enregistrer quand même", confirmIsDefault: false));
            var categories = new CategoriesViewModel(
                categoryRepository,
                operationRepository,
                dialogs.ShowCategoryFormAsync,
                (title, message) => dialogs.ShowMessageAsync(title, message),
                (title, message) => dialogs.ConfirmAsync(title, message, "Supprimer", confirmIsDefault: false, isDestructive: true));
            var budgets = new BudgetsViewModel(
                budgetRepository,
                categoryRepository,
                operationRepository,
                TimeProvider.System,
                dialogs.ShowBudgetFormAsync,
                (title, message) => dialogs.ShowMessageAsync(title, message),
                (title, message) => dialogs.ConfirmAsync(title, message, "Confirmer", confirmIsDefault: false));
            var home = new HomeViewModel(
                repository,
                operationRepository,
                categoryRepository,
                budgetRepository,
                TimeProvider.System,
                dialogs.ShowOperationFormAsync,
                (title, message) => dialogs.ShowMessageAsync(title, message),
                (title, message) => dialogs.ConfirmAsync(title, message, "Enregistrer quand même", confirmIsDefault: false));
            var pages = new MainPages(Dashboard: home, Budgets: budgets);
            MainViewModel? main = null;
            SettingsViewModel? settingsPage = null;
            var data = new DataManagementViewModel(
                new BackupService(database, started.Location, ProductionMigrations.All),
                started.Location.DatabasePath,
                started.Location.BackupDirectory,
                typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?",
                TimeProvider.System,
                () => System.Text.Json.JsonSerializer.Serialize(settings),
                (title, suggested) => dialogs.PickSaveFileAsync(title, suggested, "Sauvegarde BudgetApp", "*" + BackupService.FileExtension),
                title => dialogs.PickOpenFileAsync(title, "Sauvegarde BudgetApp", "*" + BackupService.FileExtension),
                (title, message) => dialogs.ConfirmAsync(title, message, "Restaurer", confirmIsDefault: false, isDestructive: true),
                (title, message) => dialogs.ShowMessageAsync(title, message),
                restoredSettings =>
                {
                    // Réglages de la sauvegarde : seuls le thème et l'état de la barre latérale sont repris (décision D10.3).
                    if (TryReadSettings(restoredSettings) is { } restored)
                    {
                        settings.IsSidebarCollapsed = restored.IsSidebarCollapsed;
                        if (settingsPage is not null)
                            settingsPage.IsDark = restored.IsDarkTheme;
                        TrySave(store, settings);
                    }

                    main?.RefreshCurrentPage();
                });
            settingsPage = new SettingsViewModel(settings.IsDarkTheme, dark =>
            {
                SetDarkTheme(dark);
                settings.IsDarkTheme = dark;
                TrySave(store, settings);
            }, data);
            var viewModel = new MainViewModel(settings, () => TrySave(store, settings), accounts, categories, operations, pages, settingsPage);
            main = viewModel;
            window.DataContext = viewModel;
            window.ApplySettings(settings);

            // Les réglages de fenêtre ne sont enregistrés à la fermeture que si quelque chose a changé depuis l'ouverture :
            // un lancement sans modification n'écrit donc rien (et n'écrase jamais un fichier illisible).
            var sidebarAtStart = viewModel.IsSidebarCollapsed;
            var geometryAtOpen = window.CaptureGeometry();
            window.Opened += (_, _) => geometryAtOpen = window.CaptureGeometry();
            window.Closing += (_, _) =>
            {
                if (window.CaptureGeometry() == geometryAtOpen && viewModel.IsSidebarCollapsed == sidebarAtStart)
                    return;

                window.WriteSettings(settings);
                settings.IsSidebarCollapsed = viewModel.IsSidebarCollapsed;
                TrySave(store, settings);
            };

            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    // Code de sortie de l'application lorsqu'elle s'arrête parce que ses données ne peuvent pas être ouvertes.
    private const int StartupFailureExitCode = 1;

    private static void ShowStartupError(IClassicDesktopStyleApplicationLifetime desktop, StartupProblem problem)
    {
        Trace.TraceError(problem.LogLine);

        var window = new StartupErrorWindow();
        window.DataContext = new StartupErrorViewModel(problem.Title, problem.Message, problem.Details, window.Close);

        desktop.Exit += (_, e) => e.ApplicationExitCode = StartupFailureExitCode;
        desktop.MainWindow = window;
    }

    // Un échec d'écriture (disque plein, droits) ne doit jamais empêcher de fermer ou d'utiliser l'application.
    private static AppSettings? TryReadSettings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static void TrySave(SettingsStore store, AppSettings settings)
    {
        try
        {
            store.Save(settings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Réglages non enregistrés ({e.GetType().Name}).");
        }
    }
}