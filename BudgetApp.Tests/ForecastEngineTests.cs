using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le moteur des prévisions (§13, §20.7). Aujourd'hui : 4 novembre 2026. Comptes : 1 « Courant » (1 000 €), 2 « Livret » (5 000 €),
// 3 archivé. Catégories : 10 dépense, 11 revenu.
public class ForecastEngineTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static Account A(long id, long cents, AccountState state = AccountState.Active, long? overdraft = null) =>
        new(id, "Compte " + id, 1, Money.FromCents(cents), D(2025, 1, 1), state, "blue", null, overdraft is { } o ? Money.FromCents(o) : null);

    private static readonly Account[] Accounts = [A(1, 100000), A(2, 500000), A(3, 70000, AccountState.Archived)];

    private static readonly Category[] Categories =
    [
        new(10, "Courses", CategoryKind.Expense, CategoryState.Active, null, null),
        new(11, "Salaire", CategoryKind.Income, CategoryState.Active, null, null),
    ];

    private static Series S(long id, OperationType type, long cents, DateOnly start, long account = 1, long? destination = null, long? category = null,
        SeriesState state = SeriesState.Active) =>
        new(id, type, "Série " + id, Money.FromCents(cents), account, destination, category, null, start, null, Recurrence.Monthly, state, false, null, start, start);

    private static ForecastResult Run(
        IReadOnlyList<Operation>? operations = null,
        IReadOnlyList<Series>? series = null,
        IReadOnlySet<long>? seriesOps = null,
        IReadOnlyList<Budget>? budgets = null,
        int months = 6,
        long? account = null,
        IReadOnlyList<Account>? accounts = null,
        IReadOnlyDictionary<long, IReadOnlyList<SplitPart>>? splits = null) =>
        ForecastEngine.Compute(new ForecastInput(
            accounts ?? Accounts, operations ?? [], splits ?? new Dictionary<long, IReadOnlyList<SplitPart>>(), series ?? [], seriesOps ?? new HashSet<long>(),
            Categories, budgets ?? [], Today, months, account));

    [Fact]
    public void Sans_rien_la_prevision_est_vide_et_le_solde_previsionnel_egale_le_solde_reel()
    {
        var result = Run();

        Assert.True(result.IsEmpty);
        Assert.Equal(600000, result.RealBalance.Cents); // compte archivé exclu
        Assert.Equal(600000, result.ForecastBalance.Cents);
        Assert.Equal(7, result.Months.Count); // reste de novembre + 6 mois
        Assert.Equal(D(2026, 11, 5), result.Horizon.Start);
        Assert.Equal(D(2027, 5, 31), result.Horizon.End);
        Assert.True(result.Months[0].IsPartial);
    }

    [Fact]
    public void Une_serie_et_une_operation_planifiee_sont_prevues_a_leur_date()
    {
        var series = new[] { S(1, OperationType.Income, 200000, D(2026, 1, 25), category: 11), S(2, OperationType.Expense, 80000, D(2026, 1, 5), category: 10) };
        var planned = Operation(9, OperationType.Expense, 30000, D(2026, 12, 15), 1, categoryId: 10);

        var result = Run([planned], series, months: 1);

        Assert.Equal((200000L, 80000L), (result.Months[0].KnownIncome.Cents, result.Months[0].KnownExpense.Cents)); // 05/11 (demain) et 25/11
        Assert.Equal((200000L, 110000L), (result.Months[1].KnownIncome.Cents, result.Months[1].KnownExpense.Cents));
        Assert.Equal(400000 - 190000, result.CashFlow.Cents);
        Assert.Equal(600000 + 210000, result.ForecastBalance.Cents);
        Assert.Equal(600000, result.RealBalance.Cents);
        Assert.Equal([D(2026, 11, 5), D(2026, 11, 25), D(2026, 12, 5), D(2026, 12, 15), D(2026, 12, 25)], result.Events.Select(e => e.Date));
    }

    [Fact]
    public void Une_serie_suspendue_ou_dont_le_compte_est_archive_ne_prevoit_rien()
    {
        var result = Run(series: [S(1, OperationType.Expense, 1000, D(2026, 1, 10), state: SeriesState.Suspended), S(2, OperationType.Expense, 1000, D(2026, 1, 10), account: 3)]);

        Assert.Empty(result.Events);
        Assert.Empty(result.RecurringExpenses);
    }

    [Fact]
    public void Un_virement_recurrent_change_les_soldes_par_compte_mais_ni_le_cash_flow_ni_le_solde_global()
    {
        var series = new[] { S(1, OperationType.Transfer, 20000, D(2026, 1, 10), account: 1, destination: 2) };

        var global = Run(series: series, months: 2);
        var courant = Run(series: series, months: 2, account: 1);
        var livret = Run(series: series, months: 2, account: 2);

        Assert.Equal(0, global.CashFlow.Cents);
        Assert.Equal(600000, global.ForecastBalance.Cents);
        // 10 novembre, 10 décembre, 10 janvier.
        Assert.Equal(100000 - 60000, courant.ForecastBalance.Cents);
        Assert.Equal(60000, courant.Months.Sum(m => m.TransfersOut.Cents));
        Assert.Equal(0, courant.CashFlow.Cents);
        Assert.Equal(500000 + 60000, livret.ForecastBalance.Cents);
        Assert.Equal(60000, livret.Months.Sum(m => m.TransfersIn.Cents));
        Assert.Equal(0, global.Months.Sum(m => m.TransfersIn.Cents + m.TransfersOut.Cents));
        Assert.Single(global.RecurringTransfers);
        Assert.Equal((3, 60000L), (global.RecurringTransfers[0].Count, global.RecurringTransfers[0].Total.Cents));
    }

    [Fact]
    public void Les_depenses_variables_sont_estimees_par_la_moyenne_des_six_derniers_mois_complets()
    {
        // Mai à octobre : 100, 200, 300, 400, 500, 600 € de courses → moyenne 350 €. Avril (hors fenêtre) : 9 999 €.
        var ops = new List<Operation> { Operation(99, OperationType.Expense, 999900, D(2026, 4, 3), 1, categoryId: 10) };
        for (var m = 5; m <= 10; m++)
            ops.Add(Operation(m, OperationType.Expense, (m - 4) * 10000, D(2026, m, 3), 1, categoryId: 10));
        ops.Add(Operation(20, OperationType.Expense, 5000, D(2026, 11, 2), 1, categoryId: 10)); // déjà 50 € en novembre

        var result = Run(ops, months: 2);

        Assert.Equal(6, result.HistoryMonths);
        Assert.Equal(30000, result.Months[0].EstimatedExpense.Cents); // reste de novembre : 350 − 50
        Assert.Equal(35000, result.Months[1].EstimatedExpense.Cents);
        Assert.Equal(35000, result.Months[2].EstimatedExpense.Cents);
        Assert.All(result.Events, e => Assert.Equal(e.Date, Core.Periods.CalendarPeriods.MonthContaining(e.Date).End));
    }

    [Fact]
    public void Les_occurrences_de_series_ne_sont_pas_comptees_dans_la_moyenne()
    {
        // Le loyer (série) de 800 € tous les mois ne doit pas être prévu deux fois.
        var ops = new List<Operation>();
        var seriesOps = new HashSet<long>();
        for (var m = 5; m <= 10; m++)
        {
            ops.Add(Operation(m, OperationType.Expense, 80000, D(2026, m, 1), 1, categoryId: 10));
            seriesOps.Add(m);
        }

        var result = Run(ops, [S(1, OperationType.Expense, 80000, D(2026, 5, 1), category: 10)], seriesOps, months: 1);

        Assert.Equal(0, result.Months.Sum(m => m.EstimatedExpense.Cents));
        Assert.Equal(80000, result.Months[1].KnownExpense.Cents);
    }

    [Fact]
    public void Avec_peu_d_historique_la_moyenne_porte_sur_les_mois_disponibles_et_sans_historique_rien_n_est_estime()
    {
        var two = Run([Operation(1, OperationType.Expense, 10000, D(2026, 9, 10), 1, categoryId: 10), Operation(2, OperationType.Expense, 20001, D(2026, 10, 10), 1, categoryId: 10)], months: 1);
        var none = Run([Operation(1, OperationType.Expense, 10000, D(2026, 11, 2), 1, categoryId: 10)], months: 1);

        Assert.Equal(2, two.HistoryMonths);
        Assert.Equal(15001, two.Months[1].EstimatedExpense.Cents); // 300,01 / 2 = 150,005 → 150,01
        Assert.Equal(0, none.HistoryMonths);
        Assert.Equal(0, none.Months.Sum(m => m.EstimatedExpense.Cents));
    }

    [Fact]
    public void Les_revenus_variables_sont_estimes_et_les_ajustements_et_virements_ignores()
    {
        var ops = new[]
        {
            Operation(1, OperationType.Income, 12000, D(2026, 10, 3), 1, categoryId: 11),
            Operation(2, OperationType.Adjustment, -50000, D(2026, 10, 4), 1),
            Transfer(3, 1, 2, 70000, D(2026, 10, 5)),
        };

        var result = Run(ops, months: 1);

        Assert.Equal(12000, result.Months[1].EstimatedIncome.Cents);
        Assert.Equal(0, result.Months[1].EstimatedExpense.Cents);
    }

    [Fact]
    public void L_exemple_du_cahier_des_charges_budget_200_moyenne_170_sur_un_an()
    {
        var ops = new List<Operation>();
        for (var m = 5; m <= 10; m++)
            ops.Add(Operation(m, OperationType.Expense, 17000, D(2026, m, 3), 1, categoryId: 10));
        var budget = new Budget(1, 10, BudgetPeriodKind.Monthly, [new BudgetVersion(D(2026, 1, 1), Money.FromCents(20000))]);

        var result = Run(ops, budgets: [budget], months: 12);

        var line = result.Categories.Single(c => c.Category?.Id == 10);
        Assert.Equal((17000L, 20000L, 3000L), (line.MonthlyAverage!.Value.Cents, line.MonthlyBudget!.Value.Cents, line.MonthlySaving!.Value.Cents));
        Assert.Equal((204000L, 240000L, 36000L), (line.ForecastFullMonths.Cents, line.BudgetFullMonths!.Value.Cents, line.SavingFullMonths!.Value.Cents));
    }

    [Fact]
    public void Une_depense_planifiee_de_la_categorie_s_ajoute_a_la_prevision_de_la_categorie()
    {
        var ops = new List<Operation> { Operation(1, OperationType.Expense, 17000, D(2026, 10, 3), 1, categoryId: 10) };
        ops.Add(Operation(2, OperationType.Expense, 5000, D(2026, 12, 20), 1, categoryId: 10));

        var line = Run(ops, months: 2).Categories.Single(c => c.Category?.Id == 10);

        Assert.Equal(17000 * 2 + 5000, line.ForecastFullMonths.Cents);
    }

    [Fact]
    public void Un_virement_recurrent_vers_un_compte_archive_n_est_pas_prevu()
    {
        var result = Run(series: [S(1, OperationType.Transfer, 20000, D(2026, 1, 10), account: 1, destination: 3)], months: 2, account: 1);

        Assert.Empty(result.Events);
        Assert.Equal(100000, result.ForecastBalance.Cents);
    }

    [Fact]
    public void Un_changement_de_budget_futur_est_pris_en_compte_mois_par_mois()
    {
        var budget = new Budget(1, 10, BudgetPeriodKind.Monthly,
            [new BudgetVersion(D(2026, 1, 1), Money.FromCents(20000)), new BudgetVersion(D(2027, 1, 1), Money.FromCents(10000))]);

        var result = Run(budgets: [budget], months: 3);

        Assert.Equal(20000 + 10000 + 10000, result.Categories.Single(c => c.Category?.Id == 10).BudgetFullMonths!.Value.Cents);
    }

    [Fact]
    public void Un_solde_previsionnel_negatif_puis_sous_le_decouvert_est_signale_a_sa_premiere_date()
    {
        var accounts = new[] { A(1, 10000, overdraft: 20000), A(2, 0) };
        var series = new[] { S(1, OperationType.Expense, 15000, D(2026, 1, 10)) };

        var result = Run(series: series, accounts: accounts, months: 3);

        Assert.Equal(2, result.Alerts.Count);
        Assert.Equal((D(2026, 11, 10), -5000L, false), (result.Alerts[0].Date, result.Alerts[0].Balance.Cents, result.Alerts[0].OverdraftExceeded));
        // Le 10 décembre, le solde (−200 €) atteint la limite sans la dépasser ; le dépassement vient le 10 janvier.
        Assert.Equal((D(2027, 1, 10), -35000L, true), (result.Alerts[1].Date, result.Alerts[1].Balance.Cents, result.Alerts[1].OverdraftExceeded));
    }

    [Fact]
    public void Les_sous_operations_repartissent_l_estimation_par_categorie_sans_changer_le_total()
    {
        var parent = Operation(1, OperationType.Expense, 20000, D(2026, 10, 3), 1, categoryId: 10);
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>> { [1] = [new SplitPart("Autre", null, Money.FromCents(5000))] };

        var result = Run([parent], months: 1, splits: splits);

        Assert.Equal(20000, result.Months[1].EstimatedExpense.Cents);
        Assert.Equal(15000, result.Categories.Single(c => c.Category?.Id == 10).MonthlyAverage!.Value.Cents);
        Assert.Equal(5000, result.Categories.Single(c => c.Category is null).MonthlyAverage!.Value.Cents);
    }

    [Fact]
    public void La_comparaison_reel_et_prevision_a_posteriori_porte_sur_les_mois_complets()
    {
        var ops = new[]
        {
            Operation(1, OperationType.Expense, 10000, D(2026, 8, 3), 1),
            Operation(2, OperationType.Expense, 30000, D(2026, 9, 3), 1),
            Operation(3, OperationType.Expense, 50000, D(2026, 10, 3), 1),
        };

        var checks = Run(ops).Checks;

        Assert.Equal([D(2026, 8, 1), D(2026, 9, 1), D(2026, 10, 1)], checks.Select(c => c.Month.Start));
        Assert.Null(checks[0].EstimatedExpense);
        Assert.Equal(10000, checks[1].EstimatedExpense!.Value.Cents);
        Assert.Equal(20000, checks[2].EstimatedExpense!.Value.Cents);
        Assert.Equal(50000, checks[2].RealExpense.Cents);
    }

    [Fact]
    public void Une_operation_effective_aujourd_hui_n_est_pas_prevue_et_l_horizon_est_valide()
    {
        var today = Operation(1, OperationType.Expense, 1000, Today, 1);
        var tomorrow = Operation(2, OperationType.Expense, 2000, Today.AddDays(1), 1);

        var result = Run([today, tomorrow], months: 0);

        Assert.Equal(2000, Assert.Single(result.Events).Amount.Cents);
        Assert.Equal(599000, result.RealBalance.Cents);
        Assert.Equal(597000, result.ForecastBalance.Cents);
        Assert.Throws<ArgumentOutOfRangeException>(() => Run(months: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Run(months: ForecastEngine.MaxHorizonMonths + 1));
    }
}
