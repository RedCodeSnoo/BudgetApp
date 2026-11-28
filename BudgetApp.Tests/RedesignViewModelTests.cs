using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les données des écrans refaits le 2026-11-18 : budgets mensuels ou hebdomadaires du tableau de bord, données des graphiques (anneaux,
// barres, courbes), comparaison avec la période précédente, pastilles de catégorie. Aujourd'hui : 4 novembre 2026.
public sealed class RedesignViewModelTests : IDisposable
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private readonly OperationsDatabase _db = new();
    private readonly DialogLog _log = new();
    private readonly BudgetRepository _budgets;

    public RedesignViewModelTests() => _budgets = new BudgetRepository(_db.Database);

    public void Dispose() => _db.Dispose();

    private Category NewCategory(string name, string? color, string? icon, CategoryKind kind = CategoryKind.Expense) =>
        _db.Categories.CreateCategory(new CategoryInput(name, kind, color, icon)).Category!;

    private HomeViewModel Home()
    {
        var home = new HomeViewModel(_db.Accounts, _db.Operations, _db.Categories, _budgets, new FixedClock(Today), _log.OpenForm, _log.ShowMessage, _log.Confirm);
        home.Refresh();
        return home;
    }

    [Fact]
    public void Le_tableau_de_bord_bascule_entre_budgets_mensuels_et_hebdomadaires()
    {
        var account = _db.NewAccount("Courant", 100000);
        var courses = NewCategory("Courses", "green", "groceries");
        _budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(40000), D(2026, 11, 1));
        _budgets.SetBudget(courses.Id, BudgetPeriodKind.Weekly, Money.FromCents(10000), D(2026, 11, 1));
        _db.SaveExpense(account.Id, 9000, courses.Id, D(2026, 11, 3));
        _db.SaveExpense(account.Id, 5000, courses.Id, D(2026, 11, 1));
        var home = Home();

        Assert.True(home.IsMonthlyBudgets);
        Assert.Equal("Novembre 2026", home.BudgetPeriodText);
        Assert.Equal("140,00 €", Plain(home.BudgetRows.Single().SpentText));

        home.ShowWeeklyBudgetsCommand.Execute(null);

        Assert.True(home.IsWeeklyBudgets);
        Assert.Equal("Semaine du 2 au 8 novembre 2026", home.BudgetPeriodText);
        var weekly = home.BudgetRows.Single();
        Assert.Equal(("90,00 €", "100,00 €"), (Plain(weekly.SpentText), Plain(weekly.BudgetText)));
        Assert.True(weekly.IsWarn);
        Assert.Equal(("green", "groceries"), (weekly.AvatarColorKey, weekly.AvatarIcon));
    }

    [Theory]
    [InlineData(7900, true, false, false)]
    [InlineData(8500, false, true, false)]
    [InlineData(10000, false, true, false)]
    [InlineData(10001, false, false, true)]
    public void La_couleur_d_un_budget_suit_sa_consommation(long spentCents, bool ok, bool warn, bool over)
    {
        var account = _db.NewAccount("Courant", 100000);
        var loisirs = NewCategory("Loisirs", "red", "leisure");
        _budgets.SetBudget(loisirs.Id, BudgetPeriodKind.Monthly, Money.FromCents(10000), D(2026, 11, 1));
        _db.SaveExpense(account.Id, spentCents, loisirs.Id, D(2026, 11, 2));

        var row = Home().BudgetRows.Single();

        Assert.Equal((ok, warn, over), (row.IsOk, row.IsWarn, row.IsOver));
    }

    [Fact]
    public void Sans_budget_hebdomadaire_le_tableau_de_bord_le_dit()
    {
        _db.NewAccount("Courant", 100000);
        var home = Home();

        home.ShowWeeklyBudgetsCommand.Execute(null);

        Assert.False(home.HasBudgets);
        Assert.Equal("Aucun budget hebdomadaire pour cette semaine (page Budgets).", home.NoBudgetText);
    }

    [Fact]
    public void Le_tableau_de_bord_fournit_l_anneau_des_depenses_et_les_barres_sur_six_mois()
    {
        var account = _db.NewAccount("Courant", 100000);
        var courses = NewCategory("Courses", "green", "groceries");
        var loyer = NewCategory("Loyer", null, null);
        _db.SaveExpense(account.Id, 80000, loyer.Id, D(2026, 11, 2));
        _db.SaveExpense(account.Id, 20000, courses.Id, D(2026, 11, 3));
        _db.SaveIncome(account.Id, 250000, null, D(2026, 10, 28));

        var home = Home();

        Assert.True(home.HasExpenses);
        Assert.Equal(["Loyer", "Courses"], home.ExpenseSlices.Select(s => s.Label));
        Assert.Equal("purple", home.ExpenseSlices[0].ColorKey); // sans couleur : couleur de la palette selon le rang
        Assert.Equal("green", home.ExpenseSlices[1].ColorKey);
        Assert.Equal(("Loyer", "80,0 %", "tag"), (home.TopCategories[0].Name, Plain(home.TopCategories[0].PercentText), home.TopCategories[0].IconKind));
        Assert.Equal(["juin 26", "juil. 26", "août 26", "sept. 26", "oct. 26", "nov. 26"], home.MonthLabels);
        Assert.Equal(2500.0, home.FlowSeries[0].Values[4]);
        Assert.Equal(-1000.0, home.FlowSeries[1].Values[5]); // les dépenses sont dessinées sous zéro
        Assert.Equal("+2 500,00 €", Plain(home.FlowSeries[0].ValueTexts[4]));
        Assert.Equal("Solde du mois", home.FlowOverlays.Single().Name);
    }

    [Fact]
    public void Les_operations_recentes_et_a_venir_ont_la_pastille_de_leur_categorie()
    {
        var a = _db.NewAccount("A", 100000);
        var b = _db.NewAccount("B");
        var courses = NewCategory("Courses", "teal", "groceries");
        _db.SaveExpense(a.Id, 1000, courses.Id, D(2026, 11, 3));
        _db.SaveTransfer(a.Id, b.Id, 1000, D(2026, 11, 2));
        _db.SaveExpense(a.Id, 1000, courses.Id, D(2026, 11, 20));

        var home = Home();

        Assert.Equal(("teal", "groceries"), (home.RecentRows[0].AvatarColorKey, home.RecentRows[0].AvatarIcon));
        Assert.Equal("arrows-exchange", home.RecentRows[1].AvatarIcon);
        Assert.Equal(("teal", "groceries"), (home.UpcomingRows.Single().AvatarColorKey, home.UpcomingRows.Single().AvatarIcon));
        Assert.True(home.UpcomingRows.Single().IsExpense);
    }

    [Fact]
    public void Les_statistiques_preparent_anneaux_comparaison_taux_et_budgets()
    {
        var account = _db.NewAccount("Courant", 100000);
        var categories = Enumerable.Range(1, 8).Select(i => NewCategory("Cat " + i, null, null)).ToList();
        for (var i = 0; i < categories.Count; i++)
            _db.SaveExpense(account.Id, (9 - i) * 1000, categories[i].Id, D(2026, 11, 2));
        _db.SaveExpense(account.Id, 3000, categories[0].Id, D(2026, 10, 2));
        var salaire = NewCategory("Salaire", "green", "salary", CategoryKind.Income);
        _db.SaveIncome(account.Id, 100000, salaire.Id, D(2026, 11, 1));
        _budgets.SetBudget(categories[0].Id, BudgetPeriodKind.Monthly, Money.FromCents(5000), D(2026, 10, 1));

        var page = new StatisticsViewModel(_db.Operations, _db.Accounts, _db.Categories, _budgets, new FixedClock(Today));

        Assert.Equal(7, page.ExpenseSlices.Count); // six catégories et « Autres »
        Assert.Equal("Autres (2 catégories)", page.ExpenseSlices[^1].Label);
        Assert.Equal(8, page.Shares.Count);
        Assert.Equal(("Salaire", "green"), (page.IncomeShares.Single().Name, page.IncomeShares.Single().ColorKey));
        Assert.Equal("56,0 %", Plain(page.SavingsRateText)); // (1 000 − 440) ÷ 1 000
        Assert.Equal("+1 000,00 €", Plain(page.IncomeChangeText));
        Assert.True(page.IsExpenseUp);
        Assert.Equal("par rapport à octobre 2026", page.PreviousPeriodText);
        var first = page.Comparison.First(c => c.Name == "Cat 1");
        Assert.Equal(("30,00 €", "90,00 €", "+60,00 €", "+200,0 %", true), (Plain(first.PreviousText), Plain(first.CurrentText), Plain(first.DifferenceText), Plain(first.ChangeText), first.IsUp));
        Assert.Equal("nouveau", page.Comparison.First(c => c.Name == "Cat 2").ChangeText);
        Assert.True(page.HasBudgetComparison);
        Assert.Equal(["Cat 1"], page.BudgetLabels);
        Assert.Equal([50.0, 90.0], page.BudgetSeries.Select(s => s.Values[0]!.Value));
        Assert.Equal(6, page.MonthLabels.Count);
        Assert.Equal(6, page.BalanceSeries[0].Values.Count);
    }

    [Fact]
    public void Les_statistiques_basculent_entre_mois_et_annee_par_le_selecteur()
    {
        _db.NewAccount("Courant", 100000);
        var page = new StatisticsViewModel(_db.Operations, _db.Accounts, _db.Categories, _budgets, new FixedClock(Today));

        page.ShowYearCommand.Execute(null);
        Assert.True(page.IsYear);
        Assert.Equal("Année 2026", page.PeriodText);
        Assert.Equal(11, page.MonthLabels.Count);

        page.ShowMonthCommand.Execute(null);
        Assert.True(page.IsMonth);
    }

    [Fact]
    public void Les_previsions_raccordent_le_solde_reel_d_aujourd_hui_a_la_prevision()
    {
        var account = _db.NewAccount("Courant", 100000);
        _db.SaveExpense(account.Id, 30000, null, D(2026, 12, 15));
        var page = new ForecastsViewModel(_db.Accounts, _db.Operations, _db.Categories, _budgets, new SeriesRepository(_db.Database), new FixedClock(Today));

        Assert.Equal(6 + 1 + 7, page.BalanceLabels.Count);
        Assert.Equal("auj.", page.BalanceLabels[6]);
        var real = page.BalanceSeries[0];
        var forecast = page.BalanceSeries[1];
        Assert.True(forecast.Dashed);
        Assert.Equal((1000.0, 1000.0), (real.Values[6]!.Value, forecast.Values[6]!.Value));
        Assert.Null(real.Values[7]);
        Assert.Equal(700.0, forecast.Values[8]); // fin décembre
        Assert.Equal(7, page.FlowLabels.Count);
        Assert.Equal(-300.0, page.FlowSeries[1].Values[1]);
        Assert.Equal(-300.0, page.FlowOverlays.Single().Values[1]); // variation du solde de décembre
    }

    [Fact]
    public void Les_pastilles_suivent_la_categorie_et_le_type_d_operation()
    {
        var categories = new Dictionary<long, Category> { [10] = new(10, "Courses", CategoryKind.Expense, CategoryState.Active, "green", "groceries") };

        Assert.Equal(new CategoryLook("green", "groceries"), CategoryLooks.ForOperation(Operation(1, categoryId: 10), categories));
        Assert.Equal(new CategoryLook("gray", "tag"), CategoryLooks.ForOperation(Operation(1), categories));
        Assert.Equal(new CategoryLook("blue", "arrows-exchange"), CategoryLooks.ForOperation(Transfer(1, 1, 2), categories));
        Assert.Equal(new CategoryLook("gray", "scale"), CategoryLooks.ForOperation(Operation(1, OperationType.Adjustment, -100), categories));
        Assert.Equal(new CategoryLook("gray", "tag"), CategoryLooks.ForOperation(Operation(1, categoryId: 10), categories, new SplitPart("x", null, Money.FromCents(1))));
        Assert.Equal("green", CategoryLooks.ChartColor(10, categories, 3));
        Assert.Equal("teal", CategoryLooks.ChartColor(99, categories, 2));
        Assert.Equal("purple", CategoryLooks.ChartColor(null, categories, 10));
        Assert.Equal("Sans catégorie", CategoryLooks.Name(null, categories));
    }

    [Theory]
    [InlineData(2026, 1, "janv. 26")]
    [InlineData(2026, 8, "août 26")]
    [InlineData(2027, 12, "déc. 27")]
    [InlineData(2005, 6, "juin 05")]
    public void Les_mois_abreges_des_graphiques(int year, int month, string expected)
    {
        Assert.Equal(expected, FrenchDate.ShortMonth(new DateOnly(year, month, 1)));
    }
}
