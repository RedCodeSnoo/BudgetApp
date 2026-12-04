using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using BudgetApp.Core.Reports;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Envelopes;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Écrans ajoutés le 2026-11-25 : import de relevé, rapprochement, objectifs d'épargne, calendrier et abonnements, report de budget, graphique des
// économies budgétaires, flux de l'argent. Testés par leurs ViewModels, sans fenêtre, sur base temporaire. Aujourd'hui : 4 novembre 2026.
public sealed class BankFeaturesViewModelTests : IDisposable
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ').Replace('−', '-');

    private readonly OperationsDatabase _db = new();
    private readonly DialogLog _log = new();

    public void Dispose() => _db.Dispose();

    private Category NewCategory(string name, CategoryKind kind = CategoryKind.Expense, string? color = null) =>
        _db.Categories.CreateCategory(new CategoryInput(name, kind, color, null)).Category!;

    private StatementImportViewModel Import(string text) => new(
        new StatementImportRepository(_db.Database), _db.Accounts.GetAccounts(), _db.Operations.GetOperations(), _db.Categories.GetCategories(),
        "releve.csv", text, () => Today, _log.ShowMessage);

    [Fact]
    public void Une_mauvaise_colonne_de_montant_donne_un_message_court_et_montant_ou_debit_credit_s_excluent()
    {
        // Correction du 2026-11-29 : choisir le libellé comme colonne du montant affichait un énorme texte qui recouvrait la fenêtre.
        _db.NewAccount("Courant", 100000);
        var import = Import("Date;Libellé;Débit;Crédit\n24/11/2026;\"Cotisation carte\nFourniture d'une carte de débit\";3,00;\n09/11/2026;Virement reçu;;216,30\n");
        Assert.Equal(2, import.Lines.Count);
        Assert.Equal(-1, import.AmountColumn!.Index);

        import.AmountColumn = import.ColumnChoices.Single(c => c.Index == 1); // le libellé, par erreur

        Assert.Equal((-1, -1), (import.DebitColumn!.Index, import.CreditColumn!.Index)); // montant choisi : débit et crédit retirés
        Assert.Empty(import.Lines);
        Assert.StartsWith("Aucune ligne n'a pu être lue avec ces colonnes.", import.ProblemText);
        Assert.Contains("« Cotisation carte Fourniture d'une carte… »", import.ProblemText); // sur une ligne, raccourci
        Assert.False(import.HasErrors);

        import.DebitColumn = import.ColumnChoices.Single(c => c.Index == 2);
        import.CreditColumn = import.ColumnChoices.Single(c => c.Index == 3);
        Assert.Equal(-1, import.AmountColumn!.Index); // débit choisi : montant retiré
        Assert.Equal(2, import.Lines.Count);
        Assert.False(import.HasProblem);
    }

    [Fact]
    public void L_import_montre_les_doublons_propose_les_categories_et_enregistre_les_lignes_cochees()
    {
        var account = _db.NewAccount("Courant", 100000);
        var food = NewCategory("Courses");
        var salary = NewCategory("Salaire", CategoryKind.Income);
        _db.SaveExpense(account.Id, 4530, food.Id, D(2026, 11, 3), "CB CARREFOUR 02/11");
        _db.Save(Input(OperationType.Income, "VIR SALAIRE OCTOBRE", 200000, D(2026, 10, 1), account.Id, null, salary.Id));

        var import = Import("Date;Libellé;Montant\n03/11/2026;CB CARREFOUR 02/11;-45,30\n04/11/2026;CB CARREFOUR 03/11;-12,00\n04/11/2026;VIR SALAIRE NOVEMBRE;2100,00\n05/11/2026;Rien;0\n");

        Assert.Equal(4, import.Lines.Count);
        Assert.Equal([false, true, true, false], import.Lines.Select(l => l.IsSelected));
        Assert.True(import.Lines[0].IsDuplicate);
        Assert.False(import.Lines[3].CanImport);
        Assert.Equal([food.Id, food.Id, salary.Id], import.Lines.Take(3).Select(l => l.SelectedCategory.Id!.Value));
        Assert.True(import.CanImport);
        Assert.StartsWith("2 ligne(s) sur 4 à importer : 1 dépense(s) pour 12,00 €, 1 revenu(s) pour 2 100,00 €.", Plain(import.SummaryText));

        import.ImportCommand.Execute(null);

        var operations = _db.Operations.GetOperations();
        Assert.Equal(4, operations.Count);
        Assert.Equal("Relevé importé", _log.Messages.Single().Title);
        var imported = operations.Where(o => o.Description is "CB CARREFOUR 03/11" or "VIR SALAIRE NOVEMBRE").ToList();
        Assert.Equal(2, imported.Count);
        Assert.Equal(imported.Select(o => o.Id).Order(), new ReconciliationRepository(_db.Database).GetCheckedIds(account.Id).Order());
    }

    [Fact]
    public void Un_csv_sans_en_tete_reconnu_attend_les_colonnes_avant_l_apercu()
    {
        _db.NewAccount("Courant");
        var import = Import("01/11/2026|Pain|-1,20\n02/11/2026|Loyer|-650,00\n");

        Assert.True(import.NeedsMapping);
        Assert.False(import.CanImport);
        Assert.Empty(import.Lines);
        Assert.Equal(4, import.ColumnChoices.Count); // « (aucune) » et trois colonnes

        import.DateColumn = import.ColumnChoices[1];
        import.DescriptionColumn = import.ColumnChoices[2];
        import.AmountColumn = import.ColumnChoices[3];

        Assert.Equal(["Pain", "Loyer"], import.Lines.Select(l => l.Description));
        Assert.True(import.CanImport);
        Assert.Contains("ex. : 01/11/2026", import.ColumnChoices[1].Label);
    }

    [Fact]
    public void Le_rapprochement_suit_l_ecart_et_ne_valide_qu_a_zero()
    {
        var account = _db.NewAccount("Courant", 10000);
        _db.SaveExpense(account.Id, 2500, date: D(2026, 11, 2), description: "Pain");
        _db.SaveExpense(account.Id, 999, date: D(2026, 11, 20), description: "Futur");
        var repository = new ReconciliationRepository(_db.Database);
        var page = new ReconciliationViewModel(repository, _db.Operations, _db.Accounts.GetAccounts().Single(), () => Today, _log.ShowMessage);

        page.StatementBalanceText = "75,00";

        Assert.Equal(["Pain"], page.Rows.Select(r => r.Description)); // l'opération prévue après la date du relevé n'est pas proposée
        Assert.Equal(("100,00 €", "-25,00 €"), (Plain(page.ClearedBalanceText), Plain(page.GapText)));
        Assert.False(page.CanValidate);

        page.Rows.Single().IsChecked = true;

        Assert.True(page.IsBalanced);
        Assert.True(page.CanValidate);
        Assert.Equal(["Pain"], page.Rows.Select(r => r.Description));
        page.ValidateCommand.Execute(null);
        Assert.Equal("Compte rapproché", _log.Messages.Single().Title);
        Assert.NotNull(repository.GetLast(account.Id));

        page.HideChecked = true;
        Assert.Empty(page.Rows);
    }

    [Fact]
    public void Les_abonnements_restent_sur_la_page_des_operations_recurrentes()
    {
        var account = _db.NewAccount("Courant", 100000);
        var series = new SeriesRepository(_db.Database);
        series.Create(new SeriesInput(OperationType.Expense, "Musique", Money.FromCents(1099), account.Id, null, null, null, D(2026, 1, 3), null, Recurrence.Monthly), Today);
        series.Create(new SeriesInput(OperationType.Expense, "Assurance", Money.FromCents(24000), account.Id, null, null, null, D(2026, 3, 15), null, Recurrence.Yearly), Today);
        series.Create(new SeriesInput(OperationType.Income, "Salaire", Money.FromCents(200000), account.Id, null, null, null, D(2026, 1, 28), null, Recurrence.Monthly), Today);
        var page = new RecurringViewModel(series, _db.Accounts, _db.Categories, _db.Operations, new FixedClock(Today), _ => Task.FromResult(false), _log.ShowMessage, _log.Confirm);

        Assert.Equal(["Assurance", "Musique"], page.Subscriptions.Select(s => s.Name));
        Assert.Equal(("30,99 €", "371,88 €"), (Plain(page.SubscriptionsPerMonthText), Plain(page.SubscriptionsPerYearText)));
    }

    [Fact]
    public void Le_calendrier_montre_chaque_jour_par_compte_et_ouvre_le_detail_par_dessus_l_application()
    {
        var courant = _db.NewAccount("Courant", 100000);
        var livret = _db.NewAccount("Livret", 0);
        var series = new SeriesRepository(_db.Database);
        series.Create(new SeriesInput(OperationType.Expense, "Musique", Money.FromCents(1099), courant.Id, null, null, null, D(2026, 1, 3), null, Recurrence.Monthly), Today);
        series.Create(new SeriesInput(OperationType.Income, "Salaire", Money.FromCents(200000), courant.Id, null, null, null, D(2026, 1, 28), null, Recurrence.Monthly), Today);
        _db.SaveTransfer(courant.Id, livret.Id, 20000, D(2026, 11, 3));
        var page = new CalendarViewModel(_db.Accounts, _db.Operations, series, _db.Categories, new FixedClock(Today));
        ViewModelBase? overlay = null;
        var closed = 0;
        page.ShowOverlay = vm => overlay = vm;
        page.CloseOverlay = () => closed++;
        page.Refresh();

        Assert.Equal("Novembre 2026", page.MonthText);
        Assert.Equal(42, page.Days.Count); // du lundi 26 octobre au dimanche 6 décembre
        Assert.Equal(["Tous les comptes", "Courant", "Livret"], page.AccountChoices.Select(c => c.Label));

        // Tous les comptes : le virement entre Courant et Livret ne change pas le total.
        var third = page.Days.Single(d => d.InMonth && d.DayText == "3");
        Assert.Equal(("-10,99 €", "200,00 €", "20 879,11 €"), (Plain(third.ExpenseText), Plain(third.TransferText), Plain(third.BalanceText)));
        Assert.False(third.HasIncome);

        page.SelectedAccount = page.AccountChoices.Single(c => c.Label == "Courant");
        third = page.Days.Single(d => d.InMonth && d.DayText == "3");
        Assert.Equal(("-200,00 €", "20 679,11 €"), (Plain(third.TransferText), Plain(third.BalanceText)));
        var salaryDay = page.Days.Single(d => d.InMonth && d.DayText == "28");
        Assert.True(salaryDay.IsFuture);
        Assert.Equal(("+2 000,00 €", "22 679,11 €"), (Plain(salaryDay.IncomeText), Plain(salaryDay.BalanceText)));
        Assert.Equal("Solde prévu le 30/11/2026", page.EndBalanceLabel);

        third.OpenCommand.Execute(null);
        var detail = Assert.IsType<DayDetailViewModel>(overlay);
        Assert.Equal(("Mardi", "3 novembre 2026"), (detail.DayName, detail.Title));
        Assert.Equal(["Virement", "Dépense"], detail.Entries.Select(e => e.KindText));
        Assert.Equal(("-200,00 €", "Courant → Livret"), (Plain(detail.Entries[0].AmountText), detail.Entries[0].DetailText));
        Assert.Equal("20 679,11 €", Plain(detail.BalanceText));
        detail.CloseCommand.Execute(null);
        Assert.Equal(1, closed);

        page.NextMonthCommand.Execute(null);
        Assert.Equal("Décembre 2026", page.MonthText);
        Assert.False(page.IsCurrentMonth);
        Assert.True(page.Days.Single(d => d.InMonth && d.DayText == "3").Day.Operations.Single().IsUpcomingOccurrence);
    }

    [Fact]
    public void La_fenetre_par_dessus_l_application_se_ferme_par_la_commande_et_au_changement_de_page()
    {
        var main = new MainViewModel(new BudgetApp.Infrastructure.Settings.AppSettings(), () => { }, null, null, null);
        var content = new DashboardViewModel();

        main.ShowOverlay(content);
        Assert.True(main.HasOverlay);
        main.CloseOverlayCommand.Execute(null);
        Assert.False(main.HasOverlay);

        main.ShowOverlay(content);
        main.Items[^1].SelectCommand.Execute(null);
        Assert.Null(main.Overlay);
    }

    [Fact]
    public void Le_formulaire_de_budget_active_le_report_et_la_periode_suivante_le_montre()
    {
        var account = _db.NewAccount("Courant", 100000);
        var food = NewCategory("Courses");
        var budgets = new BudgetRepository(_db.Database);
        _db.SaveExpense(account.Id, 22000, food.Id, D(2026, 11, 2));
        BudgetFormViewModel? form = null;
        var page = new BudgetsViewModel(budgets, _db.Categories, _db.Operations, new FixedClock(Today), async f =>
        {
            form = f;
            var closed = false;
            f.CloseRequested += result => closed = result;
            f.AmountText = "300,00";
            f.Rollover = true;
            await f.SaveCommand.ExecuteAsync(null);
            return closed;
        }, _log.ShowMessage, _log.Confirm);

        page.Rows.Single().EditCommand.Execute(null);

        Assert.Equal("Reporter le reste (ou le dépassement) sur le mois suivant", form!.RolloverText);
        Assert.Equal(D(2026, 11, 1), budgets.GetBudgets().Single().RolloverFrom);
        Assert.False(page.Rows.Single().HasCarry);
        page.NextPeriodCommand.Execute(null);
        var december = page.Rows.Single();
        Assert.Equal(("300,00 €", "300,00 € + report 80,00 € = 380,00 € disponibles"), (Plain(december.BudgetText), Plain(december.CarryText)));
    }

    [Fact]
    public void Un_budget_depasse_a_cause_du_report_le_dit_sur_la_page_budgets_et_sur_les_economies()
    {
        // Correction du 2026-11-29 : la page Budgets disait « dépassé » et la page Économies « économisé » pour la même catégorie, sans explication.
        var account = _db.NewAccount("Courant", 100000);
        var food = NewCategory("Restaurants");
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(food.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), D(2026, 9, 1));
        budgets.SetRollover(food.Id, BudgetPeriodKind.Monthly, true, D(2026, 10, 15));
        _db.SaveExpense(account.Id, 38000, food.Id, D(2026, 10, 10)); // octobre dépassé de 80,00 € : report de −80,00 € sur novembre
        _db.SaveExpense(account.Id, 25000, food.Id, D(2026, 11, 2));

        var row = new BudgetsViewModel(budgets, _db.Categories, _db.Operations, new FixedClock(Today), _ => Task.FromResult(false), _log.ShowMessage, _log.Confirm)
            .Rows.Single();
        Assert.Equal(("300,00 €", "Dépassé de 30,00 €", "Dépassé de 30,00 €"), (Plain(row.BudgetText), Plain(row.BalanceText), Plain(row.HomeCaption)));
        Assert.Equal("300,00 € - report 80,00 € = 220,00 € disponibles", Plain(row.CarryText));

        var savings = new BudgetSavingsViewModel(_db.Operations, _db.Accounts, _db.Categories, budgets, new FixedClock(Today));
        var item = savings.CategorySavings.Single();
        Assert.Equal("Avec le report des mois précédents (-80,00 €), page Budgets : dépassé de 30,00 €.", Plain(item.CarryNote));
    }

    [Fact]
    public void Les_economies_budgetaires_empilent_les_categories_avec_budget_et_moyenne()
    {
        var account = _db.NewAccount("Courant", 100000);
        var food = NewCategory("Courses", color: "green");
        var fun = NewCategory("Loisirs", color: "red");
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(food.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), D(2026, 1, 1));
        _db.SaveExpense(account.Id, 20000, food.Id, D(2026, 10, 2));
        _db.SaveExpense(account.Id, 5000, fun.Id, D(2026, 10, 3));
        _db.SaveExpense(account.Id, 10000, food.Id, D(2026, 11, 2));
        var page = new BudgetSavingsViewModel(_db.Operations, _db.Accounts, _db.Categories, budgets, new FixedClock(Today));

        Assert.Equal(6, page.EvolutionLabels.Count);
        Assert.Equal([("Courses", "green"), ("Loisirs", "red")], page.EvolutionSeries.Select(s => (s.Name, s.ColorKey)));
        Assert.Equal("100,00 €", Plain(page.EvolutionSeries[0].ValueTexts[5]));
        Assert.Equal("250,00 €", Plain(page.EvolutionTotals[4]));
        Assert.Equal(2, page.EvolutionOverlays.Count);
        Assert.Equal("Budget disponible", page.EvolutionOverlays[0].Name);
        Assert.True(page.EvolutionOverlays[1].Dashed);
        Assert.Contains("moyenne des 6 périodes", page.EvolutionSummary);
    }

    [Fact]
    public void Les_economies_budgetaires_suivent_la_periode_choisie_et_une_categorie()
    {
        var account = _db.NewAccount("Courant", 100000);
        var food = NewCategory("Courses", color: "green");
        var fun = NewCategory("Loisirs", color: "red");
        var budgets = new BudgetRepository(_db.Database);
        budgets.SetBudget(food.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), D(2026, 1, 1));
        budgets.SetBudget(fun.Id, BudgetPeriodKind.Monthly, Money.FromCents(10000), D(2026, 1, 1));
        _db.SaveExpense(account.Id, 35000, food.Id, D(2026, 10, 2)); // octobre : Courses dépasse de 50,00
        _db.SaveExpense(account.Id, 20000, food.Id, D(2026, 11, 2));
        _db.SaveExpense(account.Id, 2000, fun.Id, D(2026, 11, 3));
        var page = new BudgetSavingsViewModel(_db.Operations, _db.Accounts, _db.Categories, budgets, new FixedClock(Today));

        // Année 2026, arrêtée à aujourd'hui (4 novembre) : janvier à octobre complets, puis 4 jours de novembre au prorata.
        page.SelectedKind = page.KindChoices.Single(k => k.Kind == BudgetApp.Core.Reports.ReportPeriodKind.Year);
        Assert.True(page.HasHistory);
        Assert.Equal("Vos économies : Année 2026", page.SavingsTitle);
        Assert.Equal(11, page.SavingsLabels.Count);
        Assert.Equal("Économisé sur la période (jusqu'à aujourd'hui)", page.TotalSavedLabel);
        // Budget : 10 × 400,00 + (40,00 + 13,33) = 4 053,33 ; dépensé 570,00.
        Assert.Equal(("+3 483,33 €", "570,00 € sur 4 053,33 €"), (Plain(page.TotalSavedText), Plain(page.SpentOnBudgetText)));
        Assert.Equal(("Mois dans le budget", "10 sur 11"), (page.RespectedLabel, page.RespectedText));
        Assert.Equal(["Courses", "Loisirs"], page.CategorySavings.Select(c => c.Name));
        // Le classement et le détail de la période donnent le même chiffre pour une même catégorie (même budget, même période).
        foreach (var item in page.CategorySavings)
            Assert.Equal(item.SavedText, page.Rows.Single(r => r.Name == item.Name).DifferenceText);
        Assert.Equal(("+993,33 €", "dans le budget 10 mois sur 11, dépassé 1"), (Plain(page.CategorySavings[1].SavedText), page.CategorySavings[1].RespectedText));

        page.CategorySavings.Single(c => c.Name == "Courses").SelectCommand.Execute(null);
        Assert.Equal(food.Id, page.SelectedCategory!.Id);
        Assert.Equal("Évolution des dépenses : Courses", page.EvolutionTitle);
        Assert.Equal("+2 490,00 €", Plain(page.TotalSavedText));
        Assert.True(page.CategorySavings.Single(c => c.Name == "Courses").IsSelected);
        page.CategorySavings.Single(c => c.Name == "Courses").SelectCommand.Execute(null);
        Assert.Null(page.SelectedCategory!.Id);

        // Mois en cours : une barre par semaine (le 1er novembre seul, puis du 2 au 4).
        page.SelectedKind = page.KindChoices.Single(k => k.Kind == BudgetApp.Core.Reports.ReportPeriodKind.Month);
        Assert.Equal(("Semaines dans le budget", "En moyenne par semaine"), (page.RespectedLabel, page.AverageLabel));
        Assert.Equal(["01/11", "02/11"], page.SavingsLabels);

        page.SelectedAccount = page.AccountChoices.Single(c => c.Id == account.Id);
        Assert.False(page.HasHistory);
        Assert.Contains("Tous les comptes", page.HistoryNote);
    }

    [Fact]
    public void Les_statistiques_montrent_le_flux_de_l_argent()
    {
        var account = _db.NewAccount("Courant", 100000);
        var salary = NewCategory("Salaire", CategoryKind.Income, "blue");
        var food = NewCategory("Courses", color: "green");
        _db.Save(Input(OperationType.Income, "Salaire", 200000, D(2026, 11, 1), account.Id, null, salary.Id));
        _db.SaveExpense(account.Id, 50000, food.Id, D(2026, 11, 2));
        var page = new StatisticsViewModel(_db.Operations, _db.Accounts, _db.Categories, new BudgetRepository(_db.Database), new FixedClock(Today));

        Assert.True(page.HasFlow);
        // Quatre colonnes : sources, budget, catégories, opérations.
        Assert.Equal(
            [(0, "Salaire", "2 000,00 €"), (1, "Budget", "2 000,00 €"), (2, "Courses", "500,00 €"), (3, "Dépense", "500,00 €"), (2, "Non dépensé", "1 500,00 €")],
            page.FlowNodes.Select(n => (n.Column, n.Label, Plain(n.ValueText))));
        Assert.Equal("100,0 % du total", Plain(page.FlowNodes[0].Detail!));
        Assert.Equal(["green", "green"], page.FlowNodes.Where(n => n.Label is "Courses" or "Dépense").Select(n => n.ColorKey));
        Assert.Equal(4, page.FlowLinks.Count);
    }
}
