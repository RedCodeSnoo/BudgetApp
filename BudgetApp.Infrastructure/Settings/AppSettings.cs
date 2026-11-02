namespace BudgetApp.Infrastructure.Settings;

/// <summary>
/// Réglages de l'application mémorisés entre deux lancements (apparence et fenêtre).
/// Ce ne sont pas des données financières : les dimensions peuvent donc être décimales.
/// Les valeurs absentes (null) signifient « pas encore mémorisé » : l'application utilise alors ses valeurs par défaut.
/// </summary>
public sealed record AppSettings
{
    public bool IsDarkTheme { get; set; }

    public bool IsSidebarCollapsed { get; set; }

    public bool IsWindowMaximized { get; set; }

    // Position et taille de la fenêtre en état normal (non agrandie).
    public int? WindowX { get; set; }

    public int? WindowY { get; set; }

    public double? WindowWidth { get; set; }

    public double? WindowHeight { get; set; }
}
