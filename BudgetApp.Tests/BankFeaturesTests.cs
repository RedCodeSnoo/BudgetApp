using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Core.Reports;
using BudgetApp.Core.Savings;

namespace BudgetApp.Tests;

// Pointage et rapprochement, calendrier des échéances et abonnements, objectifs d'épargne, report de budget, flux de l'argent (2026-11-25).
public class BankFeaturesTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static readonly DateOnly Today = D(2026, 11, 25);

    private static Operation Op(long id, OperationType type, long cents, DateOnly date, long account = 1, long? destination = null, long? category = null, string description = "x") =>
        new(id, type, date, description, Money.FromCents(cents), account, destination, DeletedAccountMark.None, category, null, null, null, date, date);

    private static Series S(long id, OperationType type, long cents, DateOnly start, Recurrence? recurrence = null, long account = 1, DateOnly? end = null,
        SeriesState state = SeriesState.Active, long? category = null) =>
        new(id, type, "Série " + id, Money.FromCents(cents), account, null, category, null, start, end, recurrence ?? Recurrence.Monthly, state, false, null, start, start);

    private static Account A(long id, long initial = 0) =>
        new(id, "Compte " + id, 1, Money.FromCents(initial), D(2025, 1, 1), AccountState.Active, "blue", null, null);

    // ----- Pointage et rapprochement -----

    [Fact]
    public void Le_solde_pointe_ne_compte_que_les_operations_pointees_du_compte()
    {
        var ops = new[]
        {
            Op(1, OperationType.Income, 200000, D(2026, 11, 1)),
            Op(2, OperationType.Expense, 4530, D(2026, 11, 3)),
            Op(3, OperationType.Transfer, 10000, D(2026, 11, 4), account: 1, destination: 2),
            Op(4, OperationType.Transfer, 2500, D(2026, 11, 5), account: 2, destination: 1),
            Op(5, OperationType.Expense, 999, D(2026, 11, 6)),
            Op(6, OperationType.Expense, 777, D(2026, 11, 6), account: 2),
            Op(7, OperationType.Expense, 50, D(2026, 12, 2)),
        };

        var status = Reconciliation.Evaluate(Money.FromCents(10000), 1, ops, new HashSet<long> { 1, 2, 3, 4, 6, 7 }, D(2026, 11, 30), Money.FromCents(197920));

        // 100,00 + 2 000,00 − 45,30 − 100,00 + 25,00 − 0,50 (la 6 concerne le compte 2) = 1 979,20
        Assert.Equal(197920, status.ClearedBalance.Cents);
        Assert.True(status.IsBalanced);
        Assert.Equal(1, status.UncheckedCount);
    }

    [Fact]
    public void L_ecart_est_le_solde_du_releve_moins_le_solde_pointe()
    {
        var ops = new[] { Op(1, OperationType.Expense, 1000, D(2026, 11, 1)), Op(2, OperationType.Expense, 1, D(2026, 11, 2)) };

        var status = Reconciliation.Evaluate(Money.FromCents(-500), 1, ops, new HashSet<long> { 1 }, D(2026, 11, 1), Money.FromCents(-1501));

        Assert.Equal((-1500L, -1L, false, 0), (status.ClearedBalance.Cents, status.Gap.Cents, status.IsBalanced, status.UncheckedCount));
    }

    [Fact]
    public void Une_operation_du_jour_du_releve_compte_parmi_les_non_pointees()
    {
        var ops = new[] { Op(1, OperationType.Expense, 100, D(2026, 11, 30)), Op(2, OperationType.Expense, 100, D(2026, 12, 1)) };

        Assert.Equal(1, Reconciliation.Evaluate(Money.Zero, 1, ops, new HashSet<long>(), D(2026, 11, 30), Money.Zero).UncheckedCount);
    }

    [Fact]
    public void Une_operation_saisie_a_la_main_aujourd_hui_n_est_pas_une_echeance()
    {
        var ops = new[] { Op(1, OperationType.Expense, 100, Today), Op(2, OperationType.Expense, 100, Today.AddDays(1)) };

        var entries = BillsCalendar.Month(CalendarPeriods.MonthContaining(Today), [], ops, new Dictionary<long, long>(), Today, new HashSet<long>());

        Assert.Equal([Today.AddDays(1)], entries.Select(e => e.Date));
    }

    // ----- Calendrier des échéances -----

    [Fact]
    public void Le_calendrier_montre_les_echeances_generees_prevues_et_a_venir_sans_doublon()
    {
        var month = CalendarPeriods.MonthContaining(Today);
        var series = new[] { S(1, OperationType.Expense, 1399, D(2026, 1, 5)), S(2, OperationType.Expense, 4000, D(2026, 1, 28)), S(3, OperationType.Expense, 500, D(2026, 1, 1), state: SeriesState.Suspended) };
        var ops = new[]
        {
            Op(10, OperationType.Expense, 1399, D(2026, 11, 5), description: "Série 1"),
            Op(11, OperationType.Expense, 2000, D(2026, 11, 10)),
            Op(12, OperationType.Expense, 3000, D(2026, 11, 27), description: "Dentiste"),
            Op(13, OperationType.Expense, 1399, D(2026, 10, 5)),
            Op(14, OperationType.Adjustment, 100, D(2026, 11, 26)),
        };
        var generated = new Dictionary<long, long> { [10] = 1, [13] = 1 };

        var entries = BillsCalendar.Month(month, series, ops, generated, Today, new HashSet<long>());

        Assert.Equal(
            [(D(2026, 11, 5), CalendarEntryKind.Generated, (long?)1), (D(2026, 11, 27), CalendarEntryKind.Planned, null), (D(2026, 11, 28), CalendarEntryKind.Upcoming, 2)],
            entries.Select(e => (e.Date, e.Kind, e.SeriesId)));
    }

    [Fact]
    public void Les_totaux_du_calendrier_separent_sorties_entrees_et_virements()
    {
        CalendarEntry E(OperationType type, long cents) => new(Today, "x", Money.FromCents(cents), type, null, 1, null, CalendarEntryKind.Upcoming);

        var totals = BillsCalendar.Totals([E(OperationType.Expense, 1399), E(OperationType.Expense, 601), E(OperationType.Income, 200000), E(OperationType.Transfer, 50000)]);

        Assert.Equal((2000L, 200000L, 1), (totals.Expenses.Cents, totals.Income.Cents, totals.TransferCount));
    }

    [Fact]
    public void Un_mois_passe_ne_calcule_aucune_echeance_et_un_compte_archive_n_en_a_pas()
    {
        var series = new[] { S(1, OperationType.Expense, 1399, D(2026, 1, 5)), S(2, OperationType.Expense, 1000, D(2026, 1, 6), account: 9) };

        Assert.Empty(BillsCalendar.Month(CalendarPeriods.MonthContaining(D(2026, 10, 1)), series, [], new Dictionary<long, long>(), Today, new HashSet<long>()));
        var december = BillsCalendar.Month(CalendarPeriods.MonthContaining(D(2026, 12, 1)), series, [], new Dictionary<long, long>(), Today, new HashSet<long> { 9 });
        Assert.Equal([D(2026, 12, 5)], december.Select(e => e.Date));
    }

    [Fact]
    public void Le_cout_des_abonnements_couvre_les_douze_prochains_mois()
    {
        var series = new[]
        {
            S(1, OperationType.Expense, 1399, D(2026, 1, 5)),
            S(2, OperationType.Expense, 6000, D(2026, 3, 1), Recurrence.Yearly),
            S(3, OperationType.Expense, 1000, D(2026, 1, 1), Recurrence.Weekly, end: D(2027, 1, 31)),
            S(4, OperationType.Income, 200000, D(2026, 1, 1)),
            S(5, OperationType.Expense, 500, D(2026, 1, 1), state: SeriesState.Stopped),
            S(6, OperationType.Expense, 2500, D(2026, 1, 1), Recurrence.Quarterly),
        };

        var summary = BillsCalendar.Subscriptions(series, Today, new HashSet<long>());

        var lines = summary.Lines.ToDictionary(l => l.Series.Id);
        Assert.Equal([1L, 2L, 3L, 6L], lines.Keys.Order());
        Assert.Equal((12, 16788L, 1399L, (DateOnly?)D(2026, 12, 5)), (lines[1].OccurrencesPerYear, lines[1].PerYear.Cents, lines[1].PerMonth.Cents, lines[1].Next));
        Assert.Equal((1, 6000L, 500L), (lines[2].OccurrencesPerYear, lines[2].PerYear.Cents, lines[2].PerMonth.Cents));
        // Hebdomadaire jusqu'au 31 janvier 2027 : les jeudis du 26 novembre 2026 au 28 janvier 2027.
        Assert.Equal(10, lines[3].OccurrencesPerYear);
        Assert.Equal((4, 10000L, 833L), (lines[6].OccurrencesPerYear, lines[6].PerYear.Cents, lines[6].PerMonth.Cents));
        Assert.Equal(16788 + 6000 + 10000 + 10000, summary.PerYear.Cents);
        Assert.Equal(RoundedDivision.Divide(summary.PerYear.Cents, 12), summary.PerMonth.Cents);
    }

    // ----- Objectifs d'épargne -----

    private static readonly IReadOnlyDictionary<long, AccountState> Accounts = new Dictionary<long, AccountState> { [1] = AccountState.Active, [2] = AccountState.Archived };

    [Fact]
    public void Un_objectif_valide_a_un_nom_un_montant_positif_une_date_future_et_un_compte_actif()
    {
        Assert.True(SavingsGoalRules.Validate(new SavingsGoalInput(" Vacances ", 1, Money.FromCents(1), D(2026, 11, 26)), Today, Accounts).IsValid);
        Assert.Equal("Vacances", SavingsGoalRules.Validate(new SavingsGoalInput(" Vacances ", 1, Money.FromCents(1), null), Today, Accounts).Valid!.Name);

        var errors = SavingsGoalRules.Validate(new SavingsGoalInput(" ", 2, Money.Zero, Today), Today, Accounts).Errors;
        Assert.Equal([SavingsGoalError.NameEmpty, SavingsGoalError.TargetNotPositive, SavingsGoalError.TargetDateNotFuture, SavingsGoalError.AccountArchived], errors);
        Assert.Equal([SavingsGoalError.NameTooLong, SavingsGoalError.AccountMissing],
            SavingsGoalRules.Validate(new SavingsGoalInput(new string('a', 61), 5, Money.FromCents(-1), null), Today, Accounts).Errors.Where(e => e != SavingsGoalError.TargetNotPositive));
    }

    [Fact]
    public void L_avancement_donne_le_reste_le_versement_mensuel_et_la_date_estimee()
    {
        var account = A(1, 100000);
        var ops = new[]
        {
            Op(1, OperationType.Transfer, 30000, D(2026, 9, 1), account: 3, destination: 1),
            Op(2, OperationType.Transfer, 30000, D(2026, 10, 1), account: 3, destination: 1),
            Op(3, OperationType.Transfer, 30000, D(2026, 11, 1), account: 3, destination: 1),
            Op(4, OperationType.Transfer, 99999, D(2026, 12, 1), account: 3, destination: 1),
        };
        var goal = new SavingsGoal(1, "Voiture", 1, Money.FromCents(500000), D(2027, 5, 25), Today);

        var progress = SavingsGoalRules.Evaluate(goal, account, ops, Today);

        Assert.Equal(190000, progress.Balance.Cents);
        Assert.Equal(380, progress.PercentTenths);
        Assert.Equal(310000, progress.Remaining.Cents);
        Assert.Equal(6, progress.MonthsLeft);
        Assert.Equal(51667, progress.MonthlyNeeded!.Value.Cents); // 3 100,00 ÷ 6 arrondi au centime supérieur
        Assert.Equal(30000, progress.AverageMonthlyGrowth.Cents);
        Assert.Equal(D(2027, 10, 25), progress.ProjectedDate); // 3 100,00 ÷ 300,00 = 10,33 → 11 mois
        Assert.False(progress.Reached || progress.Overdue);
    }

    [Fact]
    public void Un_objectif_atteint_ou_depasse_ou_en_retard()
    {
        var account = A(1, 500000);
        var reached = SavingsGoalRules.Evaluate(new SavingsGoal(1, "x", 1, Money.FromCents(400000), D(2026, 12, 1), Today), account, [], Today);
        Assert.Equal((true, 1000L, 0L, (int?)null, (DateOnly?)null), (reached.Reached, reached.PercentTenths, reached.Remaining.Cents, reached.MonthsLeft, reached.ProjectedDate));

        var almost = SavingsGoalRules.Evaluate(new SavingsGoal(1, "x", 1, Money.FromCents(500001), null, Today), account, [], Today);
        Assert.Equal((false, 999L, 1L), (almost.Reached, almost.PercentTenths, almost.Remaining.Cents));
        Assert.Null(almost.ProjectedDate); // aucune croissance : pas de date estimée

        var overdue = SavingsGoalRules.Evaluate(new SavingsGoal(1, "x", 1, Money.FromCents(900000), D(2026, 11, 1), D(2026, 1, 1)), account, [], Today);
        Assert.True(overdue.Overdue);
        Assert.Null(overdue.MonthlyNeeded);

        var negative = SavingsGoalRules.Evaluate(new SavingsGoal(1, "x", 1, Money.FromCents(1000), null, Today), A(1, -5000), [], Today);
        Assert.Equal((0L, 6000L), (negative.PercentTenths, negative.Remaining.Cents));
    }

    [Theory]
    [InlineData(2026, 1, 15, 2026, 3, 15, 2)]
    [InlineData(2026, 1, 15, 2026, 3, 14, 1)]
    [InlineData(2026, 1, 31, 2026, 2, 28, 1)]
    [InlineData(2028, 1, 31, 2028, 2, 29, 1)]
    [InlineData(2026, 12, 20, 2027, 1, 5, 0)]
    [InlineData(2026, 11, 25, 2026, 11, 30, 0)]
    public void Les_mois_restants_comptent_les_mois_entiers(int y1, int m1, int d1, int y2, int m2, int d2, int months) =>
        Assert.Equal(months, SavingsGoalRules.MonthsBetween(D(y1, m1, d1), D(y2, m2, d2)));

    [Fact]
    public void Moins_d_un_mois_avant_la_date_demande_tout_le_reste_ce_mois_ci()
    {
        var progress = SavingsGoalRules.Evaluate(new SavingsGoal(1, "x", 1, Money.FromCents(10000), D(2026, 12, 10), Today), A(1), [], Today);
        Assert.Equal((1, 10000L), (progress.MonthsLeft, progress.MonthlyNeeded!.Value.Cents));
    }

    // ----- Report de budget -----

    private static readonly Category Food = new(10, "Courses", CategoryKind.Expense, CategoryState.Active, null, null);

    private static SpendingLine Spent(DateOnly date, long cents, long category = 10) => new(date, 1, category, Money.FromCents(cents));

    private static Budget Monthly(long cents, DateOnly? rollover, params BudgetVersion[] more) =>
        new(1, 10, BudgetPeriodKind.Monthly, [new BudgetVersion(D(2026, 1, 1), Money.FromCents(cents)), .. more], rollover);

    [Fact]
    public void Sans_report_le_budget_disponible_est_le_montant_du_mois()
    {
        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, CalendarPeriods.MonthContaining(Today), [Food], [Monthly(30000, null)],
            [Spent(D(2026, 10, 3), 10000), Spent(D(2026, 11, 3), 5000)]);

        Assert.Equal((0L, 25000L), (overview.Lines[0].Carry.Cents, overview.Lines[0].Status!.Remaining.Cents));
    }

    [Fact]
    public void Le_reste_positif_et_le_depassement_sont_reportes_depuis_l_activation()
    {
        var lines = new[]
        {
            Spent(D(2026, 7, 20), 99999), // avant l'activation : ignoré
            Spent(D(2026, 8, 3), 25000), // reste 5 000
            Spent(D(2026, 9, 3), 40000), // dépassement de 10 000
            Spent(D(2026, 10, 3), 20000), Spent(D(2026, 10, 4), 1000, category: 12), // reste 10 000 ; l'autre catégorie ne compte pas
            Spent(D(2026, 11, 3), 12000),
        };

        var budget = Monthly(30000, D(2026, 8, 15));
        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, CalendarPeriods.MonthContaining(Today), [Food], [budget], lines);

        Assert.Equal(5000, overview.Lines[0].Carry.Cents);
        Assert.Equal(35000, overview.Lines[0].Available!.Value.Cents);
        Assert.Equal((35000L, 23000L), (overview.Lines[0].Status!.Budget.Cents, overview.Lines[0].Status!.Remaining.Cents));
        Assert.Equal(35000, overview.Totals.Budgeted.Cents);
        Assert.Equal(Money.Zero, BudgetRollover.CarryInto(budget, CalendarPeriods.MonthContaining(D(2026, 8, 1)), lines));
        Assert.Equal(5000, BudgetRollover.CarryInto(budget, CalendarPeriods.MonthContaining(D(2026, 9, 1)), lines).Cents);
        Assert.Equal(-5000, BudgetRollover.CarryInto(budget, CalendarPeriods.MonthContaining(D(2026, 10, 1)), lines).Cents);
    }

    [Fact]
    public void Un_mois_sans_budget_remet_le_report_a_zero_et_les_changements_de_montant_comptent()
    {
        var budget = Monthly(30000, D(2026, 1, 1), new BudgetVersion(D(2026, 3, 1), null), new BudgetVersion(D(2026, 4, 1), Money.FromCents(50000)));
        var lines = new[] { Spent(D(2026, 1, 3), 10000), Spent(D(2026, 2, 3), 10000), Spent(D(2026, 4, 3), 45000) };

        Assert.Equal(40000, BudgetRollover.CarryInto(budget, CalendarPeriods.MonthContaining(D(2026, 3, 1)), lines).Cents);
        Assert.Equal(0, BudgetRollover.CarryInto(budget, CalendarPeriods.MonthContaining(D(2026, 4, 1)), lines).Cents);
        Assert.Equal(5000, BudgetRollover.CarryInto(budget, CalendarPeriods.MonthContaining(D(2026, 5, 1)), lines).Cents);
    }

    [Fact]
    public void Le_report_hebdomadaire_suit_les_semaines_du_lundi_au_dimanche_et_le_changement_d_annee()
    {
        var budget = new Budget(1, 10, BudgetPeriodKind.Weekly, [new BudgetVersion(D(2026, 1, 1), Money.FromCents(10000))], D(2026, 12, 23));
        var lines = new[] { Spent(D(2026, 12, 27), 4000), Spent(D(2026, 12, 28), 13000), Spent(D(2027, 1, 3), 1000) };

        // Semaine du 21 au 27 décembre : reste 60,00 ; semaine du 28 décembre au 3 janvier : 100 − 140 = −40 ; report reçu le 4 janvier : 20,00.
        Assert.Equal(2000, BudgetRollover.CarryInto(budget, CalendarPeriods.WeekContaining(D(2027, 1, 4)), lines).Cents);
    }

    [Fact]
    public void Les_economies_budgetaires_comparent_au_budget_disponible()
    {
        var report = SpendingReport.Build(ReportPeriodKind.Month, CalendarPeriods.MonthContaining(Today), [Food], [Monthly(30000, D(2026, 10, 1))],
            [Spent(D(2026, 10, 3), 20000), Spent(D(2026, 11, 3), 12000)]);

        Assert.Equal((40000L, 28000L), (report.Lines[0].Comparison!.Budget.Cents, report.Lines[0].Comparison!.Remaining.Cents));
    }

    // ----- Économies budgétaires : évolution par catégorie -----

    [Fact]
    public void L_evolution_par_categorie_empile_les_plus_grosses_et_regroupe_le_reste()
    {
        var lines = new List<SpendingLine>();
        for (var m = 6; m <= 11; m++)
        {
            lines.Add(Spent(D(2026, m, 2), 30000, category: 10));
            lines.Add(Spent(D(2026, m, 3), 10000 * (m % 2 + 1), category: 12));
            lines.Add(Spent(D(2026, m, 4), 1000, category: 13));
            lines.Add(Spent(D(2026, m, 5), 500, category: 14));
        }

        lines.Add(new SpendingLine(D(2026, 11, 6), 1, null, Money.FromCents(700)));
        lines.Add(Spent(D(2026, 5, 6), 99999, category: 10)); // avant les six mois affichés

        var budget = Monthly(30000, D(2026, 10, 1));
        var evolution = SpendingReport.EvolutionByCategory(ReportPeriodKind.Month, CalendarPeriods.MonthContaining(Today), [budget], lines, 6, maxGroups: 2);

        Assert.Equal(6, evolution.Periods.Count);
        Assert.Equal(D(2026, 6, 1), evolution.Periods[0].Start);
        Assert.Equal([(10L, false), (12L, false), (-1L, true)], evolution.Groups.Select(g => (g.CategoryId ?? -1, g.IsOthers)));
        Assert.Equal(3, evolution.Groups[2].OthersCount);
        Assert.Equal([1500L, 1500, 1500, 1500, 1500, 2200], evolution.Groups[2].Amounts.Select(a => a.Cents));
        Assert.Equal(41500, evolution.Totals[0].Cents); // juin : 300 + 100 + 10 + 5
        Assert.Equal(evolution.Totals.Select(t => t.Cents), Enumerable.Range(0, 6).Select(i => evolution.Groups.Sum(g => g.Amounts[i].Cents)));
        // Le budget existe depuis janvier ; le report part d'octobre, où tout le budget est dépensé : aucun report en novembre.
        Assert.Equal([30000L, 30000, 30000, 30000, 30000, 30000], evolution.Budgets.Select(b => b!.Value.Cents));
        Assert.Equal(RoundedDivision.Divide(evolution.Totals.Sum(t => t.Cents), 6), evolution.Average.Cents);
    }

    [Fact]
    public void L_evolution_filtree_sur_un_compte_n_a_pas_de_budget_l_annee_et_la_periode_libre_en_ont()
    {
        var lines = new[] { Spent(D(2026, 11, 2), 1000), new SpendingLine(D(2026, 11, 2), 2, 10, Money.FromCents(5000)) };

        var byAccount = SpendingReport.EvolutionByCategory(ReportPeriodKind.Month, CalendarPeriods.MonthContaining(Today), [Monthly(30000, null)], lines, 3, accountId: 1);
        Assert.Equal([null, null, null], byAccount.Budgets);
        Assert.Equal(1000, byAccount.Totals[2].Cents);

        // Année : les budgets mensuels de chaque mois couvert (aucun avant janvier 2026).
        var year = SpendingReport.EvolutionByCategory(ReportPeriodKind.Year, new DatePeriod(D(2026, 1, 1), D(2026, 12, 31)), [Monthly(30000, null)], lines, 2);
        Assert.Equal([null, 360000L], year.Budgets.Select(b => b?.Cents));
        // Période personnalisée de dix jours : 300,00 € × 10/31 (deux périodes en octobre) puis × 10/30 (novembre), au prorata.
        var custom = SpendingReport.EvolutionByCategory(ReportPeriodKind.Custom, new DatePeriod(D(2026, 11, 1), D(2026, 11, 10)), [Monthly(30000, null)], lines, 3);
        Assert.Equal([D(2026, 10, 12), D(2026, 10, 22), D(2026, 11, 1)], custom.Periods.Select(p => p.Start));
        Assert.Equal([9677L, 9677L, 10000L], custom.Budgets.Select(b => b!.Value.Cents));
    }

    [Fact]
    public void Une_periode_personnalisee_a_pour_moyenne_les_periodes_de_meme_duree_qui_la_precedent()
    {
        var lines = new[]
        {
            Spent(D(2026, 8, 15), 6000), // du 1er août au 30 septembre
            Spent(D(2026, 7, 1), 3000), // du 1er juin au 31 juillet
            Spent(D(2026, 5, 31), 99999), // du 1er avril au 31 mai : contient la plus ancienne dépense, donc compte
            Spent(D(2026, 11, 2), 1000),
        };
        var report = SpendingReport.Build(ReportPeriodKind.Custom, new DatePeriod(D(2026, 10, 1), D(2026, 11, 30)), [Food], [], lines);

        // Périodes de 61 jours : 01/08–30/09 et 01/06–31/07 ; 01/04–31/05 commence avant la plus ancienne dépense (31/05) : elle n'est
        // couverte qu'en partie par l'historique et ne compte pas.
        Assert.Equal(2, report.Lines[0].AveragePeriods);
        Assert.Equal(RoundedDivision.Divide(6000 + 3000, 2), report.Lines[0].Average!.Value.Cents);
    }

    [Theory]
    [InlineData(2026, 1, 1, 2026, 12, 31, 360000)] // douze mois complets
    [InlineData(2026, 11, 1, 2026, 11, 30, 30000)] // un mois complet
    [InlineData(2026, 11, 16, 2026, 12, 15, 30000)] // 15/30 de novembre + 15/31 de décembre = 150,00 + 145,16
    [InlineData(2028, 2, 1, 2028, 2, 14, 14483)] // 14/29 de février bissextile
    public void Le_budget_d_une_periode_libre_est_au_prorata_des_jours(int y1, int m1, int d1, int y2, int m2, int d2, long expected)
    {
        var budget = Monthly(30000, null);
        var actual = BudgetRules.AmountOver(budget, new DatePeriod(D(y1, m1, d1), D(y2, m2, d2)))!.Value.Cents;
        Assert.Equal(expected == 30000 && d1 == 16 ? 15000 + 14516 : expected, actual);
    }

    [Fact]
    public void Un_budget_sans_montant_sur_la_periode_n_existe_pas_et_un_budget_retire_compte_zero()
    {
        var budget = Monthly(30000, null, new BudgetVersion(D(2026, 6, 1), null));
        Assert.Null(BudgetRules.AmountOver(budget, new DatePeriod(D(2025, 1, 1), D(2025, 12, 31))));
        Assert.Equal(150000, BudgetRules.AmountOver(budget, new DatePeriod(D(2026, 1, 1), D(2026, 12, 31)))!.Value.Cents); // janvier à mai
        var weekly = new Budget(2, 10, BudgetPeriodKind.Weekly, [new BudgetVersion(D(2026, 1, 1), Money.FromCents(7000))]);
        Assert.Equal(7000 + 3000, BudgetRules.AmountOver(weekly, new DatePeriod(D(2026, 11, 16), D(2026, 11, 25)))!.Value.Cents); // une semaine + 3/7
        var report = SpendingReport.Build(ReportPeriodKind.Year, new DatePeriod(D(2026, 1, 1), D(2026, 12, 31)), [Food], [weekly], [Spent(D(2026, 3, 1), 100)]);
        Assert.NotNull(report.Lines[0].Comparison); // à défaut de budget mensuel, les budgets hebdomadaires
    }

    [Fact]
    public void Les_periodes_personnalisees_se_suivent_sans_trou_ni_chevauchement()
    {
        var period = new DatePeriod(D(2028, 2, 20), D(2028, 3, 5)); // 15 jours, année bissextile

        Assert.Equal(new DatePeriod(D(2028, 2, 5), D(2028, 2, 19)), ReportPeriods.Previous(ReportPeriodKind.Custom, period));
        Assert.Equal(new DatePeriod(D(2028, 3, 6), D(2028, 3, 20)), ReportPeriods.Next(ReportPeriodKind.Custom, period));
        Assert.Null(ReportPeriods.Previous(ReportPeriodKind.Custom, new DatePeriod(DateOnly.MinValue, DateOnly.MinValue.AddDays(2))));
    }

    // ----- Prévisions : virements habituels (correction du 2026-11-28) -----

    private static ForecastResult Forecast(IReadOnlyList<Operation> operations, long? account, int months = 3, IReadOnlySet<long>? seriesOps = null) =>
        ForecastEngine.Compute(new ForecastInput(
            [A(1, 0), A(2, 0)], operations, new Dictionary<long, IReadOnlyList<SplitPart>>(), [], seriesOps ?? new HashSet<long>(), [Food], [], Today, months, account));

    [Fact]
    public void Un_porte_monnaie_alimente_par_virements_ne_baisse_plus_sans_fin()
    {
        var ops = new List<Operation>();
        for (var m = 8; m <= 10; m++)
        {
            ops.Add(Op(m * 10, OperationType.Transfer, 10000, D(2026, m, 5), account: 1, destination: 2));
            ops.Add(Op(m * 10 + 1, OperationType.Expense, 9000, D(2026, m, 10), account: 2, category: 10));
        }

        var wallet = Forecast(ops, account: 2);

        Assert.Equal(3000, wallet.RealBalance.Cents);
        Assert.All(wallet.Months, m => Assert.Equal((10000L, 9000L), (m.TransfersIn.Cents, m.EstimatedExpense.Cents)));
        Assert.Equal(7000, wallet.ForecastBalance.Cents); // + 10,00 € par mois (novembre, décembre, janvier, février)
        Assert.Empty(wallet.Alerts);
        Assert.Contains(wallet.Events, e => e.Type == OperationType.Transfer && e.Source == ForecastSource.Estimate);

        // Vue globale : le virement passe d'un compte à l'autre, le total ne change pas à cause de lui.
        var all = Forecast(ops, account: null);
        Assert.Equal((-27000L, -27000L - 4 * 9000L), (all.RealBalance.Cents, all.ForecastBalance.Cents));
    }

    [Fact]
    public void Un_virement_exceptionnel_est_moyenne_sur_tout_l_historique_et_non_depuis_sa_date()
    {
        var ops = new List<Operation> { Op(1, OperationType.Expense, 100, D(2026, 2, 3), account: 1) }; // le compte existe depuis février
        ops.Add(Op(2, OperationType.Transfer, 60000, D(2026, 10, 15), account: 1, destination: 2));

        var estimates = ForecastEngine.TransferEstimates(
            new ForecastInput([A(1), A(2)], ops, new Dictionary<long, IReadOnlyList<SplitPart>>(), [], new HashSet<long>(), [], [], Today, 3),
            Today, CalendarPeriods.MonthContaining(Today), new HashSet<long> { 1, 2 });

        // Six mois complets (mai à octobre) : 600,00 € ÷ 6 = 100,00 € par mois, et non 600,00 € par mois.
        Assert.Equal([(1L, 2L, 10000L)], estimates.Select(e => (e.Source, e.Destination, e.Average.Cents)));
    }

    [Fact]
    public void Les_virements_deja_faits_ce_mois_ci_et_ceux_des_series_ne_sont_pas_estimes_deux_fois()
    {
        var ops = new List<Operation>
        {
            Op(1, OperationType.Transfer, 10000, D(2026, 10, 5), account: 1, destination: 2),
            Op(2, OperationType.Transfer, 4000, D(2026, 11, 3), account: 1, destination: 2),
            Op(3, OperationType.Transfer, 50000, D(2026, 10, 2), account: 1, destination: 2), // générée par une série : déjà prévue autrement
        };

        var estimates = ForecastEngine.TransferEstimates(
            new ForecastInput([A(1), A(2)], ops, new Dictionary<long, IReadOnlyList<SplitPart>>(), [], new HashSet<long> { 3 }, [], [], Today, 3),
            Today, CalendarPeriods.MonthContaining(Today), new HashSet<long> { 1, 2 });

        Assert.Equal([(1L, 2L, 10000L, 6000L)], estimates.Select(e => (e.Source, e.Destination, e.Average.Cents, e.Remaining.Cents)));
    }

    // ----- Flux de l'argent -----

    [Fact]
    public void Le_flux_equilibre_revenus_depenses_epargne_et_reste()
    {
        var month = CalendarPeriods.MonthContaining(Today);
        var ops = new[]
        {
            Op(1, OperationType.Income, 200000, D(2026, 11, 1), category: 11),
            Op(2, OperationType.Income, 10000, D(2026, 11, 2)),
            Op(3, OperationType.Expense, 60000, D(2026, 11, 3), category: 20),
            Op(4, OperationType.Expense, 30000, D(2026, 11, 4), category: 21),
            Op(5, OperationType.Transfer, 50000, D(2026, 11, 5), account: 1, destination: 9),
            Op(6, OperationType.Transfer, 10000, D(2026, 11, 6), account: 9, destination: 1),
            Op(7, OperationType.Transfer, 7000, D(2026, 11, 6), account: 1, destination: 2),
            Op(8, OperationType.Expense, 99999, D(2026, 11, 28), category: 20),
            Op(9, OperationType.Adjustment, -5000, D(2026, 11, 7)),
        };

        var flow = MoneyFlow.Build(ops, null, month, Today, new HashSet<long> { 9 });

        Assert.Equal([(FlowNodeKind.Income, (long?)11, 200000L), (FlowNodeKind.Income, null, 10000L)], flow.Sources.Select(n => (n.Kind, n.CategoryId, n.Amount.Cents)));
        Assert.Equal(
            [(FlowNodeKind.Expense, (long?)20, 60000L), (FlowNodeKind.Expense, 21, 30000L), (FlowNodeKind.Savings, null, 40000L), (FlowNodeKind.Remainder, null, 80000L)],
            flow.Uses.Select(n => (n.Kind, n.CategoryId, n.Amount.Cents)));
        Assert.Equal(210000, flow.Total.Cents);
    }

    [Fact]
    public void Un_mois_deficitaire_prend_sur_l_epargne_puis_sur_les_soldes()
    {
        var month = CalendarPeriods.MonthContaining(Today);
        var ops = new[]
        {
            Op(1, OperationType.Income, 100000, D(2026, 11, 1)),
            Op(2, OperationType.Expense, 180000, D(2026, 11, 3), category: 20),
            Op(3, OperationType.Transfer, 30000, D(2026, 11, 5), account: 9, destination: 1),
        };

        var flow = MoneyFlow.Build(ops, null, month, Today, new HashSet<long> { 9 });

        Assert.Equal([(FlowNodeKind.Income, 100000L), (FlowNodeKind.SavingsWithdrawal, 30000L), (FlowNodeKind.Shortfall, 50000L)], flow.Sources.Select(n => (n.Kind, n.Amount.Cents)));
        Assert.Equal(180000, flow.Total.Cents);
        Assert.Equal(flow.Sources.Sum(n => n.Amount.Cents), flow.Uses.Sum(n => n.Amount.Cents));
    }

    [Fact]
    public void Le_flux_regroupe_les_petites_depenses_detaille_les_sous_operations_et_ignore_les_virements_sur_un_compte()
    {
        var month = CalendarPeriods.MonthContaining(Today);
        var ops = new List<Operation> { Op(1, OperationType.Income, 100000, D(2026, 11, 1)), Op(2, OperationType.Expense, 9000, D(2026, 11, 2), category: 20) };
        for (var i = 0; i < 5; i++)
            ops.Add(Op(10 + i, OperationType.Expense, 1000 * (5 - i), D(2026, 11, 3), category: 30 + i));
        ops.Add(Op(50, OperationType.Transfer, 20000, D(2026, 11, 4), account: 1, destination: 9));
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>> { [2] = [new SplitPart("a", 21, Money.FromCents(6000)), new SplitPart("b", 22, Money.FromCents(3000))] };

        var flow = MoneyFlow.Build(ops, splits, month, Today, new HashSet<long> { 9 }, accountId: 1, maxExpenseNodes: 3);

        Assert.Equal([(FlowNodeKind.Expense, (long?)21, 6000L, 0), (FlowNodeKind.Expense, 30, 5000L, 0), (FlowNodeKind.Expense, 31, 4000L, 0),
                (FlowNodeKind.OtherExpenses, null, 9000L, 4), (FlowNodeKind.Remainder, null, 76000L, 0)],
            flow.Uses.Select(n => (n.Kind, n.CategoryId, n.Amount.Cents, n.GroupedCount)));
        Assert.True(MoneyFlow.Build([], null, month, Today, new HashSet<long>()).IsEmpty);
        Assert.Equal(333, MoneyFlow.ShareTenths(Money.FromCents(1), Money.FromCents(3)));
        Assert.Null(MoneyFlow.ShareTenths(Money.FromCents(1), Money.Zero));
    }
}
