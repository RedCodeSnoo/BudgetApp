using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using Microsoft.Data.Sqlite;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les effets des opérations sur les comptes et les catégories (§7, §7.4, point 30 du §28, point 25) : suppression d'un compte (opérations propres supprimées,
// virements conservés avec mention et sans nom, atomicité), verrou du solde initial dès qu'une opération existe, suppression d'une catégorie (opérations « sans catégorie »),
// type d'une catégorie non modifiable une fois utilisée.
public class OperationIntegrationTests
{
    private static AccountInput WithInitial(Account account, long initialCents) =>
        new(account.Name, Money.FromCents(initialCents), account.ColorKey, account.IconKey, account.OverdraftLimit);

    // ---- Suppression d'un compte

    [Fact]
    public void Supprimer_un_compte_supprime_ses_depenses_revenus_et_ajustements_et_pas_ceux_des_autres()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        db.SaveExpense(a.Id);
        db.SaveIncome(a.Id);
        db.SaveAdjustment(a.Id);
        var other = db.SaveExpense(b.Id);

        Assert.True(db.Accounts.DeleteAccount(a.Id));

        Assert.Equal(other, Assert.Single(db.Operations.GetOperations()));
    }

    [Fact]
    public void Un_virement_recu_est_conserve_avec_la_mention_compte_d_origine_supprime()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A", 100000);
        var b = db.NewAccount("B", 50000);
        var transfer = db.SaveTransfer(a.Id, b.Id, 20000);
        var balanceBefore = BalanceCalculator.RealBalance(Money.FromCents(50000), b.Id, db.Operations.GetOperationsOfAccount(b.Id), Today);

        Assert.True(db.Accounts.DeleteAccount(a.Id));

        var kept = db.Operations.GetOperation(transfer.Id)!;
        Assert.Null(kept.AccountId);
        Assert.Equal(b.Id, kept.DestinationAccountId);
        Assert.Equal(DeletedAccountMark.SourceDeleted, kept.DeletedMark);
        Assert.Equal(20000, kept.Amount.Cents);
        Assert.Equal(transfer.Description, kept.Description);
        var balanceAfter = BalanceCalculator.RealBalance(Money.FromCents(50000), b.Id, db.Operations.GetOperationsOfAccount(b.Id), Today);
        Assert.Equal(balanceBefore, balanceAfter);
    }

    [Fact]
    public void Un_virement_envoye_garde_son_debit_avec_la_mention_compte_destinataire_supprime()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A", 100000);
        var b = db.NewAccount("B", 50000);
        var transfer = db.SaveTransfer(a.Id, b.Id, 20000);
        var balanceBefore = BalanceCalculator.RealBalance(Money.FromCents(100000), a.Id, db.Operations.GetOperationsOfAccount(a.Id), Today);

        Assert.True(db.Accounts.DeleteAccount(b.Id));

        var kept = db.Operations.GetOperation(transfer.Id)!;
        Assert.Equal(a.Id, kept.AccountId);
        Assert.Null(kept.DestinationAccountId);
        Assert.Equal(DeletedAccountMark.DestinationDeleted, kept.DeletedMark);
        var balanceAfter = BalanceCalculator.RealBalance(Money.FromCents(100000), a.Id, db.Operations.GetOperationsOfAccount(a.Id), Today);
        Assert.Equal(balanceBefore, balanceAfter);
        Assert.Equal(80000, balanceAfter.Cents);
    }

    [Fact]
    public void Un_virement_dont_les_deux_comptes_sont_supprimes_l_un_apres_l_autre_disparait()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var transfer = db.SaveTransfer(a.Id, b.Id);

        Assert.True(db.Accounts.DeleteAccount(a.Id));
        Assert.NotNull(db.Operations.GetOperation(transfer.Id));
        Assert.True(db.Accounts.DeleteAccount(b.Id));

        Assert.Null(db.Operations.GetOperation(transfer.Id));
    }

    [Fact]
    public void Un_compte_archive_peut_etre_supprime_avec_ses_operations()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        db.SaveExpense(a.Id);
        db.Accounts.Archive(a.Id);

        Assert.True(db.Accounts.DeleteAccount(a.Id));

        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Supprimer_un_compte_sans_operation_ou_inexistant_garde_son_comportement()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");

        Assert.True(db.Accounts.DeleteAccount(a.Id));
        Assert.False(db.Accounts.DeleteAccount(a.Id));
        Assert.False(db.Accounts.DeleteAccount(999));
    }

    [Fact]
    public void La_suppression_d_un_compte_est_atomique_en_cas_de_panne()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var expense = db.SaveExpense(a.Id);
        var transfer = db.SaveTransfer(a.Id, b.Id);
        using (var connection = db.Database.OpenConnection())
        {
            connection.Execute("CREATE TRIGGER panne BEFORE DELETE ON accounts BEGIN SELECT RAISE(ABORT, 'panne simulée'); END");
        }

        Assert.Throws<SqliteException>(() => db.Accounts.DeleteAccount(a.Id));

        Assert.Equal(expense, db.Operations.GetOperation(expense.Id));
        Assert.Equal(transfer, db.Operations.GetOperation(transfer.Id));
        Assert.NotNull(db.Accounts.GetAccount(a.Id));
    }

    // ---- Solde initial

    [Fact]
    public void Le_solde_initial_est_modifiable_tant_qu_aucune_operation_ne_concerne_le_compte()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A", 1000);
        var b = db.NewAccount("B", 1000);
        db.SaveExpense(b.Id);

        Assert.True(db.Accounts.UpdateAccount(a.Id, WithInitial(a, 5000), a.TypeId).IsSaved);
    }

    [Theory]
    [InlineData("depense")]
    [InlineData("revenu")]
    [InlineData("ajustement")]
    [InlineData("prevue")]
    public void Le_solde_initial_est_verrouille_des_qu_une_operation_existe(string kind)
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A", 1000);
        switch (kind)
        {
            case "depense": db.SaveExpense(a.Id); break;
            case "revenu": db.SaveIncome(a.Id); break;
            case "ajustement": db.SaveAdjustment(a.Id); break;
            default: db.SaveExpense(a.Id, date: Today.AddDays(60)); break;
        }

        var result = db.Accounts.UpdateAccount(a.Id, WithInitial(a, 5000), a.TypeId);

        Assert.Equal(AccountSaveStatus.InitialBalanceLocked, result.Status);
        Assert.Equal(1000, db.Accounts.GetAccount(a.Id)!.InitialBalance.Cents);
    }

    [Fact]
    public void Un_virement_recu_verrouille_aussi_le_solde_initial_du_destinataire()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B", 1000);
        db.SaveTransfer(a.Id, b.Id);

        Assert.Equal(AccountSaveStatus.InitialBalanceLocked, db.Accounts.UpdateAccount(b.Id, WithInitial(b, 5000), b.TypeId).Status);
    }

    [Fact]
    public void Un_virement_dont_l_autre_compte_est_supprime_verrouille_encore_le_compte_conserve()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B", 1000);
        db.SaveTransfer(a.Id, b.Id);
        db.Accounts.DeleteAccount(a.Id);

        Assert.Equal(AccountSaveStatus.InitialBalanceLocked, db.Accounts.UpdateAccount(b.Id, WithInitial(b, 5000), b.TypeId).Status);
    }

    [Fact]
    public void Garder_le_meme_solde_initial_reste_possible_et_la_suppression_de_la_derniere_operation_le_deverrouille()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A", 1000);
        var operation = db.SaveExpense(a.Id);

        Assert.True(db.Accounts.UpdateAccount(a.Id, new AccountInput("Renommé", Money.FromCents(1000), a.ColorKey, a.IconKey, null), a.TypeId).IsSaved);
        Assert.Equal(AccountSaveStatus.InitialBalanceLocked, db.Accounts.UpdateAccount(a.Id, WithInitial(a, 2000), a.TypeId).Status);

        db.Operations.DeleteOperation(operation.Id);

        Assert.True(db.Accounts.UpdateAccount(a.Id, new AccountInput("Renommé", Money.FromCents(2000), a.ColorKey, a.IconKey, null), a.TypeId).IsSaved);
    }

    [Fact]
    public void La_requete_du_verrou_donne_le_meme_resultat_que_la_definition_de_Core()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A", 1);
        var b = db.NewAccount("B", 1);
        var c = db.NewAccount("C", 1);
        var d = db.NewAccount("D", 1);
        db.SaveExpense(a.Id);
        db.SaveTransfer(b.Id, c.Id);
        db.SaveExpense(d.Id, date: Today.AddDays(90));
        db.Accounts.DeleteAccount(d.Id);
        var operations = db.Operations.GetOperations();

        foreach (var account in new[] { a, b, c })
        {
            var expected = OperationUsage.HasOperations(operations, account.Id);
            var result = db.Accounts.UpdateAccount(account.Id, WithInitial(account, 99), account.TypeId);

            Assert.True(expected);
            Assert.Equal(AccountSaveStatus.InitialBalanceLocked, result.Status);
        }

        var free = db.NewAccount("E", 1);
        Assert.False(OperationUsage.HasOperations(operations, free.Id));
        Assert.True(db.Accounts.UpdateAccount(free.Id, WithInitial(free, 99), free.TypeId).IsSaved);
    }

    // ---- Catégories

    [Fact]
    public void Supprimer_une_categorie_rend_ses_operations_sans_categorie_sans_les_modifier_autrement()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var category = db.NewCategory("Courses");
        var other = db.NewCategory("Loisirs");
        var used = db.SaveExpense(account.Id, 1234, category.Id, new DateOnly(2026, 10, 3), "Marché");
        var unrelated = db.SaveExpense(account.Id, 99, other.Id);

        Assert.True(db.Categories.DeleteCategory(category.Id));

        var after = db.Operations.GetOperation(used.Id)!;
        Assert.Null(after.CategoryId);
        Assert.Equal(used with { CategoryId = null }, after);
        Assert.Equal(unrelated, db.Operations.GetOperation(unrelated.Id));
        Assert.Equal(2, db.Operations.GetOperations().Count);
    }

    [Fact]
    public void Le_type_d_une_categorie_utilisee_n_est_plus_modifiable()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var category = db.NewCategory("Courses");
        var operation = db.SaveExpense(account.Id, categoryId: category.Id);

        var result = db.Categories.UpdateCategory(category.Id, new CategoryInput("Courses", CategoryKind.Income, null, null));

        Assert.Equal(CategorySaveStatus.KindLocked, result.Status);
        Assert.Equal(CategoryKind.Expense, db.Categories.GetCategory(category.Id)!.Kind);

        db.Operations.DeleteOperation(operation.Id);

        Assert.True(db.Categories.UpdateCategory(category.Id, new CategoryInput("Courses", CategoryKind.Income, null, null)).IsSaved);
    }

    [Fact]
    public void Une_categorie_utilisee_reste_modifiable_pour_le_reste_et_desactivable()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var category = db.NewCategory("Courses");
        var operation = db.SaveExpense(account.Id, categoryId: category.Id);

        Assert.True(db.Categories.UpdateCategory(category.Id, new CategoryInput("Alimentation", CategoryKind.Expense, "green", "groceries")).IsSaved);
        Assert.Equal(CategoryChange.Changed, db.Categories.Deactivate(category.Id));

        Assert.Equal(category.Id, db.Operations.GetOperation(operation.Id)!.CategoryId);
    }

    [Fact]
    public void Le_type_d_une_categorie_non_utilisee_est_modifiable_meme_si_d_autres_sont_utilisees()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var used = db.NewCategory("Courses");
        var free = db.NewCategory("Loisirs");
        db.SaveExpense(account.Id, categoryId: used.Id);

        Assert.True(db.Categories.UpdateCategory(free.Id, new CategoryInput("Loisirs", CategoryKind.Income, null, null)).IsSaved);
    }
}
