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
    public void Une_annee_se_decoupe_en_mois_jusqu_a_aujourd_hui()
    {
        var year = new DatePeriod(D(2026, 1, 1), D(2026, 12, 31));

        var slices = BudgetSavings.Slice(ReportPeriodKind.Year, year, D(2026, 11, 20));

        Assert.Equal(SavingsSliceUnit.Month, slices.Unit);
        Assert.True(slices.IsCutAtToday);
        Assert.Equal(11, slices.Slices.Count);
        Assert.Equal(new DatePeriod(D(2026, 11, 1), D(2026, 11, 20)), slices.Slices[^1]); // novembre coupé à aujourd'hui
        Assert.False(BudgetSavings.Slice(ReportPeriodKind.Year, new DatePeriod(D(2025, 1, 1), D(2025, 12, 31)), D(2026, 11, 20)).IsCutAtToday);
    }

    [Fact]
    public void Un_mois_se_decoupe_en_semaines_coupees_au_mois_et_une_semaine_en_jours()
    {
        var november = BudgetSavings.Slice(ReportPeriodKind.Month, CalendarPeriods.MonthContaining(D(2026, 11, 1)), D(2026, 12, 15));
        var week = BudgetSavings.Slice(ReportPeriodKind.Week, CalendarPeriods.WeekContaining(D(2026, 11, 18)), D(2026, 12, 15));

        // Novembre 2026 commence un dimanche : 1er, puis 2–8, 9–15, 16–22, 23–29, 30.
        Assert.Equal([(D(2026, 11, 1), D(2026, 11, 1)), (D(2026, 11, 2), D(2026, 11, 8)), (D(2026, 11, 9), D(2026, 11, 15)), (D(2026, 11, 16), D(2026, 11, 22)),
                (D(2026, 11, 23), D(2026, 11, 29)), (D(2026, 11, 30), D(2026, 11, 30))],
            november.Slices.Select(s => (s.Start, s.End)));
        Assert.Equal((SavingsSliceUnit.Day, 7), (week.Unit, week.Slices.Count));
    }

    [Fact]
    public void Une_periode_libre_longue_se_decoupe_en_mois_courte_en_semaines_future_en_rien()
    {
        var longOne = BudgetSavings.Slice(ReportPeriodKind.Custom, new DatePeriod(D(2026, 1, 15), D(2026, 6, 10)), D(2026, 12, 1));
        var shortOne = BudgetSavings.Slice(ReportPeriodKind.Custom, new DatePeriod(D(2026, 3, 1), D(2026, 3, 31)), D(2026, 12, 1));
        var future = BudgetSavings.Slice(ReportPeriodKind.Custom, new DatePeriod(D(2027, 1, 1), D(2027, 3, 1)), D(2026, 12, 1));

        Assert.Equal((SavingsSliceUnit.Month, 6, D(2026, 1, 15), D(2026, 6, 10)), (longOne.Unit, longOne.Slices.Count, longOne.Slices[0].Start, longOne.Slices[^1].End));
        Assert.Equal(SavingsSliceUnit.Week, shortOne.Unit);
        Assert.Empty(future.Slices);
    }

    [Fact]
    public void Une_tranche_incomplete_compte_son_budget_au_prorata()
    {
        var budgets = new[] { Monthly(10, 30000, D(2026, 1, 1)) };

        var slices = BudgetSavings.Slice(ReportPeriodKind.Month, CalendarPeriods.MonthContaining(D(2026, 11, 1)), D(2026, 11, 15)).Slices;
        var savings = BudgetSavings.ByMonth(budgets, [L(D(2026, 11, 3), 10, 5000)], slices);

        // Trois tranches jusqu'au 15 : 1 jour, 7 jours, 7 jours → 15 jours sur 30, soit 150,00 € de budget.
        Assert.Equal(15000, savings.Sum(s => s.Budget.Cents));
        Assert.Equal(10000, savings[^1].Cumulative.Cents);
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
