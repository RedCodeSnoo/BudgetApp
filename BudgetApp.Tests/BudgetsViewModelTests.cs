using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Budgets;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la page Budgets et son formulaire (phase 8) : périodes affichées, lignes et états, totaux, définition, modification avec confirmation,
// suppression, consultation seule des périodes passées, dépenses effectives seulement.
public class BudgetsViewModelTests
{
    private sealed class Harness : IDisposable
    {
        public OperationsDatabase Db { get; } = new();
        public DialogLog Log { get; } = new();
        public List<BudgetFormViewModel> Forms { get; } = [];
        public Func<BudgetFormViewModel, Task<bool>>? OnForm { get; set; }
        public BudgetRepository Budgets { get; }

        public Harness()
        {
            Budgets = new BudgetRepository(Db.Database);
        }

        public BudgetsViewModel Page() => new(Budgets, Db.Categories, Db.Operations, new FixedClock(Today), form =>
        {
            Forms.Add(form);
            return OnForm?.Invoke(form) ?? Task.FromResult(false);
        }, Log.ShowMessage, Log.Confirm);

        public void Dispose() => Db.Dispose();
    }

    private static Func<BudgetFormViewModel, Task<bool>> SaveWith(string amount) => async form =>
    {
        var closed = false;
        form.CloseRequested += result => closed = result;
        form.AmountText = amount;
        await form.SaveCommand.ExecuteAsync(null);
        return closed;
    };

    [Fact]
    public void La_page_s_ouvre_sur_le_mois_en_cours_avec_les_categories_de_depense()
    {
        using var h = new Harness();
        h.Db.NewCategory("Courses");
        h.Db.NewCategory("Salaire", CategoryKind.Income);

        var page = h.Page();

        Assert.Equal("Novembre 2026", page.PeriodText);
        Assert.True(page.IsMonthly);
        Assert.True(page.IsCurrentPeriod);
        var row = Assert.Single(page.Rows);
        Assert.Equal("Courses", row.Name);
        Assert.Equal("Aucun budget", row.BudgetText);
        Assert.Equal("Sans budget", row.StateText);
        Assert.True(row.CanEdit);
        Assert.False(row.CanRemove);
    }

    [Fact]
    public void L_onglet_hebdomadaire_affiche_la_semaine_du_lundi_au_dimanche()
    {
        using var h = new Harness();
        var page = h.Page();

        page.ShowWeeklyCommand.Execute(null);

        Assert.Equal("Semaine du 2 au 8 novembre 2026", page.PeriodText);
        Assert.True(page.IsWeekly);
    }

    [Fact]
    public async Task Definir_un_budget_depuis_la_page_le_cree_et_affiche_la_comparaison()
    {
        using var h = new Harness();
        var courses = h.Db.NewCategory("Courses");
        var account = h.Db.NewAccount("Courant");
        h.Db.SaveExpense(account.Id, 25000, courses.Id, Today);
        h.Db.SaveExpense(account.Id, 99900, courses.Id, Today.AddDays(3));
        h.OnForm = SaveWith("300,00");
        var page = h.Page();

        await page.Rows.Single().EditCommand.ExecuteAsync(null);

        var row = page.Rows.Single();
        Assert.Contains("300,00", row.BudgetText);
        Assert.Contains("250,00", row.SpentText);
        Assert.Contains("50,00", row.RemainingText);
        Assert.Equal("Respecté", row.StateText);
        Assert.True(row.IsRespected);
        Assert.Contains("83,3", row.PercentText);
        Assert.Contains("300,00", page.BudgetedText);
    }

    [Fact]
    public async Task Un_depassement_est_ecrit_et_le_reste_est_negatif()
    {
        using var h = new Harness();
        var restos = h.Db.NewCategory("Restaurants");
        var account = h.Db.NewAccount("Courant");
        h.Budgets.SetBudget(restos.Id, BudgetPeriodKind.Monthly, Money.FromCents(10000), Today);
        h.Db.SaveExpense(account.Id, 13000, restos.Id, Today);

        var row = h.Page().Rows.Single();

        Assert.Equal("Dépassé", row.StateText);
        Assert.True(row.IsExceeded);
        Assert.Contains("−30,00", row.RemainingText);
        Assert.Equal(100, row.Progress);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Modifier_un_budget_avec_des_depenses_demande_confirmation_et_annuler_ne_change_rien()
    {
        using var h = new Harness();
        var courses = h.Db.NewCategory("Courses");
        var account = h.Db.NewAccount("Courant");
        h.Budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), Today);
        h.Db.SaveExpense(account.Id, 18000, courses.Id, Today);
        h.Log.ConfirmationAnswer = false;
        h.OnForm = SaveWith("350,00");
        var page = h.Page();

