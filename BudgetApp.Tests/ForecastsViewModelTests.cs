using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la page « Prévisions et cash flow » (phase 14) : état vide, soldes réel et prévisionnel séparés, horizons, compte choisi,
// avertissements, séries à venir, catégories, comparaison, saisie d'horizon personnalisé, occurrences générées non comptées deux fois.
public sealed class ForecastsViewModelTests : IDisposable
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private readonly OperationsDatabase _db = new();
    private readonly SeriesRepository _series;
    private readonly BudgetRepository _budgets;

    public ForecastsViewModelTests()
    {
        _series = new SeriesRepository(_db.Database);
        _budgets = new BudgetRepository(_db.Database);
    }

    public void Dispose() => _db.Dispose();

    private ForecastsViewModel Page() => new(_db.Accounts, _db.Operations, _db.Categories, _budgets, _series, new FixedClock(Today));

    private void NewSeries(OperationType type, long cents, DateOnly start, long account, long? destination = null, long? category = null) =>
        Assert.True(_series.Create(new SeriesInput(type, "Série", Money.FromCents(cents), account, destination, category, null, start, null, Recurrence.Monthly), Today).IsSaved);

    [Fact]
    public void Sans_donnees_la_page_affiche_un_etat_vide()
    {
        _db.NewAccount("Courant", 100000);

        var page = Page();

        Assert.True(page.HasResult);
        Assert.True(page.IsEmpty);
        Assert.Equal("1 000,00 €", Plain(page.RealBalanceText));
        Assert.Equal("1 000,00 €", Plain(page.ForecastBalanceText));
        Assert.Contains("Historique insuffisant", page.HistoryText);
        Assert.Equal(7, page.Months.Count);
        Assert.Equal("Novembre 2026 (reste du mois)", page.Months[0].MonthText);
    }

    [Fact]
    public void Le_solde_reel_reste_distinct_du_solde_previsionnel_et_les_series_sont_prevues()
    {
        var account = _db.NewAccount("Courant", 100000);
        var livret = _db.NewAccount("Livret", 0);
        NewSeries(OperationType.Income, 200000, D(2026, 11, 25), account.Id);
        NewSeries(OperationType.Expense, 80000, D(2026, 11, 5), account.Id);
        NewSeries(OperationType.Transfer, 10000, D(2026, 11, 10), account.Id, livret.Id);

        var page = Page();

        Assert.False(page.IsEmpty);
        Assert.Equal("1 000,00 €", Plain(page.RealBalanceText));
        Assert.Equal("Solde prévisionnel au 31/05/2027", page.ForecastBalanceLabel);
        // 7 revenus de 2 000 € et 7 dépenses de 800 € (novembre à mai) ; les virements ne changent pas le total global.
        Assert.Equal("+8 400,00 €", Plain(page.CashFlowText));
        Assert.Equal("9 400,00 €", Plain(page.ForecastBalanceText));
        Assert.True(page.HasRecurring);
        Assert.Single(page.RecurringIncomes);
        Assert.Single(page.RecurringExpenses);
        Assert.Equal("Courant → Livret", page.RecurringTransfers.Single().Detail);
        Assert.Equal("Prochaine : 10/11/2026 · 7 fois", page.RecurringTransfers.Single().NextText);
    }

    [Fact]
    public void L_horizon_de_douze_mois_et_un_horizon_personnalise()
    {
        _db.NewAccount("Courant", 100000);
        var page = Page();

        page.SelectedHorizon = page.HorizonChoices.Single(h => h.Months == 12);
        Assert.Equal("Du 05/11/2026 au 30/11/2027", page.HorizonText);
        Assert.Equal(13, page.Months.Count);

        page.SelectedHorizon = page.HorizonChoices.Single(h => h.Months is null);
        Assert.True(page.IsCustom);
        page.CustomEndText = "15/01/2027";
        Assert.Equal("Du 05/11/2026 au 31/01/2027", page.HorizonText);

        page.CustomEndText = "01/01/2020";
        Assert.True(page.HasMessage);
        Assert.False(page.HasResult);
        page.CustomEndText = "01/01/2099";
        Assert.Contains("limité", page.Message);
    }

    [Fact]
    public void Un_compte_choisi_montre_ses_virements_et_un_avertissement_de_solde_negatif()
    {
        var account = _db.NewAccount("Courant", 10000);
        var livret = _db.NewAccount("Livret", 0);
        NewSeries(OperationType.Transfer, 15000, D(2026, 11, 10), account.Id, livret.Id);
        var page = Page();

        page.SelectedAccount = page.AccountChoices.Single(c => c.Id == account.Id);

        Assert.True(page.IsSingleAccount);
        Assert.Equal(("-150,00 €", "envoyés 150,00 €"), (Plain(page.Months[0].TransfersText).Replace('\u2212', '-'), Plain(page.Months[0].TransfersDetail)));
        Assert.Equal("D'ici le 31/05/2027, le solde du compte « Courant » passerait de 100,00 € à -950,00 € (-1 050,00 €).", Plain(page.SummaryText).Replace('\u2212', '-'));
        Assert.True(page.HasAlerts);
        Assert.Equal("Courant : solde prévisionnel négatif le 10/11/2026 (−50,00 €).", Plain(page.Alerts[0]));
        Assert.True(page.Months[0].IsNegativeBalance);
    }

    [Fact]
    public void Les_occurrences_deja_generees_ne_sont_pas_estimees_une_seconde_fois()
    {
        var account = _db.NewAccount("Courant", 100000);
        var c = _db.NewCategory("Logement");
        NewSeries(OperationType.Expense, 80000, D(2026, 5, 1), account.Id, category: c.Id); // génère mai à novembre

        var page = Page();

        // Les seules dépenses sont des occurrences de la série : elles ne forment pas un historique à estimer.
        Assert.Contains("Historique insuffisant", page.HistoryText);
        Assert.All(page.Months, m => Assert.False(m.HasExpenseDetail || m.HasIncomeDetail));
        Assert.Equal("−800,00 €", Plain(page.Months[1].ExpenseText));
    }

    [Fact]
    public void Les_categories_montrent_moyenne_budget_et_economie_prevue()
    {
        var account = _db.NewAccount("Courant", 100000);
        var c = _db.NewCategory("Courses");
        for (var m = 5; m <= 10; m++)
            _db.SaveExpense(account.Id, 17000, c.Id, new DateOnly(2026, m, 3));
        _budgets.SetBudget(c.Id, BudgetPeriodKind.Monthly, Money.FromCents(20000), new DateOnly(2026, 1, 1));
        var page = Page();
        page.SelectedHorizon = page.HorizonChoices.Single(h => h.Months == 12);

        var line = page.Categories.Single(l => l.Name == "Courses");

        Assert.True(page.HasCategories);
        Assert.Equal(("170,00 €", "200,00 €", "+30,00 €"), (Plain(line.AverageText), Plain(line.BudgetText), Plain(line.SavingText)));
        Assert.Equal(("2 040,00 €", "2 400,00 €", "+360,00 €"), (Plain(line.ForecastText), Plain(line.BudgetFullText), Plain(line.SavingFullText)));
        Assert.True(page.HasChecks);
        Assert.Equal("Octobre 2026", page.Checks[^1].MonthText);
    }

    [Fact]
    public void Une_operation_planifiee_compte_dans_la_prevision_mais_pas_dans_le_solde_reel()
    {
        var account = _db.NewAccount("Courant", 100000);
        _db.SaveExpense(account.Id, 30000, null, new DateOnly(2026, 12, 15));

        var page = Page();

        Assert.Equal("1 000,00 €", Plain(page.RealBalanceText));
        Assert.Equal("700,00 €", Plain(page.ForecastBalanceText));
        Assert.Equal(("−300,00 €", "-300,00 €"), (Plain(page.Months[1].ExpenseText), Plain(page.Months[1].ChangeText).Replace('\u2212', '-')));
    }
}
