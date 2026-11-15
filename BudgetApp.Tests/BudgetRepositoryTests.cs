using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;
using BudgetApp.Infrastructure.Budgets;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le stockage des budgets (migration 4) : création, historique des montants, modification le même jour, suppression qui garde le passé,
// refus (montant négatif, catégorie absente, de revenu ou inactive), suppression d'une catégorie, contraintes de la base.
public class BudgetRepositoryTests
{
    private static Money M(long cents) => Money.FromCents(cents);

    [Fact]
    public void Definir_un_budget_le_cree_avec_une_version_datee_du_jour()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);

        Assert.Equal(BudgetSaveStatus.Saved, budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(40000), Today));

        var budget = Assert.Single(budgets.GetBudgets());
        Assert.Equal(courses.Id, budget.CategoryId);
        Assert.Equal(BudgetPeriodKind.Monthly, budget.Kind);
        Assert.Equal([new BudgetVersion(Today, M(40000))], budget.Versions);
    }

    [Fact]
    public void Une_categorie_peut_avoir_un_budget_hebdomadaire_et_un_mensuel()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);

        budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, M(10000), Today);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(40000), Today);

        Assert.Equal(2, budgets.GetBudgets().Count);
    }

    [Fact]
    public void Modifier_un_autre_jour_ajoute_une_version_et_garde_l_historique()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);
        var earlier = new DateOnly(2026, 9, 10);

        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(30000), earlier);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(35000), Today);

        var budget = Assert.Single(budgets.GetBudgets());
        Assert.Equal(M(30000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 10, 1))));
        Assert.Equal(M(35000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(Today)));
    }

    [Fact]
    public void Modifier_le_meme_jour_remplace_la_version_du_jour()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);

        budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, M(10000), Today);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, M(12000), Today);

        Assert.Equal([new BudgetVersion(Today, M(12000))], Assert.Single(budgets.GetBudgets()).Versions);
    }

    [Fact]
    public void Un_budget_a_zero_est_accepte_et_un_montant_negatif_refuse()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);

        Assert.Equal(BudgetSaveStatus.Saved, budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, M(0), Today));
        Assert.Equal(BudgetSaveStatus.InvalidAmount, budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(-1), Today));
        Assert.Single(budgets.GetBudgets());
    }

    [Fact]
    public void Une_categorie_absente_de_revenu_ou_inactive_ne_recoit_pas_de_nouveau_budget()
    {
        using var db = new OperationsDatabase();
        var salaire = db.NewCategory("Salaire", CategoryKind.Income);
        var old = db.NewCategory("Ancienne");
        db.Categories.Deactivate(old.Id);
        var budgets = new BudgetRepository(db.Database);

        Assert.Equal(BudgetSaveStatus.CategoryMissing, budgets.SetBudget(999, BudgetPeriodKind.Weekly, M(100), Today));
        Assert.Equal(BudgetSaveStatus.NotExpenseCategory, budgets.SetBudget(salaire.Id, BudgetPeriodKind.Weekly, M(100), Today));
        Assert.Equal(BudgetSaveStatus.CategoryInactive, budgets.SetBudget(old.Id, BudgetPeriodKind.Weekly, M(100), Today));
        Assert.Empty(budgets.GetBudgets());
    }

    [Fact]
    public void Le_budget_d_une_categorie_devenue_inactive_reste_modifiable()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, M(100), Today);
        db.Categories.Deactivate(courses.Id);

        Assert.Equal(BudgetSaveStatus.Saved, budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, M(200), Today));
    }

    [Fact]
    public void Supprimer_un_budget_garde_les_periodes_passees()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(30000), new DateOnly(2026, 9, 1));

        Assert.True(budgets.RemoveBudget(courses.Id, BudgetPeriodKind.Monthly, Today));

        var budget = Assert.Single(budgets.GetBudgets());
        Assert.Equal(M(30000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 10, 1))));
        Assert.Null(BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(Today)));
        Assert.False(budgets.RemoveBudget(courses.Id, BudgetPeriodKind.Monthly, Today));
    }

    [Fact]
    public void Supprimer_un_budget_cree_le_jour_meme_le_fait_disparaitre()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, M(100), Today);

        Assert.True(budgets.RemoveBudget(courses.Id, BudgetPeriodKind.Weekly, Today));

        Assert.Empty(budgets.GetBudgets());
    }

    [Fact]
    public void Supprimer_un_budget_inexistant_ne_fait_rien()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");

        Assert.False(new BudgetRepository(db.Database).RemoveBudget(courses.Id, BudgetPeriodKind.Weekly, Today));
    }

    [Fact]
    public void Redefinir_un_budget_supprime_le_reprend_avec_le_nouveau_montant()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(30000), new DateOnly(2026, 9, 1));
        budgets.RemoveBudget(courses.Id, BudgetPeriodKind.Monthly, new DateOnly(2026, 10, 1));

        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(50000), Today);

        var budget = Assert.Single(budgets.GetBudgets());
        Assert.Null(BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 10, 15))));
        Assert.Equal(M(50000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(Today)));
    }

    [Fact]
    public void Supprimer_la_categorie_supprime_ses_budgets()
    {
        using var db = new OperationsDatabase();
        var courses = db.NewCategory("Courses");
        var budgets = new BudgetRepository(db.Database);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, M(30000), Today);

        Assert.True(db.Categories.DeleteCategory(courses.Id));

        Assert.Empty(budgets.GetBudgets());
        using var connection = db.Database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM budget_versions;";
        Assert.Equal(0L, (long)command.ExecuteScalar()!);
    }

    [Theory]
    [InlineData("INSERT INTO budgets (category_id, period_kind) VALUES (1, 2);")]
    [InlineData("INSERT INTO budgets (category_id, period_kind) VALUES (1, 0); INSERT INTO budgets (category_id, period_kind) VALUES (1, 0);")]
    [InlineData("INSERT INTO budgets (category_id, period_kind) VALUES (1, 0); INSERT INTO budget_versions (budget_id, effective_from, amount_cents) VALUES (last_insert_rowid(), '2026-11-04', -1);")]
    [InlineData("INSERT INTO budgets (category_id, period_kind) VALUES (1, 0); INSERT INTO budget_versions (budget_id, effective_from, amount_cents) VALUES (last_insert_rowid(), '2026-11-04', 1.5);")]
    [InlineData("INSERT INTO budgets (category_id, period_kind) VALUES (1, 0); INSERT INTO budget_versions (budget_id, effective_from, amount_cents) VALUES (last_insert_rowid(), '04/11/2026', 1);")]
    [InlineData("INSERT INTO budgets (category_id, period_kind) VALUES (999, 0);")]
    public void La_base_refuse_un_budget_incoherent(string sql)
    {
        using var db = new OperationsDatabase();
        db.NewCategory("Courses");
        using var connection = db.Database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => command.ExecuteNonQuery());
    }

    [Fact]
    public void Un_argument_nul_au_constructeur_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => new BudgetRepository(null!));
    }
}
