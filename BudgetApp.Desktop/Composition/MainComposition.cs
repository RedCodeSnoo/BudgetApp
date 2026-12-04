using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Avalonia.Controls;
using BudgetApp.Desktop.Dialogs;
using BudgetApp.Desktop.ViewModels;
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

namespace BudgetApp.Desktop.Composition;

/// <summary>Ce que la composition rend à l'application : la page principale et le dépôt des séries (génération des occurrences).</summary>
public sealed record MainComposed(MainViewModel Main, SeriesRepository Series, DialogService Dialogs, UpdatesViewModel Updates);

/// <summary>
/// Assemble toutes les pages de l'application sur une base ouverte : dépôts, ViewModels et fenêtres de dialogue. Utilisé par <see cref="App"/> au
/// démarrage ; aucune règle ici, seulement le câblage.
/// </summary>
public static class MainComposition
{
    /// <param name="saveSettings">Enregistre les réglages (thème, barre latérale) ; une panne n'empêche jamais d'utiliser l'application.</param>
    /// <param name="applyTheme">Applique le thème choisi.</param>
    public static MainComposed Build(
        DataLocation location,
        AppSettings settings,
        Action saveSettings,
        Action<bool> applyTheme,
        Window owner,
        TimeProvider clock)
    {
        var database = new SqliteDatabase(location);
        var repository = new AccountRepository(database);
        var categoryRepository = new CategoryRepository(database);
        var operationRepository = new OperationRepository(database);
        var budgetRepository = new BudgetRepository(database);
        var seriesRepository = new SeriesRepository(database);
        var envelopeRepository = new EnvelopeRepository(database);
        var reconciliationRepository = new ReconciliationRepository(database);
        var importRepository = new StatementImportRepository(database);
        DateOnly Today() => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);

        // Les objectifs d'épargne deviennent des projets (refonte du 2026-11-29) : conversion faite une seule fois, sans effet ensuite. Un échec
        // de lecture ou d'écriture ne bloque pas le démarrage (les objectifs restent alors dans leur table, pour une nouvelle tentative).
        try
        {
            envelopeRepository.ConvertSavingsGoals(Today());
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
        }

