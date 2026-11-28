using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;

namespace BudgetApp.Tests;

// Économies réalisées par rapport aux budgets, mois par mois et par catégorie (demande de l'utilisateur du 2026-11-29).
public class BudgetSavingsTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static SpendingLine L(DateOnly date, long category, long cents) => new(date, 1, category, Money.FromCents(cents));

    private static Budget Monthly(long category, long cents, DateOnly from, params BudgetVersion[] more) =>
        new(category, category, BudgetPeriodKind.Monthly, [new BudgetVersion(from, Money.FromCents(cents)), .. more]);

    private static readonly IReadOnlyList<DatePeriod> Months = BudgetSavings.MonthsEndingWith(D(2026, 11, 20), 3); // septembre à novembre

    [Fact]
    public void Chaque_mois_l_economie_est_le_budget_moins_les_depenses_des_categories_budgetees_et_le_cumul_s_additionne()
    {
        var budgets = new[] { Monthly(10, 30000, D(2026, 1, 1)), Monthly(11, 10000, D(2026, 10, 1)) };
        var lines = new[]
        {
            L(D(2026, 9, 5), 10, 25000), L(D(2026, 9, 6), 11, 99999), // la catégorie 11 n'a pas encore de budget en septembre
            L(D(2026, 10, 5), 10, 32000), L(D(2026, 10, 6), 11, 4000),
            L(D(2026, 11, 5), 10, 10000), L(D(2026, 11, 6), 12, 77777), // la catégorie 12 n'a jamais de budget
        };

        var months = BudgetSavings.ByMonth(budgets, lines, Months);

        Assert.Equal([D(2026, 9, 1), D(2026, 10, 1), D(2026, 11, 1)], months.Select(m => m.Month.Start));
        Assert.Equal([(30000L, 25000L, 5000L, 5000L), (40000L, 36000L, 4000L, 9000L), (40000L, 10000L, 30000L, 39000L)],
            months.Select(m => (m.Budget.Cents, m.Spent.Cents, m.Saved.Cents, m.Cumulative.Cents)));
        Assert.All(months, m => Assert.True(m.IsRespected));
    }

    [Fact]
    public void Un_depassement_est_une_economie_negative_et_un_mois_sans_budget_n_est_pas_respecte()
    {
        var budgets = new[] { Monthly(10, 30000, D(2026, 10, 1)) };
        var lines = new[] { L(D(2026, 9, 5), 10, 5000), L(D(2026, 10, 5), 10, 35000) };

        var months = BudgetSavings.ByMonth(budgets, lines, Months);

        Assert.False(months[0].HasBudget);
        Assert.Equal(0, months[0].Saved.Cents);
        Assert.False(months[0].IsRespected);
        Assert.Equal((-5000L, false), (months[1].Saved.Cents, months[1].IsRespected));
        Assert.Equal(25000, months[2].Cumulative.Cents); // −50,00 puis +300,00
    }

    [Fact]
    public void Le_filtre_de_categorie_ne_garde_que_ses_budgets_et_ses_depenses()
    {
        var budgets = new[] { Monthly(10, 30000, D(2026, 1, 1)), Monthly(11, 10000, D(2026, 1, 1)) };
        var lines = new[] { L(D(2026, 11, 5), 10, 1000), L(D(2026, 11, 6), 11, 2000) };

        var only = BudgetSavings.ByMonth(budgets, lines, Months, categoryId: 11);

        Assert.Equal((10000L, 2000L, 8000L), (only[2].Budget.Cents, only[2].Spent.Cents, only[2].Saved.Cents));
    }

    [Fact]
    public void Les_budgets_hebdomadaires_servent_a_defaut_de_budget_mensuel()
    {
        var weekly = new Budget(1, 10, BudgetPeriodKind.Weekly, [new BudgetVersion(D(2026, 1, 1), Money.FromCents(7000))]);

        var november = BudgetSavings.ByMonth([weekly], [], [CalendarPeriods.MonthContaining(D(2026, 11, 1))]).Single();

        // Novembre 2026 : 30 jours = quatre semaines et deux jours ; 70,00 € par semaine, soit 10,00 € par jour → 300,00 €.
        Assert.Equal(30000, november.Budget.Cents);
    }

    [Fact]
    public void Les_categories_sont_classees_de_la_plus_grosse_economie_au_plus_gros_depassement()
    {
        var budgets = new[] { Monthly(10, 30000, D(2026, 1, 1)), Monthly(11, 10000, D(2026, 1, 1)), Monthly(12, 5000, D(2026, 11, 1)) };
        var lines = new[]
        {
            L(D(2026, 9, 5), 10, 40000), L(D(2026, 10, 5), 10, 40000), L(D(2026, 11, 5), 10, 10000),
            L(D(2026, 9, 6), 11, 2000), L(D(2026, 10, 6), 11, 2000), L(D(2026, 11, 6), 11, 2000),
            L(D(2026, 11, 7), 12, 5000),
        };

        var byCategory = BudgetSavings.ByCategory(budgets, lines, Months);

        Assert.Equal([(11L, 24000L, 3, 3), (10L, 0L, 3, 1), (12L, 0L, 1, 1)], byCategory.Select(c => (c.CategoryId, c.Saved.Cents, c.MonthsWithBudget, c.MonthsRespected)));
        Assert.Equal((90000L, 90000L), (byCategory[1].Budget.Cents, byCategory[1].Spent.Cents));
    }

    [Fact]
    public void Les_mois_se_suivent_en_finissant_par_le_mois_choisi()
    {
        var months = BudgetSavings.MonthsEndingWith(D(2027, 2, 10), 4);

        Assert.Equal([D(2026, 11, 1), D(2026, 12, 1), D(2027, 1, 1), D(2027, 2, 1)], months.Select(m => m.Start));
        Assert.Equal(D(2027, 2, 28), months[^1].End);
        Assert.Throws<ArgumentOutOfRangeException>(() => BudgetSavings.MonthsEndingWith(D(2027, 2, 10), 0));
    }
}
