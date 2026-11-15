using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Budgets;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le tableau de bord (phase 9) : état vide, patrimoine en soldes réels, revenus et dépenses du mois (virements et ajustements exclus),
// filtre par compte, comptes en alerte, budgets du mois, opérations récentes et à venir, navigation entre les mois, raccourci.
public class HomeViewModelTests
{
    private static HomeViewModel Home(OperationsDatabase db, DialogLog log, Func<DateOnly, IReadOnlyList<UpcomingItem>>? series = null)
    {
        var home = new HomeViewModel(db.Accounts, db.Operations, db.Categories, new BudgetRepository(db.Database), new FixedClock(Today),
            log.OpenForm, log.ShowMessage, log.Confirm, series);
        home.Refresh();
        return home;
    }

    private static string N(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    [Fact]
    public void Sans_compte_le_tableau_de_bord_invite_a_en_creer_un()
    {
        using var db = new OperationsDatabase();

        var home = Home(db, new DialogLog());

        Assert.True(home.IsEmpty);
        Assert.False(home.HasData);
    }

    [Fact]
    public void Le_patrimoine_est_la_somme_des_soldes_reels_des_comptes_actifs()
    {
        using var db = new OperationsDatabase();
        var courant = db.NewAccount("Courant", 100000);
        var archived = db.NewAccount("Ancien", 50000);
        db.Accounts.Archive(archived.Id);
        db.SaveExpense(courant.Id, 20000, date: Today);
        db.SaveExpense(courant.Id, 99900, date: Today.AddDays(5));

        var home = Home(db, new DialogLog());

        Assert.Contains("800,00", N(home.BalanceText));
        Assert.StartsWith("Patrimoine total", home.BalanceLabel);
    }

    [Fact]
    public void Revenus_depenses_et_difference_du_mois_virements_et_ajustements_exclus()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant", 100000);
        var b = db.NewAccount("Livret", 0);
        db.SaveIncome(a.Id, 200000, date: Today);
        db.SaveExpense(a.Id, 50000, date: Today);
        db.SaveTransfer(a.Id, b.Id, 30000, Today);
        db.SaveAdjustment(a.Id, -1000, Today);
        db.SaveExpense(a.Id, 7000, date: new DateOnly(2026, 10, 15));

        var home = Home(db, new DialogLog());

        Assert.Equal("Novembre 2026", home.MonthText);
        Assert.Contains("2 000,00", N(home.IncomeText));
        Assert.Contains("500,00", N(home.ExpenseText));
        Assert.StartsWith("+", home.NetText);
        Assert.Contains("1 500,00", N(home.NetText));

        home.PreviousMonthCommand.Execute(null);
        Assert.Equal("Octobre 2026", home.MonthText);
        Assert.Contains("70,00", N(home.ExpenseText));
        Assert.True(home.IsNetNegative);
        Assert.False(home.IsCurrentMonth);
        home.CurrentMonthCommand.Execute(null);
        Assert.True(home.IsCurrentMonth);
    }

    [Fact]
    public void Choisir_un_compte_affiche_son_solde_reel_et_ses_seules_operations()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant", 100000);
        var b = db.NewAccount("Livret", 5000);
        db.SaveIncome(a.Id, 1000, date: Today);
        db.SaveIncome(b.Id, 3000, date: Today);
        var home = Home(db, new DialogLog());

        home.SelectedAccount = home.AccountChoices.Single(choice => choice.Id == b.Id);

