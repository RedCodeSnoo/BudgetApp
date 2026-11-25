using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Savings;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Savings;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Stockage du pointage, des rapprochements, de l'import, des objectifs d'épargne et du report de budget (migration 8), sur base temporaire.
public class BankFeaturesRepositoryTests
{
    [Fact]
    public void Le_pointage_est_propre_a_chaque_compte_d_un_virement()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant");
        var b = db.NewAccount("Livret");
        var transfer = db.SaveTransfer(a.Id, b.Id, 5000);
        var expense = db.SaveExpense(a.Id);
        var checks = new ReconciliationRepository(db.Database);

        Assert.True(checks.SetChecked(transfer.Id, a.Id, true, Today));
        Assert.True(checks.SetChecked(transfer.Id, a.Id, true, Today)); // deux fois : aucun doublon
        Assert.False(checks.SetChecked(expense.Id, b.Id, true, Today)); // la dépense ne concerne pas le livret
        Assert.False(checks.SetChecked(999, a.Id, true, Today));

        Assert.Equal([transfer.Id], checks.GetCheckedIds(a.Id));
        Assert.Empty(checks.GetCheckedIds(b.Id));

        Assert.True(checks.SetChecked(transfer.Id, a.Id, false, Today));
        Assert.Empty(checks.GetCheckedIds(a.Id));
    }

    [Fact]
    public void Supprimer_une_operation_retire_son_pointage()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant");
        var expense = db.SaveExpense(a.Id);
        var checks = new ReconciliationRepository(db.Database);
        checks.SetChecked(expense.Id, a.Id, true, Today);

        Assert.True(db.Operations.DeleteOperation(expense.Id).IsDeleted);

        Assert.Empty(checks.GetChecks());
    }

    [Fact]
    public void Un_rapprochement_n_est_valide_qu_avec_un_ecart_nul()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant", 10000);
        var expense = db.SaveExpense(a.Id, 2500);
        db.SaveExpense(a.Id, 100);
        var checks = new ReconciliationRepository(db.Database);
        checks.SetChecked(expense.Id, a.Id, true, Today);

        Assert.Equal(ReconciliationSaveStatus.NotBalanced, checks.Validate(a.Id, Today, Money.FromCents(7400), Today));
        Assert.Null(checks.GetLast(a.Id));
        Assert.Equal(ReconciliationSaveStatus.Saved, checks.Validate(a.Id, Today, Money.FromCents(7500), Today));
        Assert.Equal(ReconciliationSaveStatus.AccountMissing, checks.Validate(999, Today, Money.Zero, Today));

        var last = checks.GetLast(a.Id)!;
        Assert.Equal((a.Id, Today, 7500L), (last.AccountId, last.StatementDate, last.StatementBalance.Cents));
    }

    [Fact]
    public void L_import_est_tout_ou_rien_et_pointe_les_lignes_demandees()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant");
        var food = db.NewCategory("Courses");
        var import = new StatementImportRepository(db.Database);
        var checks = new ReconciliationRepository(db.Database);

        var refused = import.Import(
            [new ImportItem(Input(OperationType.Expense, "Pain", 120, accountId: a.Id), true), new ImportItem(Input(OperationType.Expense, "Rien", 0, accountId: a.Id), false)],
            Today);
        Assert.Equal((ImportStatus.Invalid, 1), (refused.Status, refused.InvalidIndex!.Value));
        Assert.Empty(db.Operations.GetOperations());

        var result = import.Import(
            [
                new ImportItem(Input(OperationType.Expense, "Pain", 120, accountId: a.Id, categoryId: food.Id), true),
                new ImportItem(Input(OperationType.Income, "Salaire", 200000, accountId: a.Id), false),
            ],
            Today);

        Assert.Equal((ImportStatus.Imported, 2), (result.Status, result.Created));
        var operations = db.Operations.GetOperations();
        Assert.Equal(2, operations.Count);
        var pain = operations.Single(o => o.Description == "Pain");
        Assert.Equal(food.Id, pain.CategoryId);
        Assert.Equal([pain.Id], checks.GetCheckedIds(a.Id));
    }

    [Fact]
    public void Les_objectifs_d_epargne_se_creent_se_modifient_et_se_suppriment()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Livret");
        var goals = new SavingsGoalRepository(db.Database);

        Assert.Equal([SavingsGoalError.TargetNotPositive], goals.Create(new SavingsGoalInput("Voyage", a.Id, Money.Zero, null), Today).Errors);
        var created = goals.Create(new SavingsGoalInput(" Voyage ", a.Id, Money.FromCents(300000), Today.AddMonths(6)), Today);
        Assert.True(created.IsSaved);
        Assert.Equal("Voyage", created.Goal!.Name);
        goals.Create(new SavingsGoalInput("Coussin", a.Id, Money.FromCents(100000), null), Today);

        Assert.Equal(["Voyage", "Coussin"], goals.GetGoals().Select(g => g.Name));

        var updated = goals.Update(created.Goal.Id, new SavingsGoalInput("Voyage Japon", a.Id, Money.FromCents(450000), null), Today);
        Assert.True(updated.IsSaved);
        Assert.Equal(SavingsGoalSaveStatus.NotFound, goals.Update(999, new SavingsGoalInput("x", a.Id, Money.FromCents(1), null), Today).Status);
        var stored = goals.GetGoals().Single(g => g.Id == created.Goal.Id);
        Assert.Equal(("Voyage Japon", 450000L, (DateOnly?)null), (stored.Name, stored.Target.Cents, stored.TargetDate));

        Assert.True(goals.Delete(created.Goal.Id));
        Assert.False(goals.Delete(created.Goal.Id));
        Assert.Single(goals.GetGoals());
    }

    [Fact]
    public void Supprimer_le_compte_supprime_ses_objectifs()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Livret");
        var goals = new SavingsGoalRepository(db.Database);
        goals.Create(new SavingsGoalInput("Voyage", a.Id, Money.FromCents(300000), null), Today);

        Assert.True(db.Accounts.DeleteAccount(a.Id));

        Assert.Empty(goals.GetGoals());
    }

    [Fact]
    public void Le_report_part_du_debut_de_la_periode_en_cours_et_se_desactive()
    {
        using var db = new OperationsDatabase();
        var food = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);
        Assert.False(budgets.SetRollover(food.Id, BudgetPeriodKind.Monthly, true, Today));
        budgets.SetBudget(food.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), Today);

        Assert.True(budgets.SetRollover(food.Id, BudgetPeriodKind.Monthly, true, Today));
        Assert.True(budgets.SetRollover(food.Id, BudgetPeriodKind.Monthly, true, Today.AddMonths(2))); // déjà actif : la date reste
        Assert.Equal(new DateOnly(2026, 11, 1), budgets.GetBudgets().Single().RolloverFrom);

        Assert.True(budgets.SetRollover(food.Id, BudgetPeriodKind.Monthly, false, Today));
        Assert.Null(budgets.GetBudgets().Single().RolloverFrom);
    }
}
