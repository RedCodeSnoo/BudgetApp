using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Reports;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Budgets;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les écrans de la phase 13 : sous-opérations dans le formulaire et dans la liste des opérations, page « Économies budgétaires »,
// page « Statistiques », budgets et tableau de bord qui comptent les sous-opérations. Aujourd'hui : 4 novembre 2026.
public sealed class Phase13ViewModelTests : IDisposable
{
    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private readonly OperationsDatabase _db = new();
    private readonly DialogLog _log = new();

    public void Dispose() => _db.Dispose();

    private OperationFormViewModel NewForm() =>
        OperationFormViewModel.ForCreate(_db.Operations, _db.Accounts.GetAccounts(), _db.Categories.GetCategories(), () => Today, _log.ShowMessage, _log.Confirm);

    private static SplitPart P(string name, long? category, long cents) => new(name, category, Money.FromCents(cents));

    private long DetailedExpense(long account, long parentCategory, params SplitPart[] parts) =>
        _db.Operations.CreateOperation(Input(OperationType.Expense, "Courses du samedi", 20000, Today, account, null, parentCategory), Today, null, parts).Operation!.Id;

    [Fact]
    public async Task Le_formulaire_enregistre_des_sous_operations_et_affiche_le_reste()
    {
        var account = _db.NewAccount("Courant");
        var courses = _db.NewCategory("Courses");
        var legumes = _db.NewCategory("Légumes");
        var form = NewForm();
        form.AmountText = "200";
        form.Description = "Courses du samedi";
        form.SelectedCategory = form.CategoryChoices.Single(c => c.Id == courses.Id);

        form.AddPartCommand.Execute(null);
        var part = form.Parts.Single();
        part.Name = "Légumes";
        part.AmountText = "10";
        part.SelectedCategory = part.CategoryChoices.Single(c => c.Id == legumes.Id);

        Assert.True(form.ShowParts);
        Assert.True(form.HasParts);
        Assert.Equal("Détaillé : 10,00 € · Reste dans la catégorie principale : 190,00 €", Plain(form.PartsSummary));
        await form.SaveCommand.ExecuteAsync(null);

        var id = _db.Operations.GetOperations().Single().Id;
        Assert.Equal([("Légumes", (long?)legumes.Id, 1000L)], _db.Operations.GetSplitsOf(id).Select(p => (p.Name, p.CategoryId, p.Amount.Cents)));
        Assert.Equal(account.Id, _db.Operations.GetOperation(id)!.AccountId);
    }

    [Fact]
    public async Task Le_formulaire_signale_une_somme_trop_grande_et_une_categorie_manquante()
    {
        _db.NewAccount("Courant");
        var form = NewForm();
        form.AmountText = "10";
        form.Description = "Achat";
        form.AddPartCommand.Execute(null);
        form.Parts[0].Name = "A";
        form.Parts[0].AmountText = "11";

        Assert.Contains("plus que le montant", form.PartsSummary);
        await form.SaveCommand.ExecuteAsync(null);

        Assert.Contains("La somme des sous-opérations dépasse le montant de l'opération.", form.PartsError);
        Assert.Contains("Chaque sous-opération doit avoir une catégorie.", form.PartsError);
        Assert.Empty(_db.Operations.GetOperations());
    }

    [Fact]
    public async Task Un_montant_de_sous_operation_illisible_est_signale()
    {
        _db.NewAccount("Courant");
        var form = NewForm();
        form.AmountText = "10";
        form.Description = "Achat";
        form.AddPartCommand.Execute(null);
        form.Parts[0].AmountText = "abc";

        await form.SaveCommand.ExecuteAsync(null);

        Assert.StartsWith("Le montant d'une sous-opération est illisible", form.PartsError);
        Assert.Equal(string.Empty, form.PartsSummary);
    }