        await page.Rows.Single().EditCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(h.Log.Confirmations);
        Assert.Contains("120,00", confirmation.Message.Replace(' ', ' '));
        Assert.Contains("170,00", confirmation.Message.Replace(' ', ' '));
        Assert.Equal(Money.FromCents(30000), h.Budgets.GetBudgets().Single().Versions.Single().Amount);
    }

    [Fact]
    public async Task Modifier_un_budget_confirme_applique_le_nouveau_montant_a_la_periode_en_cours()
    {
        using var h = new Harness();
        var courses = h.Db.NewCategory("Courses");
        var account = h.Db.NewAccount("Courant");
        h.Budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), new DateOnly(2026, 10, 1));
        h.Db.SaveExpense(account.Id, 18000, courses.Id, Today);
        h.Log.ConfirmationAnswer = true;
        h.OnForm = SaveWith("350,00");
        var page = h.Page();

        await page.Rows.Single().EditCommand.ExecuteAsync(null);

        Assert.Contains("170,00", page.Rows.Single().RemainingText);
        // Octobre garde son budget de 300 €.
        page.PreviousPeriodCommand.Execute(null);
        Assert.Contains("300,00", page.Rows.Single().BudgetText);
    }

    [Fact]
    public async Task Sans_depense_la_modification_ne_demande_pas_de_confirmation()
    {
        using var h = new Harness();
        var courses = h.Db.NewCategory("Courses");
        h.Budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), Today);
        h.OnForm = SaveWith("350,00");

        await h.Page().Rows.Single().EditCommand.ExecuteAsync(null);

        Assert.Empty(h.Log.Confirmations);
        Assert.Equal(Money.FromCents(35000), h.Budgets.GetBudgets().Single().Versions.Single().Amount);
    }

    [Theory]
    [InlineData("-5,00", "positif ou nul")]
    [InlineData("abc", "pas valide")]
    public async Task Un_montant_invalide_est_refuse_sous_le_champ(string amount, string expected)
    {
        using var h = new Harness();
        h.Db.NewCategory("Courses");
        h.OnForm = SaveWith(amount);

        await h.Page().Rows.Single().EditCommand.ExecuteAsync(null);

        Assert.Contains(expected, h.Forms.Single().AmountError);
        Assert.Empty(h.Budgets.GetBudgets());
    }

    [Fact]
    public void Le_formulaire_montre_l_effet_avant_l_enregistrement()
    {
        using var h = new Harness();
        var courses = h.Db.NewCategory("Courses");
        var form = new BudgetFormViewModel(h.Budgets, courses, BudgetPeriodKind.Monthly, Money.FromCents(30000), Money.FromCents(18000),
            () => Today, h.Log.ShowMessage, h.Log.Confirm);

        form.AmountText = "350,00";

        Assert.True(form.HasEffect);
        Assert.Contains("120,00", form.EffectText.Replace(' ', ' '));
        Assert.Contains("170,00", form.EffectText.Replace(' ', ' '));
    }

    [Fact]
    public async Task Supprimer_un_budget_demande_confirmation_puis_le_retire_de_la_periode_en_cours()
    {
        using var h = new Harness();
        var courses = h.Db.NewCategory("Courses");
        h.Budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), new DateOnly(2026, 10, 1));
        h.Log.ConfirmationAnswer = true;
        var page = h.Page();

        await page.Rows.Single().RemoveCommand.ExecuteAsync(null);

        Assert.Single(h.Log.Confirmations);
        Assert.Equal("Aucun budget", page.Rows.Single().BudgetText);
        page.PreviousPeriodCommand.Execute(null);
        Assert.Contains("300,00", page.Rows.Single().BudgetText);
    }

    [Fact]
    public async Task Annuler_la_suppression_ne_change_rien()
    {
        using var h = new Harness();
        var courses = h.Db.NewCategory("Courses");
        h.Budgets.SetBudget(courses.Id, BudgetPeriodKind.Monthly, Money.FromCents(30000), Today);
        h.Log.ConfirmationAnswer = false;

        await h.Page().Rows.Single().RemoveCommand.ExecuteAsync(null);

        Assert.Single(h.Budgets.GetBudgets());
    }

    [Fact]
    public void Une_periode_passee_se_consulte_seulement_et_une_periode_future_se_modifie()
    {
        using var h = new Harness();
        h.Db.NewCategory("Courses");
        var page = h.Page();

        page.PreviousPeriodCommand.Execute(null);
        Assert.Equal("Octobre 2026", page.PeriodText);
        Assert.False(page.IsCurrentPeriod);
        Assert.False(page.Rows.Single().CanEdit);

        page.NextPeriodCommand.Execute(null);
        page.NextPeriodCommand.Execute(null);
        Assert.Equal("Décembre 2026", page.PeriodText);
        Assert.True(page.Rows.Single().CanEdit);

        page.CurrentPeriodCommand.Execute(null);
        Assert.Equal("Novembre 2026", page.PeriodText);
    }

    [Fact]
    public void Une_panne_de_lecture_est_annoncee_sur_la_page()
    {
        using var h = new Harness();
        var page = h.Page();
        using (var connection = h.Db.Database.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE budget_versions;";
            command.ExecuteNonQuery();
        }

        page.Refresh();

        Assert.True(page.HasLoadError);
        Assert.Empty(page.Rows);
    }
}
