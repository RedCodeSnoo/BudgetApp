using BudgetApp.Core.Categories;

namespace BudgetApp.Tests;

// Protège la lecture publique « cette catégorie est-elle utilisée ? » que le formulaire de catégorie affiche (§28 point 25(c)).
public class CategoryUsageQueryTests
{
    [Fact]
    public void Une_categorie_sans_operation_n_est_pas_utilisee()
    {
        using var db = new OperationsDatabase();
        var category = db.NewCategory("Courses");

        Assert.False(db.Operations.IsCategoryUsed(category.Id));
    }

    [Fact]
    public void Une_categorie_devient_utilisee_des_qu_une_operation_la_porte()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var used = db.NewCategory("Courses");
        var other = db.NewCategory("Loisirs");
        db.SaveExpense(account.Id, categoryId: used.Id);

        Assert.True(db.Operations.IsCategoryUsed(used.Id));
        Assert.False(db.Operations.IsCategoryUsed(other.Id));
    }

    [Fact]
    public void Une_operation_prevue_compte_aussi_et_une_categorie_de_revenu_aussi()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var salary = db.NewCategory("Salaire", CategoryKind.Income);
        db.SaveIncome(account.Id, categoryId: salary.Id, date: OperationTestData.Today.AddDays(30));

        Assert.True(db.Operations.IsCategoryUsed(salary.Id));
    }

    [Fact]
    public void Une_categorie_supprimee_ou_inconnue_n_est_pas_utilisee()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var category = db.NewCategory("Courses");
        db.SaveExpense(account.Id, categoryId: category.Id);
        Assert.True(db.Categories.DeleteCategory(category.Id));

        Assert.False(db.Operations.IsCategoryUsed(category.Id));
        Assert.False(db.Operations.IsCategoryUsed(9999));
    }
}