    [Fact]
    public async Task Modifier_une_operation_detaillee_charge_et_retire_ses_sous_operations()
    {
        var account = _db.NewAccount("Courant");
        var c = _db.NewCategory("Courses");
        var id = DetailedExpense(account.Id, c.Id, P("Eau", c.Id, 300), P("Pain", c.Id, 200));
        var form = OperationFormViewModel.ForEdit(_db.Operations, _db.Accounts.GetAccounts(), _db.Categories.GetCategories(), _db.Operations.GetOperation(id)!, () => Today, _log.ShowMessage, _log.Confirm);

        Assert.Equal(["Eau", "Pain"], form.Parts.Select(p => p.Name));
        Assert.Equal(c.Id, form.Parts[0].SelectedCategory!.Id);
        form.Parts[0].RemoveCommand.Execute(null);
        await form.SaveCommand.ExecuteAsync(null);

        Assert.Equal(["Pain"], _db.Operations.GetSplitsOf(id).Select(p => p.Name));
    }

    [Fact]
    public void Passer_en_revenu_retire_les_categories_de_depense_des_sous_operations_et_un_virement_n_a_pas_de_detail()
    {
        _db.NewAccount("A");
        _db.NewAccount("B");
        var c = _db.NewCategory("Courses");
        var form = NewForm();
        form.AddPartCommand.Execute(null);
        form.Parts[0].SelectedCategory = form.Parts[0].CategoryChoices.Single(x => x.Id == c.Id);

        form.TypeOptions.Single(t => t.Type == OperationType.Income).SelectCommand.Execute(null);
        Assert.Null(form.Parts[0].SelectedCategory!.Id);

        form.TypeOptions.Single(t => t.Type == OperationType.Transfer).SelectCommand.Execute(null);
        Assert.False(form.ShowParts);
    }

    [Fact]
    public void La_liste_des_operations_montre_une_sous_operation_comme_resultat_distinct()
    {
        var account = _db.NewAccount("Courant");
        var courses = _db.NewCategory("Courses");
        var legumes = _db.NewCategory("Légumes");
        DetailedExpense(account.Id, courses.Id, P("Légumes", legumes.Id, 1000));
        var page = _log.NewOperationsPage(_db);

        var parent = Assert.Single(page.VisibleRows);
        Assert.True(parent.HasDetailBadge);

        page.SelectedCategory = page.CategoryChoices.Single(c => c.Id == legumes.Id);

        var row = Assert.Single(page.VisibleRows);
        Assert.True(row.IsPart);
        Assert.Equal("Légumes", row.Description);
        Assert.Equal("↳ Courses du samedi", row.OriginText);
        Assert.Equal("−10,00 €", Plain(row.AmountText));
        Assert.StartsWith("Légumes ·", row.Detail);
        Assert.True(row.CanAct);
        Assert.False(row.CanDelete);
        Assert.Equal("0 opération sur 1 et 1 sous-opération", page.CountText);
    }

    [Fact]
    public async Task Modifier_depuis_une_sous_operation_ouvre_l_operation_parente()
    {
        var account = _db.NewAccount("Courant");
        var courses = _db.NewCategory("Courses");
        var legumes = _db.NewCategory("Légumes");
        var id = DetailedExpense(account.Id, courses.Id, P("Légumes", legumes.Id, 1000));
        var page = _log.NewOperationsPage(_db);
        page.SelectedCategory = page.CategoryChoices.Single(c => c.Id == legumes.Id);

        await page.VisibleRows[0].EditCommand.ExecuteAsync(null);

        var form = Assert.Single(_log.Forms);
        Assert.Equal("Courses du samedi", form.Description);
        Assert.Single(form.Parts);
        _ = id;
    }

    [Fact]
    public void Les_budgets_comptent_les_sous_operations_dans_leur_categorie()
    {
        var account = _db.NewAccount("Courant");
        var courses = _db.NewCategory("Courses");
        var legumes = _db.NewCategory("Légumes");
        DetailedExpense(account.Id, courses.Id, P("Légumes", legumes.Id, 1000));
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(legumes.Id, BudgetPeriodKind.Monthly, Money.FromCents(5000), Today);

        var page = new BudgetsViewModel(budgets, _db.Categories, _db.Operations, new FixedClock(Today), _ => Task.FromResult(false), _log.ShowMessage, _log.Confirm);

        Assert.Equal("10,00 €", Plain(page.Rows.Single(r => r.Name == "Légumes").SpentText));
        Assert.Equal("190,00 €", Plain(page.Rows.Single(r => r.Name == "Courses").SpentText));
    }

