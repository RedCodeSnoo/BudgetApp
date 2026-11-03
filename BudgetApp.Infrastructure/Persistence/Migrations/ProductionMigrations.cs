namespace BudgetApp.Infrastructure.Persistence.Migrations;

/// <summary>
/// Le catalogue des migrations livrées avec l'application.
///
/// Règles :
/// - les versions sont numérotées à partir de 1, sans trou, dans l'ordre ;
/// - une migration déjà livrée n'est jamais modifiée ni supprimée (une garde SHA-256 dans les tests le vérifie) ;
/// - chaque nouvelle migration est ajoutée à la fin de la liste avec son empreinte dans les tests.
///
/// Il est vide pour l'instant : les premières tables seront créées avec les comptes (phase 5).
/// </summary>
public static class ProductionMigrations
{
    public static IReadOnlyList<Migration> All { get; } = Array.AsReadOnly(Array.Empty<Migration>());
}
