using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les ajustements dans le formulaire et la page (7.7) : solde constaté saisi, effet affiché avant l'enregistrement, confirmation d'un solde
// négatif (création et modification), date jamais future, écart nul refusé, montant conservé à la modification, suppression confirmée.
public class OperationFormAdjustmentTests
{
    private static OperationFormViewModel Create(OperationsDatabase db, DialogLog log) =>
        OperationFormViewModel.ForCreate(db.Operations, db.Accounts.GetAccounts(), db.Categories.GetCategories(), () => Today, log.ShowMessage, log.Confirm);

    private static OperationFormViewModel Edit(OperationsDatabase db, DialogLog log, Operation operation) =>
        OperationFormViewModel.ForEdit(db.Operations, db.Accounts.GetAccounts(), db.Categories.GetCategories(), operation, () => Today, log.ShowMessage, log.Confirm);

    private static async Task<bool?> SaveAsync(OperationFormViewModel form)
    {
        bool? closed = null;
        form.CloseRequested += result => closed = result;
        await form.SaveCommand.ExecuteAsync(null);
        return closed;
    }

    private static OperationFormViewModel AdjustmentForm(OperationsDatabase db, DialogLog log, string observed)
    {
        var form = Create(db, log);
        form.TypeOptions.Single(option => option.Type == OperationType.Adjustment).SelectCommand.Execute(null);
        form.AmountText = observed;
        return form;
    }

    private static Money RealBalance(OperationsDatabase db, long accountId)
    {
        var account = db.Accounts.GetAccount(accountId)!;
        return BalanceCalculator.RealBalance(account.InitialBalance, accountId, db.Operations.GetOperations(), Today);
    }

    [Fact]
    public void Choisir_ajustement_change_les_champs_et_precharge_la_description()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Assert.Equal("Montant", form.AmountLabel);

        form.TypeOptions.Single(option => option.Type == OperationType.Adjustment).SelectCommand.Execute(null);

