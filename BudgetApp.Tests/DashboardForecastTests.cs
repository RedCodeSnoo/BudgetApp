using BudgetApp.Core.Accounts;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Envelopes;
using BudgetApp.Infrastructure.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Tableau de bord en mode Prévision, cash flow navigable, carte Épargne et courbe de la page Épargne (demande de l'utilisateur du 2026-12-04).
// Base temporaire dédiée. Aujourd'hui : 4 novembre 2026.
public sealed class DashboardForecastTests : IDisposable
{
    private readonly OperationsDatabase _db = new();
    private readonly DialogLog _log = new();
    private readonly SeriesRepository _series;

    public DashboardForecastTests() => _series = new SeriesRepository(_db.Database);

    public void Dispose() => _db.Dispose();

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private long SavingsAccount(string name, long cents)
    {
        var type = _db.Accounts.GetTypes().FirstOrDefault(t => t.IsSavings) ?? _db.Accounts.CreateType("Livret", isSavings: true).Type!;
        var result = _db.Accounts.CreateAccount(AccountsDatabase.Input(name, cents), type.Id, AccountsDatabase.CreatedOn);
        Assert.True(result.IsSaved);
        return result.Account!.Id;
    }

    private void NewSeries(OperationType type, string description, long cents, long account, DateOnly start, long? destination = null, long? category = null)
    {
        var result = _series.Create(new SeriesInput(type, description, Money.FromCents(cents), account, destination, category, null, start, null, Recurrence.Monthly), Today);
        Assert.True(result.IsSaved, result.Status.ToString());
    }

    private HomeViewModel Home()
    {
        var home = new HomeViewModel(_db.Accounts, _db.Operations, _db.Categories, new FixedClock(Today), _log.OpenForm, _log.ShowMessage, _log.Confirm)
        {
            SeriesSource = _series.GetSeries,
        };
        home.Refresh();
        return home;
    }

    private static Operation Op(long id, OperationType type, long cents, DateOnly date, long account, long? destination = null) =>
        new(id, type, date, "x", Money.FromCents(cents), account, destination, DeletedAccountMark.None, null, null, null, null, date, date);

    private static Series S(long id, OperationType type, long cents, DateOnly start, long account, long? destination = null, SeriesState state = SeriesState.Active) =>
        new(id, type, "Série " + id, Money.FromCents(cents), account, destination, null, null, start, null, Recurrence.Monthly, state, false, null, start, start);

    // ----- Avenir connu (Core) -----

    [Fact]
    public void L_avenir_connu_ajoute_les_occurrences_a_venir_des_series_actives_seulement()
    {
        var states = new Dictionary<long, AccountState> { [1] = AccountState.Active, [2] = AccountState.Archived };
        var operations = new[] { Op(1, OperationType.Expense, 1000, D(2026, 11, 2), 1) };
        var series = new[]
        {
            S(1, OperationType.Income, 200000, D(2026, 10, 28), 1), // 28 novembre et 28 décembre
            S(2, OperationType.Expense, 5000, D(2026, 1, 1), 2), // compte archivé : rien
            S(3, OperationType.Expense, 5000, D(2026, 1, 1), 1, state: SeriesState.Suspended), // suspendue : rien
        };

        var known = KnownFuture.WithUpcomingSeries(operations, series, states, Today, D(2026, 12, 31));

        Assert.Equal([(1L, D(2026, 11, 2)), (-1L, D(2026, 11, 28)), (-2L, D(2026, 12, 28))], known.Select(o => (o.Id, o.Date)));
        Assert.Same(operations[0], known[0]);
        Assert.Single(KnownFuture.WithUpcomingSeries(operations, series, states, Today, Today)); // pas d'avenir demandé : rien d'ajouté
    }

    [Theory]
    [InlineData(2026, 11, 2026, 11, 30)] // mois en cours : sa fin
    [InlineData(2027, 2, 2027, 2, 28)] // mois futur : sa fin
    [InlineData(2026, 10, 2026, 11, 4)] // mois passé : aujourd'hui (rien de plus à prévoir)
    public void Le_jour_de_reference_d_une_prevision_est_la_fin_de_la_periode_future(int y, int m, int ey, int em, int ed) =>
        Assert.Equal(D(ey, em, ed), KnownFuture.AsOf(CalendarPeriods.MonthContaining(D(y, m, 1)), Today));

    [Fact]
    public void La_courbe_de_l_epargne_est_reelle_puis_projetee_avec_les_virements_recurrents()
    {
        var accounts = new[]
        {
            new Account(1, "Courant", 1, Money.FromCents(100000), D(2025, 1, 1), AccountState.Active, "blue", null, null),
            new Account(2, "Livret", 2, Money.FromCents(50000), D(2025, 1, 1), AccountState.Active, "green", null, null),
        };
        var savings = new HashSet<long> { 2 };
        var operations = new[] { Op(1, OperationType.Transfer, 10000, D(2026, 9, 15), 1, 2), Op(2, OperationType.Transfer, 2000, D(2026, 12, 1), 1, 2) };
        var known = KnownFuture.WithUpcomingSeries(operations, [S(1, OperationType.Transfer, 5000, D(2026, 11, 10), 1, 2)], accounts.ToDictionary(a => a.Id, a => a.State), Today, D(2027, 1, 31));

        Assert.Equal(D(2026, 9, 15), KnownFuture.FirstSavingsActivity(accounts, savings, operations, Today));
        var points = KnownFuture.SavingsByMonth(accounts, savings, known, D(2026, 8, 20), D(2027, 1, 1), Today);

        Assert.Equal(
            [(D(2026, 8, 31), 50000L, false), (D(2026, 9, 30), 60000L, false), (D(2026, 10, 31), 60000L, false), (Today, 60000L, false),
             (D(2026, 12, 31), 72000L, true), (D(2027, 1, 31), 77000L, true)],
            points.Select(p => (p.Date, p.Total.Cents, p.IsProjected)));
    }

    // ----- Tableau de bord -----

    [Fact]
    public void En_prevision_le_mois_compte_les_operations_prevues_et_recurrentes_et_le_patrimoine_suit()
    {
        var account = _db.NewAccount("Courant", 100000);
        var rent = _db.NewCategory("Logement");
        NewSeries(OperationType.Income, "Salaire", 200000, account.Id, D(2026, 11, 28));
        NewSeries(OperationType.Expense, "Loyer", 70000, account.Id, D(2026, 11, 5), category: rent.Id);
        _db.SaveExpense(account.Id, 10000, date: D(2026, 11, 20), description: "Dentiste (prévu)");
        var home = Home();

        Assert.Equal(("0,00 €", "0,00 €", "1 000,00 €"), (Plain(home.IncomeText), Plain(home.ExpenseText), Plain(home.BalanceText)));
        Assert.True(home.ShowUpcoming);

        home.ShowForecastCommand.Execute(null);

        Assert.Equal(("2 000,00 €", "800,00 €", "+1 200,00 €"), (Plain(home.IncomeText), Plain(home.ExpenseText), Plain(home.NetText)));
        Assert.Equal(("Patrimoine prévu au 30/11/2026", "2 200,00 €"), (home.BalanceLabel, Plain(home.BalanceText)));
        Assert.Equal("Revenus prévus du mois", home.IncomeLabel);
        Assert.Contains(home.TopCategories, c => c.Name == "Logement" && Plain(c.AmountText) == "700,00 €");
        Assert.False(home.ShowUpcoming); // pas de « prochaines opérations » en mode Prévision
        Assert.Equal(2, home.RecentColumnSpan);

        home.NextMonthCommand.Execute(null);

        Assert.Equal(("2 000,00 €", "700,00 €"), (Plain(home.IncomeText), Plain(home.ExpenseText)));
        Assert.Equal(("Patrimoine prévu au 31/12/2026", "3 500,00 €"), (home.BalanceLabel, Plain(home.BalanceText)));

        home.ShowRealCommand.Execute(null);

        Assert.Equal(("0,00 €", "1 000,00 €"), (Plain(home.IncomeText), Plain(home.BalanceText))); // le réel ne compte que ce qui est fait
    }

    [Fact]
    public void Le_cash_flow_se_deplace_avec_ses_fleches_et_marque_les_mois_prevus()
    {
        var account = _db.NewAccount("Courant", 100000);
        NewSeries(OperationType.Income, "Salaire", 200000, account.Id, D(2026, 11, 28));
        _db.SaveExpense(account.Id, 3000, date: D(2026, 10, 10));
        var home = Home();

        Assert.Equal(["juin 26", "juil. 26", "août 26", "sept. 26", "oct. 26", "nov. 26"], home.MonthLabels);
        Assert.Equal("Juin 2026 – novembre 2026", home.FlowTitle);
        Assert.False(home.HasPredictedFlow);

        home.NextFlowCommand.Execute(null);
        home.NextFlowCommand.Execute(null);

        Assert.Equal(["août 26", "sept. 26", "oct. 26", "nov. 26", "déc. 26 (prévu)", "janv. 27 (prévu)"], home.MonthLabels);
        Assert.True(home.HasPredictedFlow);
        // Revenus et dépenses côte à côte ; les mois prévus sont estompés dans la même série.
        var income = home.FlowSeries.Single(s => s.Name == "Revenus");
        Assert.Equal(new double?[] { 0, 0, 0, 0, 2000, 2000 }, income.Values);
        Assert.Equal([false, false, false, false, true, true], income.DashedPoints!);
        Assert.Equal(new double?[] { 0, 0, 30, 0, 0, 0 }, home.FlowSeries.Single(s => s.Name == "Dépenses").Values); // dépenses en positif

        home.ShowForecastCommand.Execute(null); // en Prévision, le mois en cours est prévu en entier
        Assert.Equal("nov. 26 (prévu)", home.MonthLabels[3]);

        home.CurrentMonthCommand.Execute(null); // changer le mois du tableau de bord replace le graphique
        Assert.Equal("Juin 2026 – novembre 2026", home.FlowTitle);
    }

    [Fact]
    public void La_carte_epargne_projette_un_an_ou_cinq_ans()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 100000);
        NewSeries(OperationType.Transfer, "Épargne automatique", 10000, courant.Id, D(2026, 11, 10), destination: livret);
        var home = Home();

        Assert.True(home.HasSavings);
        Assert.Equal(("1 000,00 €", "Prévue fin novembre 2027", "2 300,00 €"), (Plain(home.SavingsNowText), home.SavingsProjectedLabel, Plain(home.SavingsProjectedText)));
        Assert.Equal("+108,33 € par mois", Plain(home.SavingsPerMonthText)); // 1 300 € sur 12 mois
        Assert.Equal(24, home.SavingsLabels.Count); // douze mois passés (dont le mois en cours), puis douze mois projetés
        Assert.Equal(("déc. 25", "nov. 27"), (home.SavingsLabels[0], home.SavingsLabels[^1]));
        Assert.Equal(["Livret A"], home.SavingsAccounts.Select(a => a.Name));
        Assert.Equal(11, home.SavingsHighlight); // le mois en cours est mis en valeur
        Assert.True(home.SavingsSeries.Single().IsDashedAt(12)); // décembre 2026 : projeté
        Assert.False(home.SavingsSeries.Single().IsDashedAt(11));

        home.ShowFiveYearsCommand.Execute(null);

        Assert.Equal(("Prévue fin novembre 2031", "7 100,00 €"), (home.SavingsProjectedLabel, Plain(home.SavingsProjectedText)));
        Assert.Equal(72, home.SavingsLabels.Count);
    }

    [Fact]
    public void Sans_compte_d_epargne_la_carte_l_explique()
    {
        _db.NewAccount("Courant", 300000);
        Assert.False(Home().HasSavings);
    }

    // ----- Page Épargne -----

    [Fact]
    public void La_courbe_de_la_page_epargne_part_de_la_premiere_operation_et_projette_un_an_apres_le_mois_choisi()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 0);
        _db.SaveTransfer(courant.Id, livret, 20000, D(2026, 9, 15));
        NewSeries(OperationType.Transfer, "Épargne automatique", 5000, courant.Id, D(2026, 12, 1), destination: livret);
        var page = new SavingsViewModel(_db.Accounts, _db.Operations, _db.Categories, new EnvelopeRepository(_db.Database), new FixedClock(Today),
            _ => Task.FromResult(false), _ => Task.FromResult(false), _log.ShowMessage, _log.Confirm)
        {
            SeriesSource = _series.GetSeries,
        };
        page.Refresh();

        Assert.Equal("Depuis septembre 2026, projection jusqu'en novembre 2027", page.EvolutionTitle);
        Assert.Equal(15, page.EvolutionLabels.Count);
        var bars = page.EvolutionSeries.Single();
        Assert.Equal("800,00 €", Plain(bars.ValueTexts[^1])); // 200 € + 12 × 50 € (décembre 2026 à novembre 2027)
        Assert.True(bars.IsDashedAt(14));
        Assert.Equal(2, page.EvolutionHighlight); // novembre 2026, le mois choisi
        Assert.Equal(("Total de l'épargne (comptes actifs)", "200,00 €"), (page.SavingsTotalLabel, Plain(page.SavingsTotalText)));

        page.NextMonthCommand.Execute(null);

        Assert.Equal("Depuis septembre 2026, projection jusqu'en décembre 2027", page.EvolutionTitle);
        Assert.Equal(16, page.EvolutionLabels.Count);
        Assert.Equal(3, page.EvolutionHighlight);
        // Mois futur : total, comptes et mouvements prévus avec l'opération récurrente du 1er décembre.
        Assert.True(page.IsProjectedMonth);
        Assert.Equal(("Épargne prévue fin décembre 2026", "250,00 €"), (page.SavingsTotalLabel, Plain(page.SavingsTotalText)));
        Assert.Equal("250,00 €", Plain(page.SavingsAccounts.Single().BalanceText));
        Assert.Equal(("50,00 €", "+50,00 €"), (Plain(page.DepositsText), Plain(page.NetText)));
        Assert.StartsWith("Prévu en décembre 2026", page.FlowsCaption);

        page.PreviousMonthCommand.Execute(null);
        page.PreviousMonthCommand.Execute(null);
        Assert.Equal(("Épargne fin octobre 2026", "200,00 €", "En octobre 2026"), (page.SavingsTotalLabel, Plain(page.SavingsTotalText), page.FlowsCaption));
    }
}
