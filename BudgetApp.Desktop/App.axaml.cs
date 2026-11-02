using System;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Desktop.Views;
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

            var viewModel = new MainViewModel(settings, () => TrySave(store, settings));
            var window = new MainWindow { DataContext = viewModel };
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

    // Un échec d'écriture (disque plein, droits) ne doit jamais empêcher de fermer ou d'utiliser l'application.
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