        Assert.True(form.IsAdjustment);
        Assert.False(form.ShowCategory);
        Assert.False(form.ShowDestination);
        Assert.Equal("Solde constaté", form.AmountLabel);
        Assert.Equal("Ajustement de solde", form.Description);
    }

    [Fact]
    public void La_description_prechargee_est_retiree_si_on_change_d_avis_sans_l_avoir_modifiee()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = AdjustmentForm(db, new DialogLog(), "10");

        form.TypeOptions.Single(option => option.Type == OperationType.Expense).SelectCommand.Execute(null);

        Assert.Equal(string.Empty, form.Description);
        Assert.Equal("Montant", form.AmountLabel);
    }

    [Fact]
    public void Une_description_modifiee_est_conservee_si_on_change_de_type()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = AdjustmentForm(db, new DialogLog(), "10");
        form.Description = "Ma description";

        form.TypeOptions.Single(option => option.Type == OperationType.Expense).SelectCommand.Execute(null);

        Assert.Equal("Ma description", form.Description);
    }

    [Fact]
    public void Choisir_ajustement_retire_la_categorie_choisie_avec_un_message()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var courses = db.NewCategory("Courses");
        var form = Create(db, new DialogLog());
        form.SelectedCategory = form.CategoryChoices.Single(choice => choice.Id == courses.Id);

        form.TypeOptions.Single(option => option.Type == OperationType.Adjustment).SelectCommand.Execute(null);

        Assert.Null(form.SelectedCategory!.Id);
        Assert.Contains("ajustement", form.CategoryNotice);
    }

    [Fact]
    public void L_effet_de_l_ajustement_s_affiche_avant_l_enregistrement_sans_rien_ecrire()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var form = AdjustmentForm(db, new DialogLog(), "1 150,00");

        Assert.True(form.HasAdjustmentSummary);
        Assert.Contains("1 200,00", form.AdjustmentSummary.Replace(' ', ' '));
        Assert.Contains("1 150,00", form.AdjustmentSummary.Replace(' ', ' '));
        Assert.Contains("−50,00", form.AdjustmentSummary);
        Assert.Contains("Écart enregistré", form.AdjustmentSummary);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void L_effet_est_vide_hors_ajustement_et_quand_la_saisie_est_illisible()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var form = Create(db, new DialogLog());
        Assert.False(form.HasAdjustmentSummary);

        form.TypeOptions.Single(option => option.Type == OperationType.Adjustment).SelectCommand.Execute(null);
        form.AmountText = "abc";
        Assert.False(form.HasAdjustmentSummary);

        form.AmountText = "1 000,00";
        form.DateText = "pas une date";
        Assert.False(form.HasAdjustmentSummary);
    }

    [Fact]
    public async Task Un_ajustement_est_enregistre_avec_l_ecart_calcule_et_sans_confirmation_si_le_solde_reste_positif()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var log = new DialogLog();
        var form = AdjustmentForm(db, log, "1 150,00");
        form.Reason = "Tickets oubliés";

        Assert.True(await SaveAsync(form));

        var saved = Assert.Single(db.Operations.GetOperations());
        Assert.Equal(OperationType.Adjustment, saved.Type);
        Assert.Equal(Money.FromCents(-5000), saved.Amount);
        Assert.Equal(Money.FromCents(115000), saved.ObservedBalance);
        Assert.Equal("Tickets oubliés", saved.Reason);
        Assert.Equal("Ajustement de solde", saved.Description);
        Assert.Empty(log.Confirmations);
        Assert.Equal(Money.FromCents(115000), RealBalance(db, account.Id));
    }

    [Fact]
    public async Task Un_solde_negatif_demande_une_confirmation_et_annuler_n_ecrit_rien()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 5000);
        var log = new DialogLog { ConfirmationAnswer = false };
        var form = AdjustmentForm(db, log, "-120,00");

        Assert.Null(await SaveAsync(form));

        var confirmation = Assert.Single(log.Confirmations);
        Assert.Equal("Solde négatif", confirmation.Title);
        Assert.Contains("Courant", confirmation.Message);
        Assert.Contains("−120,00", confirmation.Message);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Un_solde_negatif_confirme_est_enregistre()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 5000);
        var log = new DialogLog { ConfirmationAnswer = true };
        var form = AdjustmentForm(db, log, "-120,00");

        Assert.True(await SaveAsync(form));

        Assert.Single(log.Confirmations);
        Assert.Equal(Money.FromCents(-12000), RealBalance(db, account.Id));
    }

    [Fact]
    public async Task La_confirmation_s_applique_aussi_a_la_modification_d_un_ajustement()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 5000);
        var adjustment = db.Operations.CreateAdjustment(new AdjustmentRequest(account.Id, Today, Money.FromCents(3000), "Ajustement", null, null), Today).Operation!;
        var log = new DialogLog { ConfirmationAnswer = false };
        var form = Edit(db, log, adjustment);
        form.AmountText = "-10,00";

        Assert.Null(await SaveAsync(form));

        Assert.Single(log.Confirmations);
        Assert.Equal(adjustment, db.Operations.GetOperation(adjustment.Id));
    }

    [Fact]
    public async Task Un_ecart_nul_est_refuse_sous_le_champ_solde_constate()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var form = AdjustmentForm(db, new DialogLog(), "1 200,00");

        Assert.Null(await SaveAsync(form));

        Assert.Contains("rien à corriger", form.AmountError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Une_date_future_est_refusee_sans_avertissement_prevue()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var form = AdjustmentForm(db, new DialogLog(), "1 000,00");
        form.DateText = Today.AddDays(2).ToString("dd/MM/yyyy");

        Assert.False(form.HasPlannedNotice);
        Assert.Null(await SaveAsync(form));

        Assert.Equal("La date d'un ajustement ne peut pas être postérieure à aujourd'hui.", form.DateError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Un_solde_constate_illisible_et_un_motif_trop_long_sont_refuses_sous_leurs_champs()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var form = AdjustmentForm(db, new DialogLog(), "abc");
        form.Reason = new string('m', OperationLimits.ReasonMaxLength + 1);

        Assert.Null(await SaveAsync(form));
        Assert.True(form.HasAmountError);

        form.AmountText = "1 000,00";
        Assert.Null(await SaveAsync(form));
        Assert.Contains("100", form.ReasonError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task La_description_vide_est_refusee()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var form = AdjustmentForm(db, new DialogLog(), "1 000,00");
        form.Description = "";

        Assert.Null(await SaveAsync(form));

        Assert.Equal("Saisissez une description.", form.DescriptionError);
    }

    [Fact]
    public void Modifier_un_ajustement_prerempli_le_solde_constate_et_masque_les_boutons_de_type()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(new AdjustmentRequest(account.Id, Today, Money.FromCents(115000), "Ajustement", "Motif", null), Today).Operation!;

        var form = Edit(db, new DialogLog(), adjustment);

        Assert.Equal("Modifier l'ajustement", form.Title);
        Assert.False(form.ShowTypeChoice);
        Assert.True(form.IsAdjustment);
        Assert.Equal(Money.FromCents(115000), MoneyParser.Parse(form.AmountText).Value);
        Assert.Equal("Motif", form.Reason);
        Assert.Equal(account.Id, form.SelectedAccount!.Id);
        Assert.Contains("Écart conservé", form.AdjustmentSummary);
    }

    [Fact]
    public async Task Modifier_seulement_le_motif_conserve_le_montant_meme_si_une_operation_anterieure_a_change()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(new AdjustmentRequest(account.Id, Today, Money.FromCents(115000), "Ajustement", null, null), Today).Operation!;
        db.SaveExpense(account.Id, 20000, date: Today.AddDays(-3));
        var form = Edit(db, new DialogLog(), adjustment);
        form.Reason = "Nouveau motif";

        Assert.True(await SaveAsync(form));

        var saved = db.Operations.GetOperation(adjustment.Id)!;
        Assert.Equal(Money.FromCents(-5000), saved.Amount);
        Assert.Equal("Nouveau motif", saved.Reason);
    }

    [Fact]
    public async Task Modifier_le_solde_constate_recalcule_l_ecart()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(new AdjustmentRequest(account.Id, Today, Money.FromCents(115000), "Ajustement", null, null), Today).Operation!;
        var form = Edit(db, new DialogLog(), adjustment);
        form.AmountText = "1 000,00";

        Assert.True(await SaveAsync(form));

        Assert.Equal(Money.FromCents(-20000), db.Operations.GetOperation(adjustment.Id)!.Amount);
    }

    [Fact]
    public async Task Un_ajustement_supprime_entre_temps_annonce_qu_il_n_existe_plus()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(new AdjustmentRequest(account.Id, Today, Money.FromCents(115000), "Ajustement", null, null), Today).Operation!;
        var log = new DialogLog();
        var form = Edit(db, log, adjustment);
        db.Operations.DeleteOperation(adjustment.Id);

        Assert.True(await SaveAsync(form));

        Assert.Contains(log.Messages, message => message.Title == "Opération introuvable");
    }

    [Fact]
    public async Task Une_panne_de_stockage_est_annoncee_sans_fermer_le_formulaire()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var log = new DialogLog();
        var form = AdjustmentForm(db, log, "1 000,00");
        using (var connection = db.Database.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE operations;";
            command.ExecuteNonQuery();
        }

        Assert.Null(await SaveAsync(form));

        Assert.Equal("Opération non enregistrée", Assert.Single(log.Messages).Title);
    }

    [Fact]
    public async Task Supprimer_un_ajustement_demande_confirmation_et_precise_que_le_solde_initial_ne_change_pas()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        db.Operations.CreateAdjustment(new AdjustmentRequest(account.Id, Today, Money.FromCents(115000), "Ajustement", null, null), Today);
        var log = new DialogLog { ConfirmationAnswer = true };
        var page = log.NewOperationsPage(db);

        await page.VisibleRows.Single().DeleteCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(log.Confirmations);
        Assert.Equal("Supprimer l'ajustement", confirmation.Title);
        Assert.Contains("solde initial", confirmation.Message);
        Assert.Empty(db.Operations.GetOperations());
        Assert.Equal(Money.FromCents(120000), RealBalance(db, account.Id));
    }

    [Fact]
    public async Task Modifier_depuis_la_page_ouvre_le_formulaire_de_l_ajustement()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        db.Operations.CreateAdjustment(new AdjustmentRequest(account.Id, Today, Money.FromCents(115000), "Ajustement", null, null), Today);
        var log = new DialogLog();
        var page = log.NewOperationsPage(db);

        await page.VisibleRows.Single().EditCommand.ExecuteAsync(null);

        Assert.Equal("Modifier l'ajustement", Assert.Single(log.Forms).Title);
    }
}
