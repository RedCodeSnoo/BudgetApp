using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les règles des budgets (§11, §12) : périodes (lundi-dimanche, mois civils, années bissextiles, changement d'année), montant applicable
// selon l'historique, reste et dépassement, pourcentage, dépenses effectives seulement, synchronisation hebdomadaire / mensuelle.
public class BudgetRulesTests
{
    private static Money M(long cents) => Money.FromCents(cents);

    [Theory]
    [InlineData(2026, 11, 4, 2026, 11, 2, 2026, 11, 8)]   // mercredi
    [InlineData(2026, 11, 2, 2026, 11, 2, 2026, 11, 8)]   // lundi
    [InlineData(2026, 11, 8, 2026, 11, 2, 2026, 11, 8)]   // dimanche
    [InlineData(2026, 12, 31, 2026, 12, 28, 2027, 1, 3)]  // semaine à cheval sur deux années
    [InlineData(2024, 2, 29, 2024, 2, 26, 2024, 3, 3)]    // année bissextile, semaine à cheval sur deux mois
    public void La_semaine_va_du_lundi_au_dimanche(int y, int m, int d, int sy, int sm, int sd, int ey, int em, int ed)
    {
        var period = BudgetRules.PeriodContaining(BudgetPeriodKind.Weekly, new DateOnly(y, m, d));

        Assert.Equal(new DatePeriod(new DateOnly(sy, sm, sd), new DateOnly(ey, em, ed)), period);
    }

    [Theory]
    [InlineData(2024, 2, 10, 29)]
    [InlineData(2026, 2, 10, 28)]
    [InlineData(2026, 4, 30, 30)]
    [InlineData(2026, 12, 1, 31)]
    public void Le_mois_est_le_mois_civil(int y, int m, int d, int lastDay)
    {
        var period = BudgetRules.PeriodContaining(BudgetPeriodKind.Monthly, new DateOnly(y, m, d));

        Assert.Equal(new DateOnly(y, m, 1), period.Start);
        Assert.Equal(new DateOnly(y, m, lastDay), period.End);
    }

    [Fact]
    public void Les_periodes_voisines_suivent_le_calendrier_et_changent_d_annee()
    {
        var december = BudgetRules.PeriodContaining(BudgetPeriodKind.Monthly, new DateOnly(2026, 12, 15));
        var week = BudgetRules.PeriodContaining(BudgetPeriodKind.Weekly, new DateOnly(2026, 12, 31));

        Assert.Equal(new DateOnly(2027, 1, 1), BudgetRules.Next(BudgetPeriodKind.Monthly, december).Start);
        Assert.Equal(new DateOnly(2026, 11, 1), BudgetRules.Previous(BudgetPeriodKind.Monthly, december).Start);
        Assert.Equal(new DateOnly(2027, 1, 4), BudgetRules.Next(BudgetPeriodKind.Weekly, week).Start);
        Assert.Equal(new DateOnly(2026, 12, 21), BudgetRules.Previous(BudgetPeriodKind.Weekly, week).Start);
    }

    [Fact]
    public void Le_montant_applicable_est_la_derniere_version_en_vigueur_a_la_fin_de_la_periode()
    {
        var budget = new Budget(1, 10, BudgetPeriodKind.Monthly,
        [
            new BudgetVersion(new DateOnly(2026, 9, 3), M(30000)),
            new BudgetVersion(new DateOnly(2026, 11, 20), M(35000)),
        ]);

        Assert.Null(BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 8, 1))));
        Assert.Equal(M(30000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 9, 1))));
        Assert.Equal(M(30000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 10, 1))));
        // Modifié le 20 novembre : s'applique à tout le mois de novembre (§11.2), et ensuite.
        Assert.Equal(M(35000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 11, 1))));
        Assert.Equal(M(35000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2027, 3, 1))));
    }

    [Fact]
    public void Un_budget_supprime_ne_s_applique_plus_mais_les_periodes_passees_gardent_leur_montant()
    {
        var budget = new Budget(1, 10, BudgetPeriodKind.Weekly,
        [
            new BudgetVersion(new DateOnly(2026, 10, 1), M(10000)),
            new BudgetVersion(new DateOnly(2026, 11, 4), null),
        ]);

        Assert.Equal(M(10000), BudgetRules.AmountFor(budget, CalendarPeriods.WeekContaining(new DateOnly(2026, 10, 28))));
        Assert.Null(BudgetRules.AmountFor(budget, CalendarPeriods.WeekContaining(new DateOnly(2026, 11, 4))));
    }

    [Fact]
    public void L_ordre_des_versions_ne_change_rien()
    {
        var budget = new Budget(1, 10, BudgetPeriodKind.Monthly,
        [
            new BudgetVersion(new DateOnly(2026, 11, 20), M(35000)),
            new BudgetVersion(new DateOnly(2026, 9, 3), M(30000)),
        ]);

        Assert.Equal(M(30000), BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(new DateOnly(2026, 10, 1))));
    }

    [Fact]
    public void Exemple_du_11_2_nouveau_budget_en_cours_de_periode()
    {
        // Ancien budget 300 €, 180 € dépensés, nouveau budget 350 € : reste 170 €.
        Assert.Equal(M(12000), BudgetRules.Evaluate(M(30000), M(18000)).Remaining);
        Assert.Equal(M(17000), BudgetRules.Evaluate(M(35000), M(18000)).Remaining);
    }

    [Theory]
    [InlineData(30000, 25000, 5000, BudgetState.Respected, 833L)]
    [InlineData(10000, 13000, -3000, BudgetState.Exceeded, 1300L)]
    [InlineData(15000, 12000, 3000, BudgetState.Respected, 800L)]
    [InlineData(10000, 11000, -1000, BudgetState.Exceeded, 1100L)]
    [InlineData(10000, 10000, 0, BudgetState.Respected, 1000L)]
    [InlineData(10000, 0, 10000, BudgetState.Respected, 0L)]
    public void Exemples_du_12_1_reste_etat_et_pourcentage(long budget, long spent, long remaining, BudgetState state, long percent)
    {
        var status = BudgetRules.Evaluate(M(budget), M(spent));

        Assert.Equal(M(remaining), status.Remaining);
        Assert.Equal(state, status.State);
        Assert.Equal(percent, status.PercentTenths);
    }

    [Fact]
    public void Le_pourcentage_est_arrondi_une_fois_demi_s_eloignant_de_zero()
    {
        // 1/3 = 33,333… → 333 ; 2/3 = 66,666… → 667 ; 1 centime sur 2000 = 0,05 % → 0,1 %.
        Assert.Equal(333L, BudgetRules.Evaluate(M(300), M(100)).PercentTenths);
        Assert.Equal(667L, BudgetRules.Evaluate(M(300), M(200)).PercentTenths);
        Assert.Equal(1L, BudgetRules.Evaluate(M(2000), M(1)).PercentTenths);
        // 99,95 % arrondi à 100,0 % sans dépassement : l'état vient des centimes, pas du pourcentage.
        var nearly = BudgetRules.Evaluate(M(20000), M(19990));
        Assert.Equal(1000L, nearly.PercentTenths);
        Assert.Equal(BudgetState.Respected, nearly.State);
    }

    [Fact]
    public void Un_budget_a_zero_n_a_pas_de_pourcentage_et_toute_depense_le_depasse()
    {
        Assert.Null(BudgetRules.Evaluate(M(0), M(0)).PercentTenths);
        Assert.Equal(BudgetState.Respected, BudgetRules.Evaluate(M(0), M(0)).State);
        Assert.Equal(BudgetState.Exceeded, BudgetRules.Evaluate(M(0), M(1)).State);
    }

    [Fact]
    public void Un_montant_de_budget_est_positif_ou_nul()
    {
        Assert.True(BudgetRules.IsValidAmount(M(0)));
        Assert.True(BudgetRules.IsValidAmount(M(1)));
        Assert.False(BudgetRules.IsValidAmount(M(-1)));
    }

    [Fact]
    public void Un_reste_hors_capacite_leve_une_erreur_explicite()
    {
        Assert.Throws<OverflowException>(() => BudgetRules.Evaluate(M(long.MaxValue), M(-1)));
    }

    [Fact]
    public void Seules_les_depenses_effectives_comptent_revenus_virements_et_ajustements_exclus()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Expense, 1000, Today, categoryId: 10),
            Operation(2, OperationType.Expense, 2000, Today.AddDays(1), categoryId: 10),
            Operation(3, OperationType.Income, 4000, Today, categoryId: 11),
            Transfer(4, 1, 2, 8000),
            Operation(5, OperationType.Adjustment, -500, Today),
        };

        var lines = SpendingLines.From(operations, Today);

        Assert.Equal([1000L], lines.Select(line => line.Amount.Cents));
    }

    [Fact]
    public void Exemple_du_11_4_hebdomadaire_et_mensuel_independants()
    {
        // Lundi 2 novembre 2026 : semaine 1 du 2 au 8, semaine 2 du 9 au 15.
        var today = new DateOnly(2026, 11, 15);
        var operations = new[]
        {
            Operation(1, OperationType.Expense, 7000, new DateOnly(2026, 11, 3), categoryId: 10),
            Operation(2, OperationType.Expense, 8000, new DateOnly(2026, 11, 10), categoryId: 10),
        };
        var lines = SpendingLines.From(operations, today);

        var week1 = SpendingLines.Total(lines, CalendarPeriods.WeekContaining(new DateOnly(2026, 11, 3)), 10);
        var week2 = SpendingLines.Total(lines, CalendarPeriods.WeekContaining(new DateOnly(2026, 11, 10)), 10);
        var month = SpendingLines.Total(lines, CalendarPeriods.MonthContaining(today), 10);

        Assert.Equal(M(3000), BudgetRules.Evaluate(M(10000), week1).Remaining);
        Assert.Equal(M(2000), BudgetRules.Evaluate(M(10000), week2).Remaining);
        Assert.Equal(M(15000), month);
        Assert.Equal(M(25000), BudgetRules.Evaluate(M(40000), month).Remaining);
    }

    [Fact]
    public void Le_total_filtre_par_categorie_par_compte_et_par_periode()
    {
        var lines = new[]
        {
            new SpendingLine(new DateOnly(2026, 11, 1), 1, 10, M(100)),
            new SpendingLine(new DateOnly(2026, 11, 30), 2, 10, M(200)),
            new SpendingLine(new DateOnly(2026, 12, 1), 1, 10, M(400)),
            new SpendingLine(new DateOnly(2026, 11, 15), 1, null, M(800)),
        };
        var november = CalendarPeriods.MonthContaining(new DateOnly(2026, 11, 1));

        Assert.Equal(M(1100), SpendingLines.Total(lines, november));
        Assert.Equal(M(300), SpendingLines.Total(lines, november, 10));
        Assert.Equal(M(100), SpendingLines.Total(lines, november, 10, 1));
        Assert.Equal(M(900), SpendingLines.Total(lines, november, accountId: 1));
    }

    [Fact]
    public void Une_depense_detaillee_compte_par_les_categories_de_ses_parts_sans_double_comptage()
    {
        var parent = Operation(1, OperationType.Expense, 20000, Today, categoryId: 10);
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>>
        {
            [1] = [new SplitPart("Eau", 20, M(300)), new SplitPart("Légumes", 21, M(1000)), new SplitPart("Viande", 22, M(2300))],
        };

        var lines = SpendingLines.From([parent], Today, splits);

        Assert.Equal(M(20000), SpendingLines.Total(lines, CalendarPeriods.MonthContaining(Today)));
        Assert.Equal(M(16400), SpendingLines.Total(lines, CalendarPeriods.MonthContaining(Today), 10));
        Assert.Equal(M(1000), SpendingLines.Total(lines, CalendarPeriods.MonthContaining(Today), 21));
    }

    [Fact]
    public void Un_total_hors_capacite_leve_une_erreur_et_un_argument_nul_aussi()
    {
        var lines = new[] { new SpendingLine(Today, 1, 10, M(long.MaxValue)), new SpendingLine(Today, 1, 10, M(1)) };

        Assert.Throws<OverflowException>(() => SpendingLines.Total(lines, CalendarPeriods.MonthContaining(Today)));
        Assert.Throws<ArgumentNullException>(() => SpendingLines.From(null!, Today));
        Assert.Throws<ArgumentNullException>(() => BudgetRules.AmountFor(null!, CalendarPeriods.MonthContaining(Today)));
    }

    [Theory]
    [InlineData(452L, "45,2 %")]
    [InlineData(0L, "0,0 %")]
    [InlineData(1000L, "100,0 %")]
    [InlineData(12345L, "1 234,5 %")]
    [InlineData(-15L, "−1,5 %")]
    [InlineData(5L, "0,5 %")]
    public void Un_pourcentage_s_affiche_avec_une_decimale_au_format_francais(long tenths, string expected)
    {
        Assert.Equal(expected, PercentFormatter.FormatTenths(tenths));
    }

    [Fact]
    public void Les_pourcentages_extremes_s_affichent_sans_debordement()
    {
        Assert.StartsWith("−", PercentFormatter.FormatTenths(long.MinValue));
        Assert.EndsWith(",7 %", PercentFormatter.FormatTenths(long.MaxValue));
    }
}
