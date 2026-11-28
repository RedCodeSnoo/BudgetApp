using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le suivi des dépenses et économies budgétaires (§12) et les statistiques (§16) : périodes, catégories avec et sans budget,
// comparaisons hebdomadaire et mensuelle séparées, filtre de compte sans comparaison, moyenne historique, « sans catégorie », évolution,
// répartition par catégorie, mois, soldes, opérations prévues et virements exclus.
public class ReportsTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static Category C(long id, string name, CategoryState state = CategoryState.Active) => new(id, name, CategoryKind.Expense, state, null, null);

    private static SpendingLine L(DateOnly date, long? category, long cents, long account = 1) => new(date, account, category, Money.FromCents(cents));

    private static Budget B(long category, BudgetPeriodKind kind, long cents) =>
        new(category, category, kind, [new BudgetVersion(D(2026, 1, 1), Money.FromCents(cents))]);

    private static readonly DatePeriod November = CalendarPeriods.MonthContaining(D(2026, 11, 4));

    [Fact]
    public void Les_periodes_semaine_mois_annee_et_leur_navigation()
    {
        Assert.Equal(new DatePeriod(D(2026, 11, 2), D(2026, 11, 8)), ReportPeriods.Containing(ReportPeriodKind.Week, D(2026, 11, 4)));
        Assert.Equal(new DatePeriod(D(2026, 1, 1), D(2026, 12, 31)), ReportPeriods.Containing(ReportPeriodKind.Year, D(2026, 6, 4)));
        Assert.Equal(new DatePeriod(D(2025, 1, 1), D(2025, 12, 31)), ReportPeriods.Previous(ReportPeriodKind.Year, ReportPeriods.Containing(ReportPeriodKind.Year, Today)));
        Assert.Equal(CalendarPeriods.MonthContaining(D(2027, 1, 1)), ReportPeriods.Next(ReportPeriodKind.Month, CalendarPeriods.MonthContaining(D(2026, 12, 31))));
        Assert.Null(ReportPeriods.Previous(ReportPeriodKind.Month, CalendarPeriods.MonthContaining(DateOnly.MinValue)));
        Assert.Null(ReportPeriods.Next(ReportPeriodKind.Year, ReportPeriods.Containing(ReportPeriodKind.Year, DateOnly.MaxValue)));
        Assert.Throws<ArgumentOutOfRangeException>(() => ReportPeriods.Containing(ReportPeriodKind.Custom, Today));
    }

    [Fact]
    public void L_exemple_du_cahier_des_charges_differences_par_categorie()
    {
        var categories = new[] { C(1, "Courses"), C(2, "Restaurants"), C(3, "Loisirs"), C(4, "Transport") };
        var budgets = new[] { B(1, BudgetPeriodKind.Monthly, 30000), B(2, BudgetPeriodKind.Monthly, 10000), B(3, BudgetPeriodKind.Monthly, 15000), B(4, BudgetPeriodKind.Monthly, 10000) };
        var lines = new[] { L(D(2026, 11, 2), 1, 25000), L(D(2026, 11, 2), 2, 13000), L(D(2026, 11, 3), 3, 12000), L(D(2026, 11, 3), 4, 11000) };

        var report = SpendingReport.Build(ReportPeriodKind.Month, November, categories, budgets, lines);

        Assert.Equal([5000L, -3000L, 3000L, -1000L], report.Lines.OrderBy(l => l.Category!.Id).Select(l => l.Comparison!.Remaining.Cents));
        Assert.Equal(4000, report.BudgetDifference!.Value.Cents);
        Assert.Equal(61000, report.TotalSpent.Cents);
    }

    [Fact]
    public void Une_categorie_sans_budget_reste_suivie_sans_economie()
    {
        var report = SpendingReport.Build(ReportPeriodKind.Month, November, [C(1, "Courses")], [], [L(D(2026, 11, 2), 1, 2500)]);

        var line = Assert.Single(report.Lines);
        Assert.Equal(2500, line.Spent.Cents);
        Assert.Null(line.Comparison);
        Assert.Null(report.BudgetDifference);
    }

    [Fact]
    public void Les_budgets_hebdomadaire_et_mensuel_donnent_deux_comparaisons_distinctes()
    {
        var budgets = new[] { B(1, BudgetPeriodKind.Weekly, 5000), B(1, BudgetPeriodKind.Monthly, 20000) };
        var lines = new[] { L(D(2026, 11, 3), 1, 6000), L(D(2026, 11, 20), 1, 1000) };

        var week = SpendingReport.Build(ReportPeriodKind.Week, ReportPeriods.Containing(ReportPeriodKind.Week, D(2026, 11, 4)), [C(1, "Courses")], budgets, lines);
        var month = SpendingReport.Build(ReportPeriodKind.Month, November, [C(1, "Courses")], budgets, lines);

        Assert.Equal((5000L, -1000L), (week.Lines[0].Comparison!.Budget.Cents, week.Lines[0].Comparison!.Remaining.Cents));
        Assert.Equal((20000L, 13000L), (month.Lines[0].Comparison!.Budget.Cents, month.Lines[0].Comparison!.Remaining.Cents));
    }

    [Fact]
    public void Annee_et_periode_personnalisee_comparent_aux_budgets_mensuels_mais_pas_un_filtre_de_compte()
    {
        var budgets = new[] { B(1, BudgetPeriodKind.Monthly, 20000) };
        var lines = new[] { L(D(2026, 11, 3), 1, 6000, account: 1), L(D(2026, 11, 4), 1, 1000, account: 2) };

        var year = SpendingReport.Build(ReportPeriodKind.Year, ReportPeriods.Containing(ReportPeriodKind.Year, Today), [C(1, "Courses")], budgets, lines);
        var custom = SpendingReport.Build(ReportPeriodKind.Custom, new DatePeriod(D(2026, 11, 3), D(2026, 11, 3)), [C(1, "Courses")], budgets, lines);
        var account = SpendingReport.Build(ReportPeriodKind.Month, November, [C(1, "Courses")], budgets, lines, accountId: 2);

        // Année : douze mois de budget (200,00 € × 12). Un seul jour de novembre : 200,00 € × 1/30 = 6,67 € (arrondi au centime).
        Assert.Equal((240000L, 233000L), (year.Lines[0].Comparison!.Budget.Cents, year.Lines[0].Comparison!.Remaining.Cents));
        Assert.Equal(6000, custom.Lines[0].Spent.Cents);
        Assert.Equal((667L, BudgetState.Exceeded), (custom.Lines[0].Comparison!.Budget.Cents, custom.Lines[0].Comparison!.State));
        Assert.Null(custom.Lines[0].Average);
        Assert.Null(account.Lines[0].Comparison);
        Assert.Equal(1000, account.Lines[0].Spent.Cents);
    }

    [Fact]
    public void La_moyenne_porte_sur_les_six_periodes_precedentes_au_plus_depuis_la_premiere_depense()
    {
        var lines = new List<SpendingLine> { L(D(2026, 9, 10), 1, 1000), L(D(2026, 10, 10), 1, 2001), L(D(2026, 11, 2), 1, 99999) };

        var report = SpendingReport.Build(ReportPeriodKind.Month, November, [C(1, "Courses")], [], lines);

        // Septembre et octobre seulement (aucune dépense avant) : (1 000 + 2 001) / 2 = 1 500,5 → 1 501 (moitié arrondie en s'éloignant de zéro).
        Assert.Equal((1501L, 2), (report.Lines[0].Average!.Value.Cents, report.Lines[0].AveragePeriods));

        for (var month = 1; month <= 8; month++)
            lines.Add(L(new DateOnly(2026, month, 5), 1, 600));
        var six = SpendingReport.Build(ReportPeriodKind.Month, November, [C(1, "Courses")], [], lines);
        Assert.Equal(6, six.Lines[0].AveragePeriods);
        Assert.Equal((600 * 4 + 1000 + 2001 + 1) / 6, six.Lines[0].Average!.Value.Cents);
    }

    [Fact]
    public void Sans_historique_la_moyenne_n_est_pas_calculable()
    {
        var report = SpendingReport.Build(ReportPeriodKind.Month, November, [C(1, "Courses")], [], [L(D(2026, 11, 2), 1, 100)]);

        Assert.Null(report.Lines[0].Average);
        Assert.Equal(0, report.Lines[0].AveragePeriods);
    }

    [Fact]
    public void Les_depenses_sans_categorie_ont_leur_ligne_et_une_categorie_inactive_vide_est_masquee()
    {
        var categories = new[] { C(1, "Courses"), C(2, "Ancienne", CategoryState.Inactive), C(3, "Active vide") };
        var report = SpendingReport.Build(ReportPeriodKind.Month, November, categories, [], [L(D(2026, 11, 2), null, 700), L(D(2026, 11, 2), 1, 300)]);

        Assert.Equal(["Active vide", "Courses", null], report.Lines.Select(l => l.Category?.Name));
        Assert.Equal(700, report.Lines[^1].Spent.Cents);
        Assert.Equal(1000, report.TotalSpent.Cents);
    }

    [Fact]
    public void Le_filtre_de_categorie_ne_garde_qu_une_ligne()
    {
        var report = SpendingReport.Build(ReportPeriodKind.Month, November, [C(1, "Courses"), C(2, "Loisirs")], [], [L(D(2026, 11, 2), null, 700), L(D(2026, 11, 2), 2, 300)], categoryId: 2);

        Assert.Equal("Loisirs", Assert.Single(report.Lines).Category!.Name);
        Assert.Equal(300, report.TotalSpent.Cents);
    }

    [Fact]
    public void L_evolution_donne_les_periodes_de_la_plus_ancienne_a_la_plus_recente()
    {
        var evolution = SpendingReport.Evolution(ReportPeriodKind.Month, November, [L(D(2026, 10, 2), 1, 400), L(D(2026, 11, 2), 1, 300)], 3);

        Assert.Equal([D(2026, 9, 1), D(2026, 10, 1), D(2026, 11, 1)], evolution.Select(e => e.Period.Start));
        Assert.Equal([0L, 400L, 300L], evolution.Select(e => e.Spent.Cents));
        // Période personnalisée : les périodes de même durée qui la précèdent (30 jours pour novembre).
        var custom = SpendingReport.Evolution(ReportPeriodKind.Custom, November, [L(D(2026, 10, 2), 1, 400)], 3);
        Assert.Equal([(D(2026, 9, 2), D(2026, 10, 1)), (D(2026, 10, 2), D(2026, 10, 31)), (D(2026, 11, 1), D(2026, 11, 30))],
            custom.Select(e => (e.Period.Start, e.Period.End)));
        Assert.Equal([0L, 400L, 0L], custom.Select(e => e.Spent.Cents));
    }

    [Fact]
    public void La_repartition_par_categorie_trie_et_donne_les_parts()
    {
        var lines = new[] { L(D(2026, 11, 2), 1, 300), L(D(2026, 11, 2), 2, 600), L(D(2026, 11, 2), null, 100), L(D(2026, 10, 2), 1, 9999), L(D(2026, 11, 2), 1, 5, account: 2) };

        var shares = Statistics.CategoryBreakdown(lines, November, accountId: 1);

        Assert.Equal([2L, 1L, (long?)null], shares.Select(s => s.CategoryId));
        Assert.Equal([600L, 300L, 100L], shares.Select(s => s.Amount.Cents));
        Assert.Equal([600L, 300L, 100L], shares.Select(s => s.PercentTenths!.Value));
    }

    [Fact]
    public void Les_mois_excluent_virements_ajustements_et_operations_prevues()
    {
        var ops = new[]
        {
            Operation(1, OperationType.Income, 300000, D(2026, 10, 1)),
            Operation(2, OperationType.Expense, 50000, D(2026, 10, 5)),
            Transfer(3, 1, 2, 70000, D(2026, 10, 6)),
            Operation(4, OperationType.Adjustment, -1000, D(2026, 11, 1)),
            Operation(5, OperationType.Expense, 1000, D(2026, 11, 2)),
            Operation(6, OperationType.Expense, 99999, D(2026, 11, 20)),
        };

        var months = Statistics.Months(ops, Today, 2, Today);

        Assert.Equal([D(2026, 10, 1), D(2026, 11, 1)], months.Select(m => m.Month.Start));
        Assert.Equal((300000L, 50000L, 250000L), (months[0].Income.Cents, months[0].Expense.Cents, months[0].Net.Cents));
        Assert.Equal((0L, 1000L, -1000L), (months[1].Income.Cents, months[1].Expense.Cents, months[1].Net.Cents));
    }

    [Fact]
    public void L_evolution_des_soldes_porte_sur_les_comptes_actifs_ou_le_compte_choisi()
    {
        var accounts = new[]
        {
            new Account(1, "A", 1, Money.FromCents(1000), D(2026, 1, 1), AccountState.Active, "blue", null, null),
            new Account(2, "B", 1, Money.FromCents(5000), D(2026, 1, 1), AccountState.Archived, "blue", null, null),
        };
        var ops = new[] { Operation(1, OperationType.Expense, 300, D(2026, 10, 15), 1), Operation(2, OperationType.Income, 99, D(2026, 11, 3), 2) };
        var months = new[] { CalendarPeriods.MonthContaining(D(2026, 10, 1)), November, CalendarPeriods.MonthContaining(D(2026, 12, 1)) };

        var all = Statistics.BalanceEvolution(accounts, ops, months, Today);
        var archived = Statistics.BalanceEvolution(accounts, ops, months, Today, accountId: 2);

        Assert.Equal([D(2026, 10, 31), Today], all.Select(p => p.Date));
        Assert.Equal([700L, 700L], all.Select(p => p.Balance.Cents));
        Assert.Equal([5000L, 5099L], archived.Select(p => p.Balance.Cents));
    }
}