        Assert.Equal("Solde réel de « Livret »", home.BalanceLabel);
        Assert.Contains("80,00", N(home.BalanceText));
        Assert.Contains("30,00", N(home.IncomeText));
        Assert.Single(home.RecentRows);
    }

    [Fact]
    public void Les_comptes_negatifs_ou_au_dela_du_decouvert_sont_signales()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant", 1000);
        db.NewAccount("Livret", 5000);
        var archived = db.NewAccount("Ancien", -5000);
        db.Accounts.Archive(archived.Id);
        db.SaveExpense(a.Id, 3000, date: Today);

        var home = Home(db, new DialogLog());

        // Un compte archivé n'est pas signalé, même en négatif.
        var alert = Assert.Single(home.Alerts);
        Assert.Equal("Courant", alert.Name);
        Assert.Equal("Solde négatif", alert.AlertText);
        Assert.True(home.HasAlerts);
    }

    [Fact]
    public void Les_budgets_mensuels_du_mois_sont_affiches_seulement_s_ils_existent()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant", 100000);
        var courses = db.NewCategory("Courses");
        db.NewCategory("Loisirs");
        new BudgetRepository(db.Database).SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), Today);
        db.SaveExpense(a.Id, 25000, courses.Id, Today);

        var home = Home(db, new DialogLog());

        var row = Assert.Single(home.BudgetRows);
        Assert.Equal("Courses", row.Name);
        Assert.Contains("50,00", N(row.RemainingText));
        Assert.False(row.CanEdit);
    }

    [Fact]
    public void Les_recentes_sont_limitees_a_cinq_et_les_prochaines_a_trente_jours()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant", 100000);
        for (var i = 0; i < 7; i++)
            db.SaveExpense(a.Id, 100, date: Today.AddDays(-i), description: "Passée " + i);
        db.SaveExpense(a.Id, 100, date: Today.AddDays(10), description: "Dans 10 jours");
        db.SaveExpense(a.Id, 100, date: Today.AddDays(40), description: "Dans 40 jours");

        var home = Home(db, new DialogLog());

        Assert.Equal(5, home.RecentRows.Count);
        Assert.Equal("Passée 0", home.RecentRows[0].Description);
        var upcoming = Assert.Single(home.UpcomingRows);
        Assert.Equal("Dans 10 jours", upcoming.Description);
        Assert.Equal("Prévue", upcoming.Origin);
    }

    [Fact]
    public void Les_prochaines_occurrences_recurrentes_sont_fusionnees_et_filtrees_par_compte()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("Courant", 100000);
        var b = db.NewAccount("Livret", 0);
        db.SaveExpense(a.Id, 100, date: Today.AddDays(5), description: "Prévue");
        var series = new List<UpcomingItem>
        {
            new(Today.AddDays(2), "Loyer", "Logement · Courant", "−700,00 €", [a.Id], true),
            new(Today.AddDays(3), "Épargne", "Courant → Livret", "100,00 €", [b.Id], true),
        };
        var home = Home(db, new DialogLog(), _ => series);

        Assert.Equal(["Loyer", "Épargne", "Prévue"], home.UpcomingRows.Select(item => item.Description));

        home.SelectedAccount = home.AccountChoices.Single(choice => choice.Id == b.Id);
        Assert.Equal(["Épargne"], home.UpcomingRows.Select(item => item.Description));
        Assert.Equal("Récurrente", home.UpcomingRows[0].Origin);
    }

    [Fact]
    public async Task Le_raccourci_ouvre_le_formulaire_ou_explique_qu_il_faut_un_compte_actif()
    {
        using var db = new OperationsDatabase();
        var log = new DialogLog();
        var home = Home(db, log);

        await home.NewOperationCommand.ExecuteAsync(null);
        Assert.Equal("Aucun compte actif", Assert.Single(log.Messages).Title);

        db.NewAccount("Courant");
        home.Refresh();
        await home.NewOperationCommand.ExecuteAsync(null);
        Assert.Equal("Nouvelle opération", Assert.Single(log.Forms).Title);
    }

    [Fact]
    public void Une_panne_de_lecture_est_annoncee()
    {
        using var db = new OperationsDatabase();
        var home = Home(db, new DialogLog());
        using (var connection = db.Database.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE budget_versions;";
            command.ExecuteNonQuery();
        }

        home.Refresh();

        Assert.True(home.HasLoadError);
    }
}
