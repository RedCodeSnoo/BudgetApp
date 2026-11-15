using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le suivi des budgets d'une période (§11, §12) : catégories retenues, comparaison seulement avec un budget, totaux par périodicité.
public class BudgetOverviewTests
{
    private static Money M(long cents) => Money.FromCents(cents);

    private static Category Cat(long id, string name, CategoryKind kind = CategoryKind.Expense, CategoryState state = CategoryState.Active) =>
        new(id, name, kind, state, null, null);

    private static readonly DatePeriod November = CalendarPeriods.MonthContaining(new DateOnly(2026, 11, 1));

    [Fact]
    public void Exemple_du_12_1_avec_une_categorie_sans_budget()
    {
        var categories = new[] { Cat(1, "Courses"), Cat(2, "Restaurants"), Cat(3, "Cadeaux"), Cat(9, "Salaire", CategoryKind.Income) };
        var budgets = new[]
        {
            new Budget(1, 1, BudgetPeriodKind.Monthly, [new BudgetVersion(new DateOnly(2026, 1, 1), M(30000))]),
            new Budget(2, 2, BudgetPeriodKind.Monthly, [new BudgetVersion(new DateOnly(2026, 1, 1), M(10000))]),
            new Budget(3, 3, BudgetPeriodKind.Weekly, [new BudgetVersion(new DateOnly(2026, 1, 1), M(5000))]),
        };
        var lines = new[]
        {
            new SpendingLine(new DateOnly(2026, 11, 3), 1, 1, M(25000)),
            new SpendingLine(new DateOnly(2026, 11, 3), 1, 2, M(13000)),
            new SpendingLine(new DateOnly(2026, 11, 3), 1, 3, M(4000)),
        };

        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, November, categories, budgets, lines);

        Assert.Equal(["Courses", "Restaurants", "Cadeaux"], overview.Lines.Select(line => line.Category.Name));
        Assert.Equal(M(5000), overview.Lines[0].Status!.Remaining);
        Assert.Equal(BudgetState.Exceeded, overview.Lines[1].Status!.State);
        // « Cadeaux » n'a qu'un budget hebdomadaire : dans le suivi mensuel, aucune comparaison.
        Assert.Null(overview.Lines[2].Budget);
        Assert.Null(overview.Lines[2].Status);
        Assert.Equal(M(4000), overview.Lines[2].Spent);
        Assert.Equal(new BudgetTotals(M(40000), M(38000), M(4000), M(2000)), overview.Totals);
    }

    [Fact]
    public void Une_categorie_inactive_n_apparait_que_si_elle_a_un_budget_ou_des_depenses()
    {
        var categories = new[]
        {
            Cat(1, "Vide", state: CategoryState.Inactive),
            Cat(2, "Avec dépense", state: CategoryState.Inactive),
            Cat(3, "Avec budget", state: CategoryState.Inactive),
        };
        var budgets = new[] { new Budget(1, 3, BudgetPeriodKind.Monthly, [new BudgetVersion(new DateOnly(2026, 1, 1), M(100))]) };
        var lines = new[] { new SpendingLine(new DateOnly(2026, 11, 2), 1, 2, M(50)) };

        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, November, categories, budgets, lines);

        Assert.Equal(["Avec dépense", "Avec budget"], overview.Lines.Select(line => line.Category.Name));
    }

    [Fact]
    public void Les_depenses_hors_periode_ne_comptent_pas()
    {
        var categories = new[] { Cat(1, "Courses") };
        var lines = new[] { new SpendingLine(new DateOnly(2026, 10, 31), 1, 1, M(999)), new SpendingLine(new DateOnly(2026, 12, 1), 1, 1, M(999)) };

        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, November, categories, [], lines);

        Assert.Equal(M(0), overview.Lines.Single().Spent);
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => BudgetOverview.Build(BudgetPeriodKind.Monthly, November, null!, [], []));
        Assert.Throws<ArgumentNullException>(() => BudgetOverview.Build(BudgetPeriodKind.Monthly, November, [], null!, []));
        Assert.Throws<ArgumentNullException>(() => BudgetOverview.Build(BudgetPeriodKind.Monthly, November, [], [], null!));
    }
}
