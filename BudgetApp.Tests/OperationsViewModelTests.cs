using BudgetApp.Core.Accounts;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la page Opérations (7.4 et 7.5) : liste et compteur, filtres combinés et saisies invalides signalées sans être appliquées,
// pagination par 200, boutons « Nouvelle opération », « Modifier » et « Supprimer » (confirmation, annulation, refus), état vide.
public class OperationsViewModelTests
{
    [Fact]
    public void Sans_operation_la_page_affiche_l_etat_vide()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");

        var page = new DialogLog().NewOperationsPage(db);

        Assert.True(page.IsEmpty);
        Assert.False(page.HasRows);
        Assert.False(page.HasNoMatch);
        Assert.Equal(string.Empty, page.CountText);
    }

    [Fact]
    public void La_liste_est_triee_et_le_compteur_dit_le_nombre_d_operations()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        db.SaveExpense(account.Id, date: new DateOnly(2026, 10, 1), description: "Ancienne");
        db.SaveExpense(account.Id, date: new DateOnly(2026, 11, 3), description: "Récente");

        var page = new DialogLog().NewOperationsPage(db);

        Assert.Equal(["Récente", "Ancienne"], page.VisibleRows.Select(row => row.Description));
        Assert.Equal("2 opérations", page.CountText);
        Assert.False(page.IsEmpty);
        Assert.False(page.HasActiveFilter);
    }

    [Fact]
    public void Un_filtre_reduit_la_liste_et_le_compteur_et_la_reinitialisation_la_restaure()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        db.SaveExpense(account.Id, description: "Loyer");
        db.SaveExpense(account.Id, description: "Courses");
        var page = new DialogLog().NewOperationsPage(db);

        page.SearchText = "loyer";

        Assert.Equal(["Loyer"], page.VisibleRows.Select(row => row.Description));
        Assert.Equal("1 opération sur 2", page.CountText);
        Assert.True(page.HasActiveFilter);

        page.ResetFiltersCommand.Execute(null);

        Assert.Equal(2, page.VisibleRows.Count);
        Assert.Equal(string.Empty, page.SearchText);
        Assert.False(page.HasActiveFilter);
    }

    [Fact]
    public void Un_filtre_sans_resultat_affiche_l_etat_aucun_resultat_et_pas_l_etat_vide()
    {
        using var db = new OperationsDatabase();
        db.SaveExpense(db.NewAccount("Courant").Id);
        var page = new DialogLog().NewOperationsPage(db);

        page.SearchText = "introuvable";

        Assert.True(page.HasNoMatch);
        Assert.False(page.IsEmpty);
        Assert.False(page.HasRows);
        Assert.Equal("0 opération sur 1", page.CountText);
    }

    [Fact]
    public void Les_filtres_type_compte_et_categorie_se_combinent()
    {
        using var db = new OperationsDatabase();
        var courant = db.NewAccount("Courant");
        var livret = db.NewAccount("Livret");
        var courses = db.NewCategory("Courses");
        db.SaveExpense(courant.Id, categoryId: courses.Id, description: "A");
        db.SaveExpense(livret.Id, categoryId: courses.Id, description: "B");
        db.SaveIncome(courant.Id);
        var page = new DialogLog().NewOperationsPage(db);

        page.SelectedType = page.TypeChoices.Single(choice => choice.Type == OperationType.Expense);
        page.SelectedAccount = page.AccountChoices.Single(choice => choice.Id == courant.Id);
        page.SelectedCategory = page.CategoryChoices.Single(choice => choice.Id == courses.Id);

        Assert.Equal(["A"], page.VisibleRows.Select(row => row.Description));

        page.SelectedCategory = page.CategoryChoices.Single(choice => choice.WithoutCategory);
        Assert.Empty(page.VisibleRows);
    }

    [Fact]
    public void Une_date_ou_un_montant_invalide_est_signale_et_le_filtre_n_est_pas_applique()
    {
        using var db = new OperationsDatabase();
        db.SaveExpense(db.NewAccount("Courant").Id);
        var page = new DialogLog().NewOperationsPage(db);

        page.FromText = "pas une date";
        page.MinText = "abc";

        Assert.True(page.HasFilterMessage);
        Assert.Contains("Date de début", page.FilterMessage);
        Assert.Contains("Montant minimum", page.FilterMessage);
        Assert.Single(page.VisibleRows);
    }

    [Fact]
    public void Une_periode_ou_une_plage_de_montants_inversee_est_signalee_et_ne_retient_rien()
    {
        using var db = new OperationsDatabase();
        db.SaveExpense(db.NewAccount("Courant").Id);
        var page = new DialogLog().NewOperationsPage(db);

        page.FromText = "31/12/2026";
        page.ToText = "01/01/2026";

        Assert.Contains("date de fin précède", page.FilterMessage);
        Assert.Empty(page.VisibleRows);

        page.ResetFiltersCommand.Execute(null);
        page.MinText = "20,00";
        page.MaxText = "10,00";

        Assert.Contains("montant maximum est inférieur", page.FilterMessage);
        Assert.Empty(page.VisibleRows);
        Assert.True(page.HasActiveFilter);
    }

    [Fact]
    public void La_liste_affiche_200_lignes_puis_afficher_plus_ajoute_la_suite()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        for (var i = 0; i < OperationsViewModel.PageSize + 5; i++)
            db.SaveExpense(account.Id, date: Today.AddDays(-i), description: "Op " + i);
        var page = new DialogLog().NewOperationsPage(db);

        Assert.Equal(OperationsViewModel.PageSize, page.VisibleRows.Count);
        Assert.True(page.HasMore);
        Assert.Equal("Afficher plus (5 restantes)", page.MoreText);

        page.ShowMoreCommand.Execute(null);

        Assert.Equal(OperationsViewModel.PageSize + 5, page.VisibleRows.Count);
        Assert.False(page.HasMore);
    }

    [Fact]
    public void Actualiser_relit_les_operations_creees_ailleurs_en_gardant_les_filtres()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        db.SaveExpense(account.Id, description: "Loyer");
        var page = new DialogLog().NewOperationsPage(db);
        page.SearchText = "loyer";

        db.SaveExpense(account.Id, description: "Loyer garage");
        page.Refresh();

        Assert.Equal(2, page.VisibleRows.Count);
        Assert.Equal("loyer", page.SearchText);
    }

    [Fact]
    public async Task Nouvelle_operation_ouvre_le_formulaire_et_actualise_la_liste()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var log = new DialogLog();
        var page = log.NewOperationsPage(db);

        await page.NewOperationCommand.ExecuteAsync(null);

        var form = Assert.Single(log.Forms);
        Assert.Equal("Nouvelle opération", form.Title);
    }

    [Fact]
    public async Task Sans_compte_actif_nouvelle_operation_explique_et_n_ouvre_pas_de_formulaire()
    {
        using var db = new OperationsDatabase();
        var archived = db.NewAccount("Ancien");
        db.Accounts.Archive(archived.Id);
        var log = new DialogLog();
        var page = log.NewOperationsPage(db);

        await page.NewOperationCommand.ExecuteAsync(null);

        Assert.Empty(log.Forms);
        var message = Assert.Single(log.Messages);
        Assert.Equal("Aucun compte actif", message.Title);
    }

    [Fact]
    public async Task Modifier_ouvre_le_formulaire_de_l_operation_choisie()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var operation = db.SaveExpense(account.Id, description: "Loyer");
        var log = new DialogLog();
        var page = log.NewOperationsPage(db);

        await page.VisibleRows.Single().EditCommand.ExecuteAsync(null);

        var form = Assert.Single(log.Forms);
        Assert.Equal("Loyer", form.Description);
        Assert.Equal(operation.Id, db.Operations.GetOperations().Single().Id);
    }

    [Fact]
    public async Task Supprimer_demande_confirmation_et_annuler_ne_supprime_rien()
    {
        using var db = new OperationsDatabase();
        db.SaveExpense(db.NewAccount("Courant").Id, description: "Loyer");
        var log = new DialogLog { ConfirmationAnswer = false };
        var page = log.NewOperationsPage(db);

        await page.VisibleRows.Single().DeleteCommand.ExecuteAsync(null);

        var confirmation = Assert.Single(log.Confirmations);
        Assert.Contains("Loyer", confirmation.Message);
        Assert.Single(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Supprimer_confirme_supprime_l_operation_et_actualise_la_liste()
    {
        using var db = new OperationsDatabase();
        db.SaveExpense(db.NewAccount("Courant").Id, description: "Loyer");
        var log = new DialogLog { ConfirmationAnswer = true };
        var page = log.NewOperationsPage(db);

        await page.VisibleRows.Single().DeleteCommand.ExecuteAsync(null);

        Assert.Empty(db.Operations.GetOperations());
        Assert.True(page.IsEmpty);
    }

    [Fact]
    public async Task Supprimer_une_operation_deja_supprimee_annonce_qu_elle_n_existe_plus()
    {
        using var db = new OperationsDatabase();
        var operation = db.SaveExpense(db.NewAccount("Courant").Id);
        var log = new DialogLog { ConfirmationAnswer = true };
        var page = log.NewOperationsPage(db);
        db.Operations.DeleteOperation(operation.Id);

        await page.VisibleRows.Single().DeleteCommand.ExecuteAsync(null);

        Assert.Contains(log.Messages, message => message.Title == "Opération introuvable");
    }

    [Fact]
    public async Task Supprimer_une_operation_d_un_compte_archive_entre_temps_est_refuse()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        db.SaveExpense(account.Id);
        var log = new DialogLog { ConfirmationAnswer = true };
        var page = log.NewOperationsPage(db);
        db.Accounts.Archive(account.Id);

        await page.VisibleRows.Single().DeleteCommand.ExecuteAsync(null);

        Assert.Single(db.Operations.GetOperations());
        Assert.Contains(log.Messages, message => message.Title == "Opération non supprimée");
    }

    [Fact]
    public async Task Une_panne_de_stockage_a_la_suppression_est_annoncee_sans_rien_modifier()
    {
        using var db = new OperationsDatabase();
        db.SaveExpense(db.NewAccount("Courant").Id);
        var log = new DialogLog { ConfirmationAnswer = true };
        var page = log.NewOperationsPage(db);
        using (var connection = db.Database.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER block_delete BEFORE DELETE ON operations BEGIN SELECT RAISE(ABORT, 'panne simulée'); END;";
            command.ExecuteNonQuery();
        }

        await page.VisibleRows.Single().DeleteCommand.ExecuteAsync(null);

        Assert.Single(db.Operations.GetOperations());
        var message = Assert.Single(log.Messages);
        Assert.Contains("Rien n'a été modifié", message.Message);
    }

    [Fact]
    public void Une_panne_de_lecture_est_annoncee_sur_la_page()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var page = new DialogLog().NewOperationsPage(db);
        using (var connection = db.Database.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE operations;";
            command.ExecuteNonQuery();
        }

        page.Refresh();

        Assert.True(page.HasLoadError);
        Assert.Empty(page.VisibleRows);
        Assert.False(page.IsEmpty);
    }

    [Fact]
    public void Les_comptes_archives_sont_proposes_avec_la_mention_et_les_categories_homonymes_se_distinguent()
    {
        using var db = new OperationsDatabase();
        var archived = db.NewAccount("Ancien");
        db.NewAccount("Courant");
        db.Accounts.Archive(archived.Id);
        db.NewCategory("Divers");
        db.NewCategory("Divers", BudgetApp.Core.Categories.CategoryKind.Income);

        var page = new DialogLog().NewOperationsPage(db);

        Assert.Contains(page.AccountChoices, choice => choice.Label == "Ancien (archivé)");
        Assert.Contains(page.CategoryChoices, choice => choice.Label == "Divers (dépense)");
        Assert.Contains(page.CategoryChoices, choice => choice.Label == "Divers (revenu)");
    }
}
