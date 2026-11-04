using BudgetApp.Core.Categories;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;

namespace BudgetApp.Tests;

// Base temporaire migrée avec le catalogue de PRODUCTION (migrations 1 et 2) et le dépôt des catégories. Le dossier est créé
// sous le dossier temporaire de Windows par TemporaryDatabase, qui le supprime à la fin du test : jamais %LOCALAPPDATA%\BudgetApp.
internal sealed class CategoriesDatabase : IDisposable
{
    private readonly TemporaryDatabase _temp = new();

    public CategoriesDatabase()
    {
        var result = new MigrationRunner(ProductionMigrations.All).Migrate(_temp.Database);
        Assert.Equal(MigrationStatus.Migrated, result.Status);

        Repository = new CategoryRepository(_temp.Database);
    }

    public SqliteDatabase Database => _temp.Database;

    public DataLocation Location => _temp.Location;

    public CategoryRepository Repository { get; }

    public static CategoryInput Input(
        string? name = "Courses",
        CategoryKind kind = CategoryKind.Expense,
        string? color = null,
        string? icon = null)
    {
        return new CategoryInput(name, kind, color, icon);
    }

    /// <summary>Crée une catégorie active et la renvoie ; le test échoue si la création est refusée.</summary>
    public Category NewCategory(string name, CategoryKind kind = CategoryKind.Expense)
    {
        var result = Repository.CreateCategory(Input(name, kind));
        Assert.True(result.IsSaved, $"Création de la catégorie « {name} » refusée : {result.Status}.");
        return result.Category!;
    }

    public void Dispose() => _temp.Dispose();
}
