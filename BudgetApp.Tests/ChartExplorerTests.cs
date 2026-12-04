using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Graphiques de la page Statistiques ouverts en grand, chacun avec sa période (demande de l'utilisateur du 2026-12-04). Base temporaire dédiée.
// Aujourd'hui : mercredi 4 novembre 2026.
public sealed class ChartExplorerTests : IDisposable
{
    private readonly OperationsDatabase _db = new();
    private readonly SeriesRepository _series;

    public ChartExplorerTests() => _series = new SeriesRepository(_db.Database);

    public void Dispose() => _db.Dispose();

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    // ----- Périodes (Core) -----

    [Theory]
    [InlineData(ChartGranularity.Day, 2026, 11, 4, 2026, 11, 4)]
    [InlineData(ChartGranularity.Week, 2026, 11, 2, 2026, 11, 8)] // du lundi au dimanche
    [InlineData(ChartGranularity.Month, 2026, 11, 1, 2026, 11, 30)]
    [InlineData(ChartGranularity.Year, 2026, 1, 1, 2026, 12, 31)]
    public void La_periode_d_un_pas_contient_la_date(ChartGranularity granularity, int y1, int m1, int d1, int y2, int m2, int d2) =>
        Assert.Equal(new DatePeriod(D(y1, m1, d1), D(y2, m2, d2)), ChartPeriods.Containing(granularity, Today));

    [Fact]
    public void Les_periodes_se_suivent_sans_trou_par_dessus_les_fins_de_mois_et_d_annee()
    {
        Assert.Equal(new DatePeriod(D(2024, 3, 1), D(2024, 3, 1)), ChartPeriods.Shift(ChartGranularity.Day, new DatePeriod(D(2024, 2, 29), D(2024, 2, 29)), 1));
        Assert.Equal(new DatePeriod(D(2025, 12, 29), D(2026, 1, 4)), ChartPeriods.Shift(ChartGranularity.Week, ChartPeriods.Containing(ChartGranularity.Week, D(2026, 1, 7)), -1));
        Assert.Equal(new DatePeriod(D(2027, 1, 1), D(2027, 1, 31)), ChartPeriods.Shift(ChartGranularity.Month, ChartPeriods.Containing(ChartGranularity.Month, Today), 2));

        var window = ChartPeriods.Window(ChartGranularity.Month, Today, 12);
        Assert.Equal((D(2025, 12, 1), D(2026, 11, 30), 12), (window[0].Start, window[^1].End, window.Count));
        Assert.All(window.Zip(window.Skip(1)), pair => Assert.Equal(pair.First.End.AddDays(1), pair.Second.Start));
        Assert.Equal([14, 12, 12, 5], new[] { ChartGranularity.Day, ChartGranularity.Week, ChartGranularity.Month, ChartGranularity.Year }.Select(ChartPeriods.DefaultCount));
    }

    // ----- Vue agrandie -----

    private StatisticsViewModel Page(Action<ViewModelBase> show)
    {
        var page = new StatisticsViewModel(_db.Operations, _db.Accounts, _db.Categories, new BudgetRepository(_db.Database), new FixedClock(Today))
        {
            SeriesSource = _series.GetSeries,
            ShowOverlay = show,
        };
        page.Refresh();
        return page;
    }

    [Fact]
    public void Chaque_graphique_s_ouvre_en_grand_et_choisit_sa_propre_periode()
    {
        var account = _db.NewAccount("Courant", 100000);
        var food = _db.Categories.CreateCategory(new CategoryInput("Courses", CategoryKind.Expense, "green", null)).Category!;
        _db.SaveExpense(account.Id, 2000, food.Id, D(2026, 11, 2), "Boulangerie");
        _db.SaveExpense(account.Id, 3000, food.Id, D(2026, 11, 4), "Marché");
        _db.SaveExpense(account.Id, 5000, food.Id, D(2026, 10, 15), "Marché");
        ChartExplorerViewModel? opened = null;
        var page = Page(content => opened = (ChartExplorerViewModel)content);

        page.OpenChartCommand.Execute("expenses");

        Assert.Equal(("Où va votre argent", "Novembre 2026", "50,00 €"), (opened!.Title, opened.PeriodText, Plain(opened.TotalText)));
        Assert.True(opened.IsMonth);

        opened.ShowDayCommand.Execute(null); // aujourd'hui seulement
        Assert.Equal(("Mercredi 4 novembre 2026", "30,00 €"), (opened.PeriodText, Plain(opened.TotalText)));
        opened.ShowWeekCommand.Execute(null);
        Assert.Equal(("Semaine du 2 au 8 novembre 2026", "50,00 €"), (opened.PeriodText, Plain(opened.TotalText)));
        opened.ShowMonthCommand.Execute(null);
        opened.PreviousCommand.Execute(null);
        Assert.Equal(("Octobre 2026", "50,00 €"), (opened.PeriodText, Plain(opened.TotalText)));
        opened.ShowYearCommand.Execute(null);
        Assert.Equal(("Année 2026", "100,00 €"), (opened.PeriodText, Plain(opened.TotalText)));
        opened.TodayCommand.Execute(null);
        Assert.Equal("Année 2026", opened.PeriodText);

        // Le flux agrandi détaille davantage d'opérations par catégorie.
        page.OpenChartCommand.Execute("flow");
        Assert.True(opened.IsFlow);
        Assert.Equal(["Marché", "Boulangerie"], opened.FlowNodes.Where(n => n.Column == 3).Select(n => n.Label));
    }

    [Fact]
    public void Le_cash_flow_agrandi_passe_au_jour_ou_a_l_annee_et_prevoit_les_periodes_a_venir()
    {
        var account = _db.NewAccount("Courant", 100000);
        _db.SaveExpense(account.Id, 2000, date: D(2026, 11, 3));
        var result = _series.Create(new SeriesInput(OperationType.Income, "Salaire", Money.FromCents(200000), account.Id, null, null, null, D(2026, 11, 28), null,
            Recurrence.Monthly), Today);
        Assert.True(result.IsSaved);
        ChartExplorerViewModel? opened = null;
        var page = Page(content => opened = (ChartExplorerViewModel)content);

        page.OpenChartCommand.Execute("cashflow");
        Assert.Equal(12, opened!.Labels.Count);
        Assert.Equal("nov. 26", opened.Labels[^1]);

        opened.NextCommand.Execute(null); // décembre : prévu, avec le salaire récurrent
        var income = opened.Series.Single(s => s.Name == "Revenus");
        Assert.Equal((2000.0, true), (income.Values[^1]!.Value, income.IsDashedAt(11)));
        Assert.Equal((0.0, false), (income.Values[^2]!.Value, income.IsDashedAt(10))); // novembre, mois en cours : réel

        opened.ShowDayCommand.Execute(null);
        Assert.Equal(14, opened.Labels.Count);
        Assert.Equal("mar. 1", opened.Labels[^1]); // la période affichée était décembre : les 14 jours finissent le 1er décembre

        opened.ShowYearCommand.Execute(null);
        Assert.Equal(["2022", "2023", "2024", "2025", "2026"], opened.Labels);
    }

    [Fact]
    public void En_prevision_la_page_compte_toute_la_periode_avec_les_operations_prevues_et_recurrentes()
    {
        var account = _db.NewAccount("Courant", 100000);
        var salary = _db.Categories.CreateCategory(new CategoryInput("Salaire", CategoryKind.Income, "blue", null)).Category!;
        _db.SaveExpense(account.Id, 2000, date: D(2026, 11, 3));
        _db.SaveExpense(account.Id, 10000, date: D(2026, 11, 20), description: "Dentiste (prévu)");
        var result = _series.Create(new SeriesInput(OperationType.Income, "Salaire", Money.FromCents(200000), account.Id, null, salary.Id, null, D(2026, 11, 28), null,
            Recurrence.Monthly), Today);
        Assert.True(result.IsSaved);
        ChartExplorerViewModel? opened = null;
        var page = Page(content => opened = (ChartExplorerViewModel)content);

        Assert.Equal(("0,00 €", "20,00 €", "Revenus"), (Plain(page.IncomeText), Plain(page.ExpenseText), page.IncomeLabel));

        page.ShowForecastCommand.Execute(null);

        Assert.Equal(("2 000,00 €", "120,00 €", "Revenus prévus"), (Plain(page.IncomeText), Plain(page.ExpenseText), page.IncomeLabel));
        Assert.Contains(page.FlowNodes, n => n.Column == 0 && n.Label == "Salaire");
        Assert.Contains(page.FlowNodes, n => n.Column == 3 && n.Label == "Dentiste (prévu)");
        Assert.Equal("nov. 26 (prévu)", page.MonthLabels[^1]);

        page.ShowYearCommand.Execute(null); // toute l'année : les mois à venir sont prévus
        Assert.Equal(12, page.MonthLabels.Count);
        Assert.Equal(("déc. 26 (prévu)", "4 000,00 €"), (page.MonthLabels[^1], Plain(page.IncomeText)));

        page.OpenChartCommand.Execute("expenses"); // la vue agrandie s'ouvre dans le même mode
        Assert.True(opened!.IsForecast);
        Assert.Equal("120,00 €", Plain(opened.TotalText));
        opened.ShowRealCommand.Execute(null);
        Assert.Equal("20,00 €", Plain(opened.TotalText));
    }

    // ----- Un compte qui ne reçoit que des virements (livret) -----

    [Fact]
    public void Les_entrees_et_sorties_d_un_compte_comptent_ses_virements_mais_pas_ceux_de_tous_les_comptes()
    {
        var month = CalendarPeriods.MonthContaining(Today);
        Operation Op(long id, OperationType type, long cents, long account, long? destination = null) =>
            new(id, type, D(2026, 11, 2), "x", Money.FromCents(cents), account, destination, DeletedAccountMark.None, null, null, null, null, Today, Today);
        var ops = new[]
        {
            Op(1, OperationType.Income, 100000, 1), Op(2, OperationType.Expense, 30000, 1), Op(3, OperationType.Transfer, 50000, 1, 2),
            Op(4, OperationType.Transfer, 10000, 2, 1), Op(5, OperationType.Adjustment, 999, 2),
        };

        var livret = Core.Reports.CashFlow.AccountFlows(ops, month, Today, accountId: 2);
        Assert.Equal((0L, 50000L, 0L, 10000L, 40000L), (livret.Income.Cents, livret.TransfersIn.Cents, livret.Expense.Cents, livret.TransfersOut.Cents, livret.Net.Cents));
        var all = Core.Reports.CashFlow.AccountFlows(ops, month, Today);
        Assert.Equal((100000L, 30000L, 70000L), (all.In.Cents, all.Out.Cents, all.Net.Cents)); // virements internes ignorés
    }

    [Fact]
    public void Les_statistiques_d_un_livret_montrent_ses_virements_et_sa_projection()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = _db.NewAccount("Horizon Retraite", 0);
        _db.SaveTransfer(courant.Id, livret.Id, 50000, D(2026, 11, 2));
        var result = _series.Create(new SeriesInput(OperationType.Transfer, "Épargne", Money.FromCents(50000), courant.Id, livret.Id, null, null, D(2026, 12, 2), null,
            Recurrence.Monthly), Today);
        Assert.True(result.IsSaved);
        var page = Page(_ => { });
        page.SelectedAccount = page.AccountChoices.Single(c => c.Id == livret.Id);

        Assert.Equal(("Entrées", "500,00 €", "Sorties", "0,00 €"), (page.IncomeLabel, Plain(page.IncomeText), page.ExpenseLabel, Plain(page.ExpenseText)));
        Assert.Equal(("Variation du solde", "+500,00 €", "Solde aujourd'hui : 500,00 €"), (page.NetLabel, Plain(page.NetText), Plain(page.HeroDetail)));
        Assert.Equal(["Virement de Courant"], page.IncomeShares.Select(s => s.Name));
        Assert.Equal("Entrées", page.FlowSeries[0].Name);

        page.ShowForecastCommand.Execute(null);
        page.NextPeriodCommand.Execute(null); // décembre : le virement récurrent est prévu
        Assert.Equal(("Entrées prévues", "500,00 €", "Solde prévu au 31/12/2026 : 1 000,00 €"), (page.IncomeLabel, Plain(page.IncomeText), Plain(page.HeroDetail)));
    }

    // ----- Prévisions agrandies -----

    [Fact]
    public void Les_previsions_s_agrandissent_sur_six_mois_a_cinq_ans_et_se_decalent_mois_par_mois()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = _db.NewAccount("Livret", 0);
        var result = _series.Create(new SeriesInput(OperationType.Transfer, "Épargne", Money.FromCents(50000), courant.Id, livret.Id, null, null, D(2026, 12, 2), null,
            Recurrence.Monthly), Today);
        Assert.True(result.IsSaved);
        ForecastExplorerViewModel? opened = null;
        var page = new ForecastsViewModel(_db.Accounts, _db.Operations, _db.Categories, new BudgetRepository(_db.Database), _series, new FixedClock(Today))
        {
            ShowOverlay = content => opened = (ForecastExplorerViewModel)content,
        };

        page.OpenChartCommand.Execute("balance");
        Assert.True(opened!.IsBalance);
        Assert.Equal(("Octobre 2026 → Mars 2027", 6, 1), (opened.PeriodText, opened.Labels.Count, opened.Highlight)); // un quart de passé, puis l'avenir

        opened.Show60Command.Execute(null);
        Assert.Equal(60, opened.Labels.Count);
        Assert.False(opened.ShowValues);
        opened.Show12Command.Execute(null);
        opened.NextCommand.Execute(null);
        Assert.Equal("Novembre 2026 → Octobre 2027", opened.PeriodText);
        opened.TodayCommand.Execute(null);
        Assert.Equal("Août 2026 → Juillet 2027", opened.PeriodText);

        page.OpenChartCommand.Execute("cashflow");
        opened.SelectedAccount = opened.AccountChoices.Single(c => c.Id == livret.Id);
        var entries = opened.Series.Single(s => s.Name == "Entrées");
        Assert.Equal((0.0, 500.0), (entries.Values[0]!.Value, entries.Values[1]!.Value)); // novembre, puis décembre : le virement mensuel
        Assert.True(entries.IsDashedAt(1));
    }

    [Fact]
    public void Les_soldes_agrandis_sont_projetes_apres_aujourd_hui()
    {
        var account = _db.NewAccount("Courant", 100000);
        var result = _series.Create(new SeriesInput(OperationType.Income, "Salaire", Money.FromCents(200000), account.Id, null, null, null, D(2026, 11, 28), null,
            Recurrence.Monthly), Today);
        Assert.True(result.IsSaved);
        ChartExplorerViewModel? opened = null;
        var page = Page(content => opened = (ChartExplorerViewModel)content);

        page.OpenChartCommand.Execute("balances");
        opened!.NextCommand.Execute(null);
        opened.NextCommand.Execute(null);

        var projection = opened.Series.Single(s => s.Dashed);
        Assert.Equal("7 000,00 €", Plain(projection.ValueTexts[^1])); // 1 000 € + salaires du 28 novembre, 28 décembre et 28 janvier
        Assert.Equal("1 000,00 €", Plain(opened.Series.Single(s => !s.Dashed).ValueTexts[^3]));
    }
}
