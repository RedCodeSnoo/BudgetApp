namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Une page qui relit ses données dans la base. La fenêtre principale l'appelle à chaque changement de page : une opération créée,
/// modifiée ou supprimée sur une page change les soldes affichés sur une autre, qui doit donc se mettre à jour en s'ouvrant.
/// </summary>
public interface IRefreshablePage
{
    void Refresh();
}
