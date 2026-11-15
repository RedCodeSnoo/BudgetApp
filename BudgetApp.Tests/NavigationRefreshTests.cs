using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Settings;

namespace BudgetApp.Tests;

// Protège la navigation (7.5) : l'entrée « Opérations » est la deuxième, dans l'ordre du §19, et une page qui s'ouvre relit ses données
// (un solde modifié par une opération créée ailleurs est donc à jour).
public class NavigationRefreshTests
{
    private static (MainViewModel Main, AccountsViewModel Accounts, OperationsViewModel Operations) Build(OperationsDatabase db)
    {
        var log = new DialogLog();
        var clock = new FixedClock(OperationTestData.Today);
        var accounts = new AccountsViewModel(
            db.Accounts,
            db.Operations,
            _ => Task.FromResult(false),
            _ => Task.FromResult(false),
            log.ShowMessage,
            log.Confirm,
            (title, message, label) => Task.FromResult(false),
            (title, message, name) => Task.FromResult(false),
            log.OpenForm,
            log.Confirm,
            clock);
        var categories = new CategoriesViewModel(db.Categories, db.Operations, _ => Task.FromResult(false), log.ShowMessage, log.Confirm);
        var operations = log.NewOperationsPage(db);
        var main = new MainViewModel(new AppSettings(), () => { }, accounts, categories, operations);
        return (main, accounts, operations);
    }

    [Fact]
    public void La_navigation_suit_l_ordre_du_cahier_des_charges()
    {
        using var db = new OperationsDatabase();

        var (main, _, _) = Build(db);

        Assert.Equal(["Tableau de bord", "Opérations", "Comptes", "Catégories", "Paramètres"], main.Items.Select(item => item.Title));
    }

    [Fact]
    public void Ouvrir_la_page_comptes_relit_les_soldes_apres_une_operation_creee_ailleurs()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 100000);
        var (main, accounts, _) = Build(db);
        var before = accounts.ActiveRows.Single().BalanceText;

        db.SaveExpense(account.Id, 25000);
        main.Items.Single(item => item.Title == "Comptes").SelectCommand.Execute(null);

        Assert.NotEqual(before, accounts.ActiveRows.Single().BalanceText);
        Assert.Contains("750,00", accounts.ActiveRows.Single().BalanceText);
    }

    [Fact]
    public void Ouvrir_la_page_operations_relit_les_operations()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var (main, _, operations) = Build(db);
        Assert.True(operations.IsEmpty);

        db.SaveExpense(account.Id);
        main.Items.Single(item => item.Title == "Opérations").SelectCommand.Execute(null);

        Assert.False(operations.IsEmpty);
        Assert.Same(operations, main.CurrentPage);
    }

    [Fact]
    public void Avec_toutes_les_pages_la_navigation_suit_l_ordre_complet_du_paragraphe_19()
    {
        using var db = new OperationsDatabase();
        var (_, accounts, operations) = Build(db);
        var categories = new CategoriesViewModel(db.Categories, db.Operations, _ => Task.FromResult(false), (t, m) => Task.CompletedTask, (t, m) => Task.FromResult(false));
        var pages = new MainPages(new DashboardViewModel(), new DashboardViewModel(), new DashboardViewModel(), new DashboardViewModel(),
            new DashboardViewModel(), new DashboardViewModel(), new DashboardViewModel());

        var main = new MainViewModel(new AppSettings(), () => { }, accounts, categories, operations, pages);

        Assert.Equal(
            ["Tableau de bord", "Opérations", "Opérations récurrentes", "Comptes", "Épargne", "Budgets", "Économies budgétaires",
             "Prévisions et cash flow", "Statistiques", "Catégories", "Paramètres"],
            main.Items.Select(item => item.Title));
    }

    [Fact]
    public void L_apercu_du_concepteur_n_ajoute_aucune_page_de_donnees()
    {
        var main = new MainViewModel();

        Assert.Equal(["Tableau de bord", "Paramètres"], main.Items.Select(item => item.Title));
    }
}