        var dialogs = new DialogService(owner);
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
            clock);
        var operations = new OperationsViewModel(
            operationRepository,
            repository,
            categoryRepository,
            clock,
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
            clock,
            dialogs.ShowBudgetFormAsync,
            (title, message) => dialogs.ShowMessageAsync(title, message),
            (title, message) => dialogs.ConfirmAsync(title, message, "Confirmer", confirmIsDefault: false));
        var home = new HomeViewModel(
            repository,
            operationRepository,
            categoryRepository,
            clock,
            dialogs.ShowOperationFormAsync,
            (title, message) => dialogs.ShowMessageAsync(title, message),
            (title, message) => dialogs.ConfirmAsync(title, message, "Enregistrer quand même", confirmIsDefault: false),
            today => UpcomingSeries(seriesRepository, repository, categoryRepository, today));
        var recurring = new RecurringViewModel(
            seriesRepository,
            repository,
            categoryRepository,
            operationRepository,
            clock,
            dialogs.ShowSeriesFormAsync,
            (title, message) => dialogs.ShowMessageAsync(title, message),
            (title, message) => dialogs.ConfirmAsync(title, message, "Confirmer", confirmIsDefault: false));
        var savings = new SavingsViewModel(
            repository,
            operationRepository,
            categoryRepository,
            envelopeRepository,
            clock,
            dialogs.ShowEnvelopeFormAsync,
            dialogs.ShowEnvelopeMovementAsync,
            (title, message) => dialogs.ShowMessageAsync(title, message),
            (title, message) => dialogs.ConfirmAsync(title, message, "Supprimer", confirmIsDefault: false, isDestructive: true));

        // Le formulaire d'opération propose les projets depuis la page Opérations et le tableau de bord ; la liste affiche le projet de chaque opération.
        operations.EnvelopeSource = () => envelopeRepository.GetData().Envelopes;
        operations.ProjectSource = () =>
        {
            var data = envelopeRepository.GetData();
            var names = data.Envelopes.ToDictionary(e => e.Id, e => e.Name);
            return data.ProjectOfOperations()
                .Where(link => names.ContainsKey(link.Value))
                .ToDictionary(link => link.Key, link => names[link.Value]);
        };

        // Import de relevés, pointage et rapprochement, objectifs d'épargne (demande de l'utilisateur du 2026-11-25).
        operations.CheckSource = reconciliationRepository.GetChecks;
        operations.PickStatementFile = dialogs.PickStatementFileAsync;
        operations.OpenImport = dialogs.ShowStatementImportAsync;
        operations.ImportFactory = (fileName, text) => new StatementImportViewModel(
            importRepository, repository.GetAccounts(), operationRepository.GetOperations(), categoryRepository.GetCategories(), fileName, text, Today,
            (title, message) => dialogs.ShowMessageAsync(title, message));
        accounts.OpenReconciliation = account => dialogs.ShowReconciliationAsync(new ReconciliationViewModel(
            reconciliationRepository, operationRepository, account, Today, (title, message) => dialogs.ShowMessageAsync(title, message)));
        accounts.Refresh();
        savings.SeriesSource = seriesRepository.GetSeries;
        savings.Refresh();
        home.EnvelopeSource = () => envelopeRepository.GetData().Envelopes;
        home.SeriesSource = seriesRepository.GetSeries;
        home.Refresh();
        // Calendrier jour par jour (demande de l'utilisateur du 2026-11-28) ; son détail s'ouvre par-dessus l'application.
        var calendar = new CalendarViewModel(repository, operationRepository, seriesRepository, categoryRepository, clock);
        // Statistiques : graphiques agrandis par-dessus l'application (demande de l'utilisateur du 2026-12-04).
        var statistics = new StatisticsViewModel(operationRepository, repository, categoryRepository, budgetRepository, clock);
        var forecasts = new ForecastsViewModel(repository, operationRepository, categoryRepository, budgetRepository, seriesRepository, clock);
        var pages = new MainPages(
            Dashboard: home,
            Recurring: recurring,
            Savings: savings,
            Budgets: budgets,
            BudgetSavings: new BudgetSavingsViewModel(operationRepository, repository, categoryRepository, budgetRepository, clock),
            Forecasts: forecasts,
            Statistics: statistics,
            Calendar: calendar);

        MainViewModel? main = null;
        SettingsViewModel? settingsPage = null;
        var data = new DataManagementViewModel(
            new BackupService(database, location, ProductionMigrations.All),
            location.DatabasePath,
            location.BackupDirectory,
            typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?",
            clock,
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
                    saveSettings();
                }

                main?.RefreshCurrentPage();
            },
            new ExportService(database),
            dialogs.PickSaveFileAsync);
        // Mises à jour (décision de l'utilisateur du 2026-11-28) : seule connexion réseau, vers les versions publiées sur GitHub.
        var version = typeof(App).Assembly.GetName().Version ?? new Version(1, 0, 0);
        var checker = new BudgetApp.Infrastructure.Updates.UpdateChecker(BudgetApp.Infrastructure.Updates.UpdateChecker.CreateHttpClient(), version);
        var updates = new UpdatesViewModel(
            version.ToString(3),
            () => checker.CheckAsync(),
            release => checker.DownloadAsync(release, Path.Combine(Path.GetTempPath(), "BudgetApp-mise-a-jour")),
            file =>
            {
                BudgetApp.Infrastructure.Updates.UpdateInstaller.Start(file, Environment.ProcessPath!, Environment.ProcessId);
                (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            },
            UpdatesViewModel.OpenInBrowser,
            BudgetApp.Infrastructure.Updates.UpdateInstaller.CanInstallInPlace);
        settingsPage = new SettingsViewModel(settings.IsDarkTheme, dark =>
        {
            applyTheme(dark);
            settings.IsDarkTheme = dark;
            saveSettings();
        }, data, updates);
        main = new MainViewModel(settings, saveSettings, accounts, categories, operations, pages, settingsPage);
        calendar.ShowOverlay = main.ShowOverlay;
        statistics.ShowOverlay = main.ShowOverlay;
        statistics.CloseOverlay = () => main.CloseOverlayCommand.Execute(null);
        statistics.SeriesSource = seriesRepository.GetSeries;
        forecasts.ShowOverlay = main.ShowOverlay;
        forecasts.CloseOverlay = () => main.CloseOverlayCommand.Execute(null);
        statistics.Refresh();
        calendar.CloseOverlay = () => main.CloseOverlayCommand.Execute(null);
        updates.UpdateFound += found => main.ShowUpdateBanner(found.LatestVersionText);
        return new MainComposed(main, seriesRepository, dialogs, updates);
    }

    // Prochaines occurrences des séries pour le tableau de bord (30 jours, comme les opérations prévues).
    private static IReadOnlyList<UpcomingItem> UpcomingSeries(
        SeriesRepository series, AccountRepository accounts, CategoryRepository categories, DateOnly today)
    {
        try
        {
            var accountList = accounts.GetAccounts();
            var categoryList = categories.GetCategories();
            return UpcomingItem.FromSeries(
                series.GetSeries(),
                accountList.ToDictionary(a => a.Id, a => a.State),
                today,
                today.AddDays(HomeViewModel.UpcomingDays),
                accountList.ToDictionary(a => a.Id, a => a.Name),
                categoryList.ToDictionary(c => c.Id, c => c.Name),
                categoryList.ToDictionary(c => c.Id));
        }
        catch (Exception e) when (e is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            // Le tableau de bord reste utilisable : seules les occurrences récurrentes manquent à la liste « À venir ».
            Trace.TraceWarning($"Opérations récurrentes à venir non lues ({e.GetType().Name}).");
            return [];
        }
    }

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
}
