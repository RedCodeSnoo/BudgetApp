using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using BudgetApp.Desktop.Dialogs;
using BudgetApp.Desktop.Startup;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Desktop.Views;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Envelopes;
using BudgetApp.Infrastructure.Export;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using BudgetApp.Infrastructure.Recurrences;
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
            var seriesRepository = new SeriesRepository(database);
            var envelopeRepository = new EnvelopeRepository(database);

            // Opérations récurrentes : toutes les échéances dues sont créées au lancement, avant l'affichage (§8.5.3) ; l'utilisateur en est informé.
            var startupGenerated = GenerateDueSeries(seriesRepository);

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
                (title, message) => dialogs.ConfirmAsync(title, message, "Enregistrer quand même", confirmIsDefault: false),
                today => UpcomingSeries(seriesRepository, repository, categoryRepository, today));
            var recurring = new RecurringViewModel(
                seriesRepository,
                repository,
                categoryRepository,
                operationRepository,
                TimeProvider.System,
                dialogs.ShowSeriesFormAsync,
                (title, message) => dialogs.ShowMessageAsync(title, message),
                (title, message) => dialogs.ConfirmAsync(title, message, "Confirmer", confirmIsDefault: false));
            var savings = new SavingsViewModel(
                repository,
                operationRepository,
                categoryRepository,
                envelopeRepository,
                TimeProvider.System,
                dialogs.ShowEnvelopeFormAsync,
                dialogs.ShowEnvelopeMovementAsync,
                (title, message) => dialogs.ShowMessageAsync(title, message),
                (title, message) => dialogs.ConfirmAsync(title, message, "Supprimer", confirmIsDefault: false, isDestructive: true));

            // Le formulaire d'opération propose les enveloppes (phase 12) depuis la page Opérations et le tableau de bord.
            operations.EnvelopeSource = () => envelopeRepository.GetData().Envelopes;
            home.EnvelopeSource = () => envelopeRepository.GetData().Envelopes;
            var budgetSavings = new BudgetSavingsViewModel(operationRepository, repository, categoryRepository, budgetRepository, TimeProvider.System);
            var statistics = new StatisticsViewModel(operationRepository, repository, categoryRepository, budgetRepository, TimeProvider.System);
            var pages = new MainPages(
                Dashboard: home, Recurring: recurring, Savings: savings, Budgets: budgets, BudgetSavings: budgetSavings,
                Forecasts: new ForecastsViewModel(repository, operationRepository, categoryRepository, budgetRepository, seriesRepository, TimeProvider.System),
                Statistics: statistics);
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
                },
                new ExportService(database),
                dialogs.PickSaveFileAsync);
            settingsPage = new SettingsViewModel(settings.IsDarkTheme, dark =>
            {
                SetDarkTheme(dark);
                settings.IsDarkTheme = dark;
                TrySave(store, settings);
            }, data);
            var viewModel = new MainViewModel(settings, () => TrySave(store, settings), accounts, categories, operations, pages, settingsPage);
            main = viewModel;

            // Vérification légère pendant l'utilisation (§8.5.3) : à chaque changement de page et toutes les minutes (passage de minuit, par exemple).
            void AnnounceGenerated(int count)
            {
                if (count > 0)
                    _ = dialogs.ShowMessageAsync(SeriesMessages.GeneratedTitle, SeriesMessages.Generated(count));
            }

            viewModel.BeforePageRefresh = () => AnnounceGenerated(GenerateDueSeries(seriesRepository));
            var seriesTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
            seriesTimer.Tick += (_, _) =>
            {
                var count = GenerateDueSeries(seriesRepository);
                if (count > 0)
                {
                    viewModel.RefreshCurrentPage();
                    AnnounceGenerated(count);
                }
            };
            window.Opened += (_, _) =>
            {
                AnnounceGenerated(startupGenerated);
                seriesTimer.Start();
            };
            window.Closing += (_, _) => seriesTimer.Stop();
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

    // Génère les occurrences dues ; une panne de stockage est consignée et n'empêche jamais d'utiliser l'application (le lot entier est annulé).
    private static int GenerateDueSeries(SeriesRepository series)
    {
        try
        {
            return series.GenerateDue(DateOnly.FromDateTime(TimeProvider.System.GetLocalNow().DateTime));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Opérations récurrentes non générées ({e.GetType().Name}).");
            return 0;
        }
    }

    // Prochaines occurrences des séries pour le tableau de bord (30 jours, comme les opérations prévues).
    private static System.Collections.Generic.IReadOnlyList<UpcomingItem> UpcomingSeries(
        SeriesRepository series, AccountRepository accounts, CategoryRepository categories, DateOnly today)
    {
        try
        {
            var accountList = accounts.GetAccounts();
            return UpcomingItem.FromSeries(
                series.GetSeries(),
                accountList.ToDictionary(a => a.Id, a => a.State),
                today,
                today.AddDays(HomeViewModel.UpcomingDays),
                accountList.ToDictionary(a => a.Id, a => a.Name),
                categories.GetCategories().ToDictionary(c => c.Id, c => c.Name));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            // Le tableau de bord reste utilisable : seules les occurrences récurrentes manquent à la liste « À venir ».
            Trace.TraceWarning($"Opérations récurrentes à venir non lues ({e.GetType().Name}).");
            return [];
        }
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