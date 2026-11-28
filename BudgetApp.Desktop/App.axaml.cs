using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using Avalonia.Threading;
using BudgetApp.Desktop.Composition;
using BudgetApp.Desktop.Startup;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Desktop.Views;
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

            // La base est prête (ouverture protégée ci-dessus) : toutes les pages lisent et écrivent au même emplacement.
            var started = (ContinueStartup)decision;
            var window = new MainWindow();
            var composed = MainComposition.Build(
                started.Location, settings, () => TrySave(store, settings), SetDarkTheme, window, TimeProvider.System);
            var viewModel = composed.Main;
            var dialogs = composed.Dialogs;
            var seriesRepository = composed.Series;

            // Opérations récurrentes : toutes les échéances dues sont créées au lancement, avant l'affichage (§8.5.3) ; l'utilisateur en est informé.
            var startupGenerated = GenerateDueSeries(seriesRepository);
            viewModel.RefreshCurrentPage();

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

            // Recherche d'une nouvelle version au démarrage, sans bloquer l'affichage ; un échec (pas de connexion) reste silencieux.
            window.Opened += async (_, _) => await composed.Updates.CheckAsync();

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