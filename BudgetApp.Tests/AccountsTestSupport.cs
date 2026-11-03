using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;

namespace BudgetApp.Tests;

// Base temporaire migrée avec le catalogue de PRODUCTION (migration 1) et son dépôt. Le dossier est créé sous le dossier
// temporaire de Windows par TemporaryDatabase, qui le supprime à la fin du test : jamais %LOCALAPPDATA%\BudgetApp.
internal sealed class AccountsDatabase : IDisposable
{
    public static readonly DateOnly CreatedOn = new(2026, 11, 3);

    private readonly TemporaryDatabase _temp = new();

    public AccountsDatabase()
    {
        var result = new MigrationRunner(ProductionMigrations.All).Migrate(_temp.Database);
        Assert.Equal(MigrationStatus.Migrated, result.Status);

        Repository = new AccountRepository(_temp.Database);
    }

    public SqliteDatabase Database => _temp.Database;

    public DataLocation Location => _temp.Location;

    public AccountRepository Repository { get; }

    public static AccountInput Input(
        string? name = "Compte courant",
        long balanceCents = 0,
        string? color = "blue",
        string? icon = null,
        long? limitCents = null)
    {
        return new AccountInput(
            name,
            Money.FromCents(balanceCents),
            color,
            icon,
            limitCents is { } limit ? Money.FromCents(limit) : null);
    }

    /// <summary>Crée un type et le renvoie ; le test échoue si la création est refusée.</summary>
    public AccountType NewType(string name = "Courant")
    {
        var result = Repository.CreateType(name);
        Assert.True(result.IsSaved, $"Création du type « {name} » refusée : {result.Status}.");
        return result.Type!;
    }

    /// <summary>Crée un compte actif et le renvoie ; le test échoue si la création est refusée.</summary>
    public Account NewAccount(string name, long typeId, long balanceCents = 0)
    {
        var result = Repository.CreateAccount(Input(name, balanceCents), typeId, CreatedOn);
        Assert.True(result.IsSaved, $"Création du compte « {name} » refusée : {result.Status}.");
        return result.Account!;
    }

    public void Dispose() => _temp.Dispose();
}
