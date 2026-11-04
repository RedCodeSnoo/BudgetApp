using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les virements dans le formulaire et la page (7.6) : type « Virement » à la création, deux comptes différents et actifs, aucune catégorie,
// modification d'un virement, modification limitée d'un virement conservé après la suppression d'un compte (version 2.10), suppression confirmée.
public class OperationFormTransferTests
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

    private static void SelectTransfer(OperationFormViewModel form) =>
        form.TypeOptions.Single(option => option.Type == OperationType.Transfer).SelectCommand.Execute(null);

    private static OperationFormViewModel TransferForm(OperationsDatabase db, DialogLog log, string amount = "200,00")
    {
        var form = Create(db, log);
        SelectTransfer(form);
        form.AmountText = amount;
        form.Description = "Épargne";
        return form;
    }

    [Fact]
    public void Le_type_virement_est_propose_a_la_creation_avec_deux_comptes_actifs_ou_plus()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        db.NewAccount("Livret");

        var form = Create(db, new DialogLog());

        Assert.Equal([OperationType.Expense, OperationType.Income, OperationType.Transfer, OperationType.Adjustment], form.TypeOptions.Select(option => option.Type));
        Assert.False(form.HasTransferHint);
    }

    [Fact]
    public void Avec_un_seul_compte_actif_le_virement_n_est_pas_propose_et_un_texte_l_explique()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var archived = db.NewAccount("Ancien");
        db.Accounts.Archive(archived.Id);

        var form = Create(db, new DialogLog());

        Assert.DoesNotContain(form.TypeOptions, option => option.Type == OperationType.Transfer);
        Assert.True(form.HasTransferHint);
    }

    [Fact]
    public void Choisir_virement_affiche_le_compte_destinataire_et_masque_la_categorie()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var form = Create(db, new DialogLog());
        Assert.True(form.ShowCategory);
        Assert.Equal("Compte", form.AccountLabel);

        SelectTransfer(form);

        Assert.True(form.IsTransfer);
        Assert.True(form.ShowDestination);
        Assert.False(form.ShowCategory);
        Assert.Equal("Compte source", form.AccountLabel);
        Assert.Equal(first.Id, form.SelectedAccount!.Id);
        Assert.Equal(second.Id, form.SelectedDestination!.Id);
    }

    [Fact]
    public async Task Un_virement_valide_est_enregistre_en_une_ligne_sans_categorie()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant", 100000);
        var second = db.NewAccount("Livret", 0);
        var form = TransferForm(db, new DialogLog());

        Assert.True(await SaveAsync(form));

        var saved = Assert.Single(db.Operations.GetOperations());
        Assert.Equal(OperationType.Transfer, saved.Type);
        Assert.Equal(first.Id, saved.AccountId);
        Assert.Equal(second.Id, saved.DestinationAccountId);
        Assert.Null(saved.CategoryId);
        var all = db.Operations.GetOperations();
        Assert.Equal(80000, BudgetApp.Core.Operations.BalanceCalculator.RealBalance(first.InitialBalance, first.Id, all, Today).Cents);
        Assert.Equal(20000, BudgetApp.Core.Operations.BalanceCalculator.RealBalance(second.InitialBalance, second.Id, all, Today).Cents);
    }

    [Fact]
    public async Task Un_virement_n_est_pas_bloque_par_un_solde_negatif()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 1000);
        db.NewAccount("Livret");
        var form = TransferForm(db, new DialogLog(), "500,00");

        Assert.True(await SaveAsync(form));

        Assert.Single(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Le_meme_compte_des_deux_cotes_est_refuse_sous_le_champ_destinataire()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        db.NewAccount("Livret");
        var form = TransferForm(db, new DialogLog());
        form.SelectedDestination = form.AccountChoices[0];

        Assert.Null(await SaveAsync(form));

        Assert.Equal("Le compte source et le compte destinataire doivent être différents.", form.DestinationError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Sans_destinataire_choisi_l_enregistrement_est_refuse()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        db.NewAccount("Livret");
        var form = TransferForm(db, new DialogLog());
        form.SelectedDestination = null;

        Assert.Null(await SaveAsync(form));

        Assert.Equal("Choisissez le compte destinataire.", form.DestinationError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Un_destinataire_archive_entre_temps_est_refuse_sous_le_champ_destinataire()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var form = TransferForm(db, new DialogLog());
        db.Accounts.Archive(second.Id);

        Assert.Null(await SaveAsync(form));

        Assert.True(form.HasDestinationError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Choisir_virement_retire_la_categorie_choisie_avec_un_message()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        db.NewAccount("Livret");
        var courses = db.NewCategory("Courses");
        var form = Create(db, new DialogLog());
        form.SelectedCategory = form.CategoryChoices.Single(choice => choice.Id == courses.Id);

        SelectTransfer(form);

        Assert.Null(form.SelectedCategory!.Id);
        Assert.True(form.HasCategoryNotice);
        Assert.Contains("Courses", form.CategoryNotice);
    }

    [Fact]
    public void Revenir_a_une_depense_reaffiche_les_categories_sans_message()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        db.NewAccount("Livret");
        db.NewCategory("Courses");
        var form = Create(db, new DialogLog());
        SelectTransfer(form);

        form.TypeOptions.Single(option => option.Type == OperationType.Expense).SelectCommand.Execute(null);

        Assert.True(form.ShowCategory);
        Assert.False(form.ShowDestination);
        Assert.False(form.HasCategoryNotice);
        Assert.Equal(["Aucune", "Courses"], form.CategoryChoices.Select(choice => choice.Label));
    }

    [Fact]
    public async Task Un_virement_a_date_future_est_annonce_prevu()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        db.NewAccount("Livret");
        var form = TransferForm(db, new DialogLog());

        form.DateText = Today.AddDays(5).ToString("dd/MM/yyyy");

        Assert.True(form.HasPlannedNotice);
        Assert.True(await SaveAsync(form));
    }

    [Fact]
    public async Task Modifier_un_virement_prerempli_les_deux_comptes_et_masque_les_boutons_de_type()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var third = db.NewAccount("Espèces");
        var transfer = db.SaveTransfer(first.Id, second.Id, 20000);

        var form = Edit(db, new DialogLog(), transfer);

        Assert.Equal("Modifier le virement", form.Title);
        Assert.False(form.ShowTypeChoice);
        Assert.True(form.IsTransfer);
        Assert.False(form.IsKept);
        Assert.Equal(first.Id, form.SelectedAccount!.Id);
        Assert.Equal(second.Id, form.SelectedDestination!.Id);

        form.SelectedDestination = form.AccountChoices.Single(choice => choice.Id == third.Id);
        form.AmountText = "35,00";
        Assert.True(await SaveAsync(form));

        var saved = db.Operations.GetOperation(transfer.Id)!;
        Assert.Equal(third.Id, saved.DestinationAccountId);
        Assert.Equal(3500, saved.Amount.Cents);
        Assert.Equal(OperationType.Transfer, saved.Type);
    }

    [Fact]
    public async Task Modifier_un_virement_vers_le_meme_compte_est_refuse()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var transfer = db.SaveTransfer(first.Id, second.Id);
        var form = Edit(db, new DialogLog(), transfer);
        form.SelectedDestination = form.SelectedAccount;

        Assert.Null(await SaveAsync(form));

        Assert.True(form.HasDestinationError);
        Assert.Equal(transfer, db.Operations.GetOperation(transfer.Id));
    }

    [Theory]
    [InlineData(true, "Compte destinataire supprimé", "Courant → Compte destinataire supprimé")]
    [InlineData(false, "Compte d'origine supprimé", "Compte d'origine supprimé → Livret")]
    public async Task Un_virement_conserve_affiche_les_comptes_en_lecture_seule_et_modifie_quatre_champs(bool deleteDestination, string expectedNotice, string expectedAccounts)
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var transfer = db.SaveTransfer(first.Id, second.Id, 20000, new DateOnly(2026, 10, 1));
        db.Accounts.DeleteAccount(deleteDestination ? second.Id : first.Id);
        var kept = db.Operations.GetOperation(transfer.Id)!;

        var form = Edit(db, new DialogLog(), kept);

        Assert.True(form.IsKept);
        Assert.False(form.ShowAccounts);
        Assert.False(form.ShowDestination);
        Assert.False(form.ShowTypeChoice);
        Assert.Contains(expectedNotice.Split(' ')[1], form.KeptNotice);
        Assert.Equal(expectedAccounts, form.KeptAccountsText);

        form.AmountText = "75,00";
        form.Description = "Corrigé";
        form.DateText = "20/10/2026";
        form.Note = "n";
        Assert.True(await SaveAsync(form));

        var saved = db.Operations.GetOperation(transfer.Id)!;
        Assert.Equal(7500, saved.Amount.Cents);
        Assert.Equal("Corrigé", saved.Description);
        Assert.Equal(new DateOnly(2026, 10, 20), saved.Date);
        Assert.Equal("n", saved.Note);
        Assert.Equal(kept.DeletedMark, saved.DeletedMark);
        Assert.Equal(kept.AccountId, saved.AccountId);
        Assert.Equal(kept.DestinationAccountId, saved.DestinationAccountId);
    }

    [Fact]
    public async Task Un_virement_conserve_refuse_une_saisie_invalide_sous_les_bons_champs()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var transfer = db.SaveTransfer(first.Id, second.Id);
        db.Accounts.DeleteAccount(second.Id);
        var kept = db.Operations.GetOperation(transfer.Id)!;
        var form = Edit(db, new DialogLog(), kept);
        form.Description = "";
        form.AmountText = "0";

        Assert.Null(await SaveAsync(form));

        Assert.Equal("Saisissez une description.", form.DescriptionError);
        Assert.Equal("Le montant doit être strictement positif.", form.AmountError);
        Assert.Equal(kept, db.Operations.GetOperation(transfer.Id));
    }

    [Fact]
    public async Task Un_virement_conserve_dont_le_compte_restant_est_archive_entre_temps_est_refuse()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var transfer = db.SaveTransfer(first.Id, second.Id);
        db.Accounts.DeleteAccount(second.Id);
        var form = Edit(db, new DialogLog(), db.Operations.GetOperation(transfer.Id)!);
        db.Accounts.Archive(first.Id);

        Assert.Null(await SaveAsync(form));

        Assert.True(form.HasGeneralError);
    }

    [Fact]
    public async Task Un_virement_conserve_supprime_entre_temps_annonce_qu_il_n_existe_plus()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var transfer = db.SaveTransfer(first.Id, second.Id);
        db.Accounts.DeleteAccount(second.Id);
        var log = new DialogLog();
        var form = Edit(db, log, db.Operations.GetOperation(transfer.Id)!);
        db.Operations.DeleteOperation(transfer.Id);

        Assert.True(await SaveAsync(form));

        Assert.Contains(log.Messages, message => message.Title == "Opération introuvable");
    }

    [Fact]
    public async Task Supprimer_un_virement_cite_les_deux_comptes_dans_la_confirmation()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        db.SaveTransfer(first.Id, second.Id, 20000);
        var log = new DialogLog { ConfirmationAnswer = true };
        var page = log.NewOperationsPage(db);

        await page.VisibleRows.Single().DeleteCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(log.Confirmations);
        Assert.Equal("Supprimer le virement", confirmation.Title);
        Assert.Contains("Courant → Livret", confirmation.Message);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Modifier_depuis_la_page_ouvre_le_formulaire_du_virement()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        db.SaveTransfer(first.Id, second.Id);
        var log = new DialogLog();
        var page = log.NewOperationsPage(db);

        await page.VisibleRows.Single().EditCommand.ExecuteAsync(null);

        Assert.Equal("Modifier le virement", Assert.Single(log.Forms).Title);
    }
}
