using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Calculs ajoutés par la refonte visuelle (2026-11-18) : regroupement « Autres », revenus par catégorie, taux d'épargne, comparaison de périodes.
public class StatisticsExtrasTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static SpendingLine L(DateOnly date, long? category, long cents) => new(date, 1, category, Money.FromCents(cents));

    private static readonly DatePeriod November = CalendarPeriods.MonthContaining(D(2026, 11, 4));
    private static readonly DatePeriod October = CalendarPeriods.MonthContaining(D(2026, 10, 4));

    [Fact]
    public void Les_petites_categories_sont_regroupees_sans_changer_le_total()
    {
        var shares = Statistics.CategoryBreakdown(
            [L(D(2026, 11, 1), 1, 500), L(D(2026, 11, 1), 2, 300), L(D(2026, 11, 1), 3, 100), L(D(2026, 11, 1), 4, 60), L(D(2026, 11, 1), null, 40)], November);

        var grouped = Statistics.Group(shares, 2);

        Assert.Equal([1L, 2L], grouped.Top.Select(s => s.CategoryId!.Value));
        Assert.Equal((200L, 200L, 3), (grouped.Others.Cents, grouped.OthersPercentTenths!.Value, grouped.OthersCount));
        Assert.Equal(1000, grouped.Top.Sum(s => s.Amount.Cents) + grouped.Others.Cents);
    }

    [Fact]
    public void Un_seul_reste_n_est_pas_regroupe()
    {
        var shares = Statistics.CategoryBreakdown([L(D(2026, 11, 1), 1, 500), L(D(2026, 11, 1), 2, 300), L(D(2026, 11, 1), 3, 100)], November);

        var grouped = Statistics.Group(shares, 2);

        Assert.Equal(3, grouped.Top.Count);
        Assert.Equal(0, grouped.OthersCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => Statistics.Group(shares, 0));
    }

    [Fact]
    public void Les_revenus_par_categorie_excluent_prevus_virements_et_autres_comptes()
    {
        var ops = new[]
        {
            Operation(1, OperationType.Income, 200000, D(2026, 11, 1), 1, categoryId: 11),
            Operation(2, OperationType.Income, 5000, D(2026, 11, 2), 1),
            Operation(3, OperationType.Income, 99999, D(2026, 11, 20), 1, categoryId: 11),
            Operation(4, OperationType.Income, 7000, D(2026, 11, 2), 2, categoryId: 11),
            Transfer(5, 1, 2, 50000, D(2026, 11, 3)),
            Operation(6, OperationType.Expense, 1000, D(2026, 11, 3), 1, categoryId: 10),
        };

        var shares = Statistics.IncomeBreakdown(ops, November, Today, accountId: 1);

        Assert.Equal([(11L, 200000L), (-1L, 5000L)], shares.Select(s => (s.CategoryId ?? -1, s.Amount.Cents)));
    }

    [Theory]
    [InlineData(200000, 150000, 250L)]
    [InlineData(200000, 250000, -250L)]
    [InlineData(300000, 100001, 667L)]
    public void Le_taux_d_epargne_est_en_dixiemes_de_pour_cent(long income, long expense, long expected)
    {
        Assert.Equal(expected, Statistics.SavingsRateTenths(Money.FromCents(income), Money.FromCents(expense)));
    }

    [Fact]
    public void Sans_revenu_le_taux_d_epargne_n_est_pas_calculable()
    {
        Assert.Null(Statistics.SavingsRateTenths(Money.Zero, Money.FromCents(1000)));
    }

    [Fact]
    public void La_comparaison_de_periodes_donne_ecart_et_variation_par_categorie()
    {
        var lines = new[]
        {
            L(D(2026, 11, 2), 1, 15000), L(D(2026, 10, 2), 1, 10000),
            L(D(2026, 11, 2), 2, 3000),
            L(D(2026, 10, 2), 3, 8000),
            L(D(2026, 11, 2), null, 500), L(D(2026, 10, 2), null, 1000),
        };

        var changes = Statistics.Compare(lines, November, October);

        Assert.Equal([1L, 2L, -1L, 3L], changes.Select(c => c.CategoryId ?? -1));
        Assert.Equal((15000L, 10000L, 5000L, 500L), (changes[0].Current.Cents, changes[0].Previous.Cents, changes[0].Difference.Cents, changes[0].ChangeTenths!.Value));
        Assert.Null(changes[1].ChangeTenths);
        Assert.Equal(-500, changes[2].ChangeTenths);
        Assert.Equal((0L, -8000L, -1000L), (changes[3].Current.Cents, changes[3].Difference.Cents, changes[3].ChangeTenths!.Value));
    }
}