    [Fact]
    public void Le_tableau_de_bord_compte_les_sous_operations_dans_les_budgets()
    {
        var account = _db.NewAccount("Courant");
        var courses = _db.NewCategory("Courses");
        var legumes = _db.NewCategory("Légumes");
        DetailedExpense(account.Id, courses.Id, P("Légumes", legumes.Id, 1000));
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(legumes.Id, BudgetPeriodKind.Monthly, Money.FromCents(5000), Today);

        var home = new HomeViewModel(_db.Accounts, _db.Operations, _db.Categories, budgets, new FixedClock(Today), _log.OpenForm, _log.ShowMessage, _log.Confirm);
        home.Refresh();

        Assert.Equal("10,00 €", Plain(home.BudgetRows.Single().SpentText));
    }

    [Fact]
    public void La_page_economies_budgetaires_compare_et_suit_les_categories_sans_budget()
    {
        var account = _db.NewAccount("Courant");
        var courses = _db.NewCategory("Courses");
        var loisirs = _db.NewCategory("Loisirs");
        _db.SaveExpense(account.Id, 25000, courses.Id, new DateOnly(2026, 11, 2));
        _db.SaveExpense(account.Id, 4000, loisirs.Id, new DateOnly(2026, 11, 3));
        _db.SaveExpense(account.Id, 3000, courses.Id, new DateOnly(2026, 10, 3));
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), new DateOnly(2026, 10, 1));

        var page = new BudgetSavingsViewModel(_db.Operations, _db.Accounts, _db.Categories, budgets, new FixedClock(Today));

        Assert.Equal("Novembre 2026", page.PeriodText);
        var courseRow = page.Rows.Single(r => r.Name == "Courses");
        // Novembre n'est pas terminé (aujourd'hui : 4 novembre) : budget au prorata, 300,00 × 4/30 = 40,00, face à 250,00 dépensés.
        Assert.Equal(("−210,00 €", "Dépassé", true), (Plain(courseRow.DifferenceText), courseRow.StateText, courseRow.HasBudget));
        Assert.Equal("30,00 € (sur 1 période)", Plain(courseRow.AverageText));
        var loisirsRow = page.Rows.Single(r => r.Name == "Loisirs");
        Assert.Equal(("—", "Sans budget", false), (loisirsRow.DifferenceText, loisirsRow.StateText, loisirsRow.HasBudget));
        Assert.Equal("290,00 €", Plain(page.TotalText));
        Assert.Equal("−210,00 €", Plain(page.DifferenceText));
        Assert.Equal(6, page.Evolution.Count);

        page.PreviousPeriodCommand.Execute(null);
        Assert.Equal("Octobre 2026", page.PeriodText);
        Assert.Equal("+270,00 €", Plain(page.Rows.Single(r => r.Name == "Courses").DifferenceText));
    }

    [Fact]
    public void Economies_budgetaires_annee_personnalisee_et_compte()
    {
        var a = _db.NewAccount("A");
        var b = _db.NewAccount("B");
        var c = _db.NewCategory("Courses");
        _db.SaveExpense(a.Id, 1000, c.Id, new DateOnly(2026, 11, 2));
        _db.SaveExpense(b.Id, 500, c.Id, new DateOnly(2026, 3, 2));
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(c.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), new DateOnly(2026, 1, 1));
        var page = new BudgetSavingsViewModel(_db.Operations, _db.Accounts, _db.Categories, budgets, new FixedClock(Today));

        page.SelectedKind = page.KindChoices.Single(k => k.Kind == ReportPeriodKind.Year);
        Assert.Equal("Année 2026", page.PeriodText);
        Assert.Equal("15,00 €", Plain(page.TotalText));
        Assert.True(page.HasDifference); // douze budgets mensuels : 3 600,00 − 15,00
        Assert.Equal("+3 025,00 €", Plain(page.DifferenceText)); // budget jusqu'à aujourd'hui : 10 × 300,00 + 40,00
        Assert.Contains("budgets mensuels des mois couverts", page.ComparisonNote);

        page.SelectedAccount = page.AccountChoices.Single(x => x.Id == b.Id);
        Assert.Equal("5,00 €", Plain(page.TotalText));

        page.SelectedKind = page.KindChoices.Single(k => k.Kind == ReportPeriodKind.Custom);
        Assert.True(page.IsCustom);
        page.FromText = "01/03/2026";
        page.ToText = "31/03/2026";
        Assert.Equal("Du 01/03/2026 au 31/03/2026", page.PeriodText);
        Assert.Equal("5,00 €", Plain(page.TotalText));
        page.ToText = "01/01/2026";
        Assert.True(page.HasMessage);
        page.ToText = "abc";
        Assert.Contains("jj/mm/aaaa", page.Message);
    }

    [Fact]
    public void La_page_statistiques_donne_revenus_depenses_repartition_tendances_et_soldes()
    {
        var account = _db.NewAccount("Courant", 100000);
        var courses = _db.NewCategory("Courses");
        var loisirs = _db.NewCategory("Loisirs");
        var salaire = _db.NewCategory("Salaire", CategoryKind.Income);
        var other = _db.NewAccount("Autre");
        _db.SaveIncome(account.Id, 200000, salaire.Id, new DateOnly(2026, 11, 1));
        _db.SaveExpense(account.Id, 30000, courses.Id, new DateOnly(2026, 11, 2));
        _db.SaveExpense(account.Id, 10000, loisirs.Id, new DateOnly(2026, 11, 3));
        _db.SaveExpense(account.Id, 99999, loisirs.Id, new DateOnly(2026, 11, 30)); // prévue
        _db.SaveTransfer(account.Id, other.Id, 50000, new DateOnly(2026, 11, 3));

        var page = new StatisticsViewModel(_db.Operations, _db.Accounts, _db.Categories, new BudgetRepository(_db.Database), new FixedClock(Today));

        Assert.Equal(("2 000,00 €", "400,00 €", "+1 600,00 €"), (Plain(page.IncomeText), Plain(page.ExpenseText), Plain(page.NetText)));
        Assert.Equal(["Courses", "Loisirs"], page.Shares.Select(s => s.Name));
        Assert.Equal("75,0 %", Plain(page.Shares[0].PercentText));
        Assert.Equal(6, page.Months.Count);
        Assert.Equal("Novembre 2026", page.Months[^1].MonthText);
        Assert.Equal("2 600,00 €", Plain(page.Balances[^1].BalanceText));
        Assert.False(page.HasSavings);
        Assert.False(page.HasBudgetComparison);

        page.SelectedAccount = page.AccountChoices.Single(a => a.Id == other.Id);
        Assert.Equal("0,00 €", Plain(page.ExpenseText));
        Assert.Equal("500,00 €", Plain(page.Balances[^1].BalanceText));

        page.SelectedKind = page.KindChoices.Single(k => k.Kind == ReportPeriodKind.Year);
        Assert.Equal("Année 2026", page.PeriodText);
        Assert.Equal(11, page.Months.Count); // décembre n'est pas encore commencé
        Assert.Contains("par mois", page.BudgetNote);
    }

    [Fact]
    public void Les_statistiques_comparent_les_budgets_du_mois_et_montrent_l_epargne()
    {
        var account = _db.NewAccount("Courant", 100000);
        var c = _db.NewCategory("Courses");
        _db.SaveExpense(account.Id, 25000, c.Id, new DateOnly(2026, 11, 2));
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(c.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), new DateOnly(2026, 11, 1));
        var livret = _db.Accounts.CreateType("Livret", isSavings: true).Type!;
        var savings = _db.Accounts.CreateAccount(AccountsDatabase.Input("Livret A", 0), livret.Id, AccountsDatabase.CreatedOn).Account!;
        _db.SaveTransfer(account.Id, savings.Id, 10000, new DateOnly(2026, 11, 3));

        var page = new StatisticsViewModel(_db.Operations, _db.Accounts, _db.Categories, budgets, new FixedClock(Today));

        Assert.True(page.HasBudgetComparison);
        Assert.Equal(("300,00 €", "250,00 €", "+50,00 €"), (Plain(page.BudgetedText), Plain(page.SpentWithBudgetText), Plain(page.BudgetRemainingText)));
        Assert.True(page.HasSavings);
        Assert.Equal(("100,00 €", "0,00 €", "100,00 €"), (Plain(page.SavingsMonths[^1].IncomeText), Plain(page.SavingsMonths[^1].ExpenseText), Plain(page.SavingsMonths[^1].NetText)));
        Assert.Equal("Novembre 2026", page.Months[^1].MonthText);
    }
}
