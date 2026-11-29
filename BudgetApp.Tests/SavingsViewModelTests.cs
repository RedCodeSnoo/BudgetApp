using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Envelopes;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la page Épargne, les formulaires d'enveloppe et de mouvement, le choix d'enveloppe du formulaire d'opération, la case « épargne »
// des types et les sous-totaux de la page Comptes (phase 12). Aujourd'hui : 4 novembre 2026.
public class SavingsViewModelTests
{
    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private sealed class Harness : IDisposable
    {
        public OperationsDatabase Db { get; } = new();
        public DialogLog Log { get; } = new();
        public EnvelopeRepository Envelopes { get; }
        public Func<EnvelopeFormViewModel, Task<bool>>? OnEnvelopeForm { get; set; }
        public Func<EnvelopeMovementViewModel, Task<bool>>? OnMovement { get; set; }

        public Harness() => Envelopes = new EnvelopeRepository(Db.Database);

        public SavingsViewModel Page() => new(
            Db.Accounts, Db.Operations, Db.Categories, Envelopes, new FixedClock(Today),
            form => OnEnvelopeForm?.Invoke(form) ?? Task.FromResult(false),
            form => OnMovement?.Invoke(form) ?? Task.FromResult(false),
            Log.ShowMessage, Log.Confirm);

        public long SavingsAccount(string name, long cents)
        {
            var type = Db.Accounts.GetTypes().FirstOrDefault(t => t.IsSavings) ?? Db.Accounts.CreateType("Livret", isSavings: true).Type!;
            var result = Db.Accounts.CreateAccount(AccountsDatabase.Input(name, cents), type.Id, AccountsDatabase.CreatedOn);
            Assert.True(result.IsSaved);
            return result.Account!.Id;
        }

        public Envelope NewEnvelope(string name = "Vacances", long contribution = 0)
        {
            var envelope = Envelopes.Create(new EnvelopeInput(name, null, null, null, null), Today).Envelope!;
            if (contribution > 0)
                Envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Contribution, Money.FromCents(contribution), null, Today);
            return envelope;
        }

