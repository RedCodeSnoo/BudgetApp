using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Base temporaire migrée avec le catalogue de PRODUCTION (migrations 1 à 3) et les trois dépôts. Le dossier est créé sous le dossier
// temporaire de Windows par TemporaryDatabase, qui le supprime à la fin du test : jamais %LOCALAPPDATA%\BudgetApp.
internal sealed class OperationsDatabase : IDisposable
{
    private readonly TemporaryDatabase _temp = new();
    private long _typeId;

    public OperationsDatabase()
    {
        var result = new MigrationRunner(ProductionMigrations.All).Migrate(_temp.Database);
        Assert.Equal(MigrationStatus.Migrated, result.Status);

        Accounts = new AccountRepository(_temp.Database);
        Categories = new CategoryRepository(_temp.Database);
        Operations = new OperationRepository(_temp.Database);
    }

    public SqliteDatabase Database => _temp.Database;

    public DataLocation Location => _temp.Location;

    public AccountRepository Accounts { get; }

    public CategoryRepository Categories { get; }

    public OperationRepository Operations { get; }

    /// <summary>Crée un compte actif (un type « Courant » est créé au premier appel) et le renvoie.</summary>
    public Account NewAccount(string name, long initialBalanceCents = 0)
    {
        if (_typeId == 0)
        {
            var type = Accounts.CreateType("Courant");
            Assert.True(type.IsSaved);
            _typeId = type.Type!.Id;
        }

        var result = Accounts.CreateAccount(AccountsDatabase.Input(name, initialBalanceCents), _typeId, AccountsDatabase.CreatedOn);
        Assert.True(result.IsSaved, $"Création du compte « {name} » refusée : {result.Status}.");
        return result.Account!;
    }

    public Category NewCategory(string name, CategoryKind kind = CategoryKind.Expense)
    {
        var result = Categories.CreateCategory(new CategoryInput(name, kind, null, null));
        Assert.True(result.IsSaved, $"Création de la catégorie « {name} » refusée : {result.Status}.");
        return result.Category!;
    }

    /// <summary>Enregistre une opération et la renvoie ; le test échoue si l'enregistrement est refusé.</summary>
    public Operation Save(OperationInput input)
    {
        var result = Operations.CreateOperation(input, Today);
        Assert.True(result.IsSaved, $"Création de l'opération refusée : {result.Status} {string.Join(",", result.Errors)}.");
        return result.Operation!;
    }

    public Operation SaveExpense(long accountId, long amountCents = 1000, long? categoryId = null, DateOnly? date = null, string description = "Dépense") =>
        Save(Input(OperationType.Expense, description, amountCents, date, accountId, null, categoryId));

    public Operation SaveIncome(long accountId, long amountCents = 1000, long? categoryId = null, DateOnly? date = null) =>
        Save(Input(OperationType.Income, "Revenu", amountCents, date, accountId, null, categoryId));

    public Operation SaveTransfer(long source, long destination, long amountCents = 1000, DateOnly? date = null) =>
        Save(Input(OperationType.Transfer, "Virement", amountCents, date, source, destination));

    public Operation SaveAdjustment(long accountId, long amountCents = -500, DateOnly? date = null) =>
        Save(Input(OperationType.Adjustment, "Ajustement", amountCents, date, accountId, null, null, null, 100000));

    public void Dispose() => _temp.Dispose();
}