        public void Dispose() => Db.Dispose();
    }

    [Fact]
    public void Sans_type_d_epargne_la_page_l_explique()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant", 100000);

        var page = h.Page();

        Assert.False(page.HasSavingsType);
        Assert.False(page.HasEnvelopes);
        Assert.False(page.HasLoadError);
    }

    [Fact]
    public void Les_comptes_d_epargne_leur_total_l_evolution_et_les_mouvements_du_mois_sont_affiches()
    {
        using var h = new Harness();
        var courant = h.Db.NewAccount("Courant", 100000);
        var livret = h.SavingsAccount("Livret A", 500000);
        h.Db.SaveTransfer(courant.Id, livret, 20000, new DateOnly(2026, 11, 2));

        var page = h.Page();

        Assert.True(page.HasSavingsType);
        Assert.Equal("5 200,00 €", Plain(page.SavingsTotalText));
        var account = Assert.Single(page.SavingsAccounts);
        Assert.Equal("Livret A", account.Name);
        Assert.Equal(12, page.Evolution.Count);
        Assert.Equal("Novembre 2026", page.Evolution[^1].MonthText);
        Assert.Equal(100, page.Evolution[^1].Bar);
        Assert.Equal("Novembre 2026", page.MonthText);
        Assert.Equal("200,00 €", Plain(page.DepositsText));
        Assert.Equal("+200,00 €", Plain(page.NetText));

        page.PreviousMonthCommand.Execute(null);
        Assert.Equal("Octobre 2026", page.MonthText);
        Assert.Equal("0,00 €", Plain(page.DepositsText));
        Assert.False(page.IsCurrentMonth);
        page.CurrentMonthCommand.Execute(null);
        Assert.True(page.IsCurrentMonth);
    }

    [Fact]
    public void Les_enveloppes_montrent_disponible_deficit_reserve_et_couverture()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant", 50000);
        var vacances = h.NewEnvelope("Vacances", 10000);
        h.NewEnvelope("Voiture", 30000);
        h.Db.Operations.CreateOperation(Input(OperationType.Expense, "Billet", 13000, Today, account.Id), Today, new Infrastructure.Operations.EnvelopeChoice(vacances.Id));

        var page = h.Page();

        var row = page.Envelopes.Single(e => e.Name == "Vacances");
        Assert.True(row.HasDeficit);
        Assert.Equal("Déficit", row.AmountCaption);
        Assert.Equal("30,00 €", Plain(row.AmountText));
        Assert.False(row.CanWithdraw);
        Assert.Equal("300,00 €", Plain(page.ReservedText)); // seul le disponible de « Voiture » est réservé
        Assert.Equal("370,00 €", Plain(page.ActiveBalancesText));
        Assert.Equal("70,00 €", Plain(page.FreeFundsText));
        Assert.False(page.IsCoverageExceeded);
    }

    [Fact]
    public void Une_reservation_superieure_aux_soldes_affiche_un_avertissement()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant", 1000);
        h.NewEnvelope("Projet", 50000);

        Assert.True(h.Page().IsCoverageExceeded);
    }

    [Fact]
    public async Task Creer_une_enveloppe_avec_objectif_et_regle_de_categorie()
    {
        using var h = new Harness();
        var category = h.Db.NewCategory("Voyages");
        h.OnEnvelopeForm = async form =>
        {
            var saved = false;
            form.CloseRequested += r => saved = r;
            form.Name = "Vacances";
            form.TargetText = "1 000";
            form.TargetDateText = "01/07/2027";
            form.SelectedRule = form.RuleChoices.Single(c => c.Id == category.Id);
            await form.SaveCommand.ExecuteAsync(null);
            return saved;
        };
        var page = h.Page();

        await page.NewEnvelopeCommand.ExecuteAsync(null);

        var row = Assert.Single(page.Envelopes);
        Assert.Equal("Objectif 1 000,00 € · 0,0 % · pour le 01/07/2027", Plain(row.TargetText));
        Assert.Contains("Voyages", row.RuleText);
    }

    [Fact]
    public async Task Le_formulaire_d_enveloppe_signale_les_refus()
    {
        using var h = new Harness();
        h.NewEnvelope("Vacances");
        EnvelopeFormViewModel? seen = null;
        h.OnEnvelopeForm = async form =>
        {
            seen = form;
            form.Name = "vacances";
            form.TargetText = "abc";
            await form.SaveCommand.ExecuteAsync(null);
            form.TargetText = "0";
            form.TargetDateText = "demain";
            await form.SaveCommand.ExecuteAsync(null);
            form.TargetDateText = string.Empty;
            await form.SaveCommand.ExecuteAsync(null);
            return false;
        };

        await h.Page().NewEnvelopeCommand.ExecuteAsync(null);

        Assert.True(seen!.HasNameError || seen.HasTargetError);
        Assert.Single(h.Envelopes.GetData().Envelopes);
    }

    [Fact]
    public async Task Contribuer_puis_retirer_avec_retrait_plafonne()
    {
        using var h = new Harness();
        h.NewEnvelope("Vacances", 10000);
        var refusal = string.Empty;
        h.OnMovement = async form =>
        {
            var saved = false;
            form.CloseRequested += r => saved = r;
            form.AmountText = form.Kind == EnvelopeMovementKind.Withdrawal ? "150" : "25";
            await form.SaveCommand.ExecuteAsync(null);
            if (!saved && form.Kind == EnvelopeMovementKind.Withdrawal)
            {
                refusal = form.AmountError;
                form.AmountText = "50";
                await form.SaveCommand.ExecuteAsync(null);
            }

            return saved;
        };
        var page = h.Page();

        await page.Envelopes[0].ContributeCommand.ExecuteAsync(null);
        Assert.Equal("125,00 €", Plain(page.Envelopes[0].AmountText));

        await page.Envelopes[0].WithdrawCommand.ExecuteAsync(null);
        Assert.Equal("Vous ne pouvez pas libérer plus que l'argent mis de côté pour ce projet.", refusal);
        Assert.Equal("75,00 €", Plain(page.Envelopes[0].AmountText));
        Assert.Equal(3, page.Envelopes[0].History.Count);
    }

    [Fact]
    public async Task Supprimer_un_mouvement_et_une_enveloppe_demande_confirmation()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant", 50000);
        var envelope = h.NewEnvelope("Vacances", 10000);
        h.Db.Operations.CreateOperation(Input(OperationType.Expense, "Billet", 1000, Today, account.Id), Today, new Infrastructure.Operations.EnvelopeChoice(envelope.Id));
        var page = h.Page();
        var row = page.Envelopes[0];
        row.ToggleDetailsCommand.Execute(null);
        Assert.Equal("Masquer", row.DetailsButtonText);
        Assert.False(row.History.Single(i => i.Line.OperationId is not null).CanDelete);

        h.Log.ConfirmationAnswer = true;
        await row.History.Single(i => i.CanDelete).DeleteCommand.ExecuteAsync(null);
        Assert.True(page.Envelopes[0].HasDeficit);

        h.Log.ConfirmationAnswer = false;
        await page.Envelopes[0].DeleteCommand.ExecuteAsync(null);
        Assert.Single(page.Envelopes);

        h.Log.ConfirmationAnswer = true;
        await page.Envelopes[0].DeleteCommand.ExecuteAsync(null);
        Assert.Empty(page.Envelopes);
        Assert.Single(h.Db.Operations.GetOperations());
        Assert.Contains("restent dans vos comptes", h.Log.Confirmations[^1].Message);
    }

    [Fact]
    public async Task Le_formulaire_d_operation_propose_l_enveloppe_de_la_regle_et_l_enregistre()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant", 50000);
        var category = h.Db.NewCategory("Voyages");
        var envelope = h.Envelopes.Create(new EnvelopeInput("Vacances", null, null, null, category.Id), Today).Envelope!;
        var form = OperationFormViewModel.ForCreate(h.Db.Operations, h.Db.Accounts.GetAccounts(), h.Db.Categories.GetCategories(), () => Today, h.Log.ShowMessage, h.Log.Confirm);
        form.EnableEnvelopes(h.Envelopes.GetData().Envelopes);

        Assert.True(form.ShowEnvelope);
        Assert.Null(form.SelectedEnvelope!.Id);
        form.SelectedCategory = form.CategoryChoices.Single(c => c.Id == category.Id);
        Assert.Equal(envelope.Id, form.SelectedEnvelope!.Id);

        form.AmountText = "40";
        form.Description = "Hôtel";
        await form.SaveCommand.ExecuteAsync(null);

        var operation = h.Db.Operations.GetOperations().Single();
        Assert.Equal(envelope.Id, h.Db.Operations.GetEnvelopeOf(operation.Id));
        Assert.Equal(account.Id, operation.AccountId);
    }

    [Fact]
    public void Un_choix_manuel_n_est_pas_remplace_par_la_regle_et_un_revenu_n_a_pas_d_enveloppe()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant", 50000);
        var category = h.Db.NewCategory("Voyages");
        var other = h.Db.NewCategory("Courses");
        h.Envelopes.Create(new EnvelopeInput("Vacances", null, null, null, category.Id), Today);
        var form = OperationFormViewModel.ForCreate(h.Db.Operations, h.Db.Accounts.GetAccounts(), h.Db.Categories.GetCategories(), () => Today, h.Log.ShowMessage, h.Log.Confirm);
        form.EnableEnvelopes(h.Envelopes.GetData().Envelopes);

        form.SelectedCategory = form.CategoryChoices.Single(c => c.Id == category.Id);
        Assert.NotNull(form.SelectedEnvelope!.Id);
        form.SelectedEnvelope = form.EnvelopeChoices[0]; // l'utilisateur choisit « Aucune »
        form.SelectedCategory = form.CategoryChoices.Single(c => c.Id == other.Id);
        form.SelectedCategory = form.CategoryChoices.Single(c => c.Id == category.Id);
        Assert.Null(form.SelectedEnvelope!.Id);

        form.TypeOptions.Single(t => t.Type == OperationType.Income).SelectCommand.Execute(null);
        Assert.False(form.ShowEnvelope);
    }

    [Fact]
    public async Task Modifier_une_depense_affectee_garde_ou_retire_son_enveloppe()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant", 50000);
        var envelope = h.NewEnvelope("Vacances");
        var created = h.Db.Operations.CreateOperation(Input(OperationType.Expense, "Billet", 1000, Today, account.Id), Today, new Infrastructure.Operations.EnvelopeChoice(envelope.Id)).Operation!;
        var form = OperationFormViewModel.ForEdit(h.Db.Operations, h.Db.Accounts.GetAccounts(), h.Db.Categories.GetCategories(), created, () => Today, h.Log.ShowMessage, h.Log.Confirm);
        form.EnableEnvelopes(h.Envelopes.GetData().Envelopes);

        Assert.Equal(envelope.Id, form.SelectedEnvelope!.Id);
        form.SelectedEnvelope = form.EnvelopeChoices[0];
        await form.SaveCommand.ExecuteAsync(null);

        Assert.Null(h.Db.Operations.GetEnvelopeOf(created.Id));
    }

    [Fact]
    public void Sans_enveloppe_le_formulaire_d_operation_ne_propose_rien()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant");
        var form = OperationFormViewModel.ForCreate(h.Db.Operations, h.Db.Accounts.GetAccounts(), h.Db.Categories.GetCategories(), () => Today, h.Log.ShowMessage, h.Log.Confirm);

        form.EnableEnvelopes([]);

        Assert.False(form.ShowEnvelope);
    }

    [Fact]
    public async Task Le_formulaire_de_type_enregistre_la_case_epargne_et_la_page_comptes_affiche_les_sous_totaux()
    {
        using var h = new Harness();
        var type = h.Db.Accounts.CreateType("Livret").Type!;
        var form = TypeFormViewModel.ForRename(h.Db.Accounts, type, h.Log.ShowMessage);
        Assert.False(form.IsSavings);
        form.IsSavings = true;
        await form.SaveCommand.ExecuteAsync(null);
        Assert.True(h.Db.Accounts.GetTypes().Single().IsSavings);

        h.Db.Accounts.CreateAccount(AccountsDatabase.Input("Livret A", 30000), type.Id, AccountsDatabase.CreatedOn);
        h.Db.NewAccount("Courant", 10000);
        var accounts = new AccountsViewModel(
            h.Db.Accounts, h.Db.Operations, _ => Task.FromResult(false), _ => Task.FromResult(false), h.Log.ShowMessage, h.Log.Confirm,
            (t, m, c) => Task.FromResult(false), (t, m, n) => Task.FromResult(false), _ => Task.FromResult(false), h.Log.Confirm, new FixedClock(Today));

        Assert.True(accounts.HasSplit);
        Assert.Equal("Comptes courants : 100,00 € · Épargne : 300,00 €", Plain(accounts.SplitText));
        Assert.True(accounts.TypeRows.Single(t => t.Name == "Livret").IsSavings);
    }
}
