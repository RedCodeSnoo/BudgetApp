using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le formulaire de saisie d'une dépense ou d'un revenu (7.5) : conversions des saisies, refus affichés sous le bon champ sans rien écrire,
// catégories proposées selon le type, catégorie retirée avec un message avant l'enregistrement, avertissement d'une date future, modification,
// panne de stockage annoncée.
public class OperationFormViewModelTests
{
    private static OperationFormViewModel Create(OperationsDatabase db, DialogLog log) =>
        OperationFormViewModel.ForCreate(db.Operations, db.Accounts.GetAccounts(), db.Categories.GetCategories(), () => Today, log.ShowMessage);

    private static OperationFormViewModel Edit(OperationsDatabase db, DialogLog log, Operation operation) =>
        OperationFormViewModel.ForEdit(db.Operations, db.Accounts.GetAccounts(), db.Categories.GetCategories(), operation, () => Today, log.ShowMessage);

    private static async Task<bool?> SaveAsync(OperationFormViewModel form)
    {
        bool? closed = null;
        form.CloseRequested += result => closed = result;
        await form.SaveCommand.ExecuteAsync(null);
        return closed;
    }

    private static void Fill(OperationFormViewModel form, string amount = "12,50", string description = "Courses", string? date = null)
    {
        form.AmountText = amount;
        form.Description = description;
        if (date is not null)
            form.DateText = date;
    }

    [Fact]
    public async Task Une_depense_valide_est_enregistree_et_le_formulaire_se_ferme()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var category = db.NewCategory("Courses");
        var form = Create(db, new DialogLog());
        Fill(form, "12,50", "  Courses du soir  ");
        form.SelectedCategory = form.CategoryChoices.Single(choice => choice.Id == category.Id);
        form.Note = "Marché";

        Assert.True(await SaveAsync(form));

        var saved = Assert.Single(db.Operations.GetOperations());
        Assert.Equal(OperationType.Expense, saved.Type);
        Assert.Equal(Today, saved.Date);
        Assert.Equal("Courses du soir", saved.Description);
        Assert.Equal(Money.FromCents(1250), saved.Amount);
        Assert.Equal(account.Id, saved.AccountId);
        Assert.Equal(category.Id, saved.CategoryId);
        Assert.Equal("Marché", saved.Note);
    }

    [Fact]
    public async Task Une_note_vide_n_est_pas_enregistree()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form);
        form.Note = "   ";

        Assert.True(await SaveAsync(form));

        Assert.Null(db.Operations.GetOperations().Single().Note);
    }

    [Fact]
    public async Task Un_revenu_est_enregistre_avec_le_type_revenu()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        form.TypeOptions.Single(option => option.Type == OperationType.Income).SelectCommand.Execute(null);
        Fill(form, "2 150,00", "Salaire");

        Assert.True(await SaveAsync(form));

        Assert.Equal(OperationType.Income, db.Operations.GetOperations().Single().Type);
    }

    [Theory]
    [InlineData("", "Saisissez un montant.")]
    [InlineData("abc", "Ce montant n'est pas valide")]
    [InlineData("1,234", "deux décimales")]
    public async Task Un_montant_illisible_est_refuse_sous_le_champ_sans_rien_ecrire(string amount, string expected)
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form, amount);

        Assert.Null(await SaveAsync(form));

        Assert.True(form.HasAmountError);
        Assert.Contains(expected, form.AmountError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5,00")]
    public async Task Un_montant_nul_ou_negatif_est_refuse_par_les_regles_de_core(string amount)
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form, amount);

        Assert.Null(await SaveAsync(form));

        Assert.Equal("Le montant doit être strictement positif.", form.AmountError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Theory]
    [InlineData("")]
    [InlineData("31/02/2026")]
    [InlineData("2026-11-04")]
    [InlineData("demain")]
    public async Task Une_date_illisible_est_refusee_sans_rien_ecrire(string date)
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form, date: date);

        Assert.Null(await SaveAsync(form));

        Assert.True(form.HasDateError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Les_dates_avec_ou_sans_zero_initial_sont_acceptees()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form, date: "3/1/2026");

        Assert.True(await SaveAsync(form));

        Assert.Equal(new DateOnly(2026, 1, 3), db.Operations.GetOperations().Single().Date);
    }

    [Theory]
    [InlineData("", "Saisissez une description.")]
    [InlineData("   ", "Saisissez une description.")]
    public async Task Une_description_vide_est_refusee_sous_le_champ(string description, string expected)
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form, description: description);

        Assert.Null(await SaveAsync(form));

        Assert.Equal(expected, form.DescriptionError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Une_description_trop_longue_et_une_note_trop_longue_sont_refusees_chacune_sous_son_champ()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form, description: new string('a', OperationLimits.DescriptionMaxLength + 1));
        form.Note = new string('n', OperationLimits.NoteMaxLength + 1);

        Assert.Null(await SaveAsync(form));

        Assert.Contains("100", form.DescriptionError);
        Assert.Contains("500", form.NoteError);
        Assert.False(form.HasAmountError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Les_erreurs_precedentes_disparaissent_a_l_enregistrement_suivant()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form, amount: "");
        await SaveAsync(form);
        Assert.True(form.HasAmountError);

        form.AmountText = "5,00";
        Assert.True(await SaveAsync(form));

        Assert.False(form.HasAmountError);
    }

    [Fact]
    public void Seuls_les_comptes_actifs_sont_proposes_et_le_premier_est_choisi()
    {
        using var db = new OperationsDatabase();
        var archived = db.NewAccount("Ancien");
        var active = db.NewAccount("Courant");
        db.Accounts.Archive(archived.Id);

        var form = Create(db, new DialogLog());

        Assert.Equal(["Courant"], form.AccountChoices.Select(choice => choice.Label));
        Assert.Equal(active.Id, form.SelectedAccount!.Id);
    }

    [Fact]
    public async Task Sans_compte_choisi_l_enregistrement_est_refuse()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form);
        form.SelectedAccount = null;

        Assert.Null(await SaveAsync(form));

        Assert.Equal("Choisissez un compte.", form.AccountError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Un_compte_archive_entre_temps_est_refuse_sous_le_champ_compte()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var form = Create(db, new DialogLog());
        Fill(form);
        db.Accounts.Archive(account.Id);

        Assert.Null(await SaveAsync(form));

        Assert.True(form.HasAccountError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Les_categories_proposees_suivent_le_type_choisi()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        db.NewCategory("Courses");
        db.NewCategory("Salaire", CategoryKind.Income);
        var form = Create(db, new DialogLog());

        Assert.Equal(["Aucune", "Courses"], form.CategoryChoices.Select(choice => choice.Label));

        form.TypeOptions.Single(option => option.Type == OperationType.Income).SelectCommand.Execute(null);

        Assert.Equal(["Aucune", "Salaire"], form.CategoryChoices.Select(choice => choice.Label));
    }

    [Fact]
    public void Changer_de_type_retire_la_categorie_incompatible_avec_un_message_avant_l_enregistrement()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var courses = db.NewCategory("Courses");
        var form = Create(db, new DialogLog());
        form.SelectedCategory = form.CategoryChoices.Single(choice => choice.Id == courses.Id);

        form.TypeOptions.Single(option => option.Type == OperationType.Income).SelectCommand.Execute(null);

        Assert.Null(form.SelectedCategory!.Id);
        Assert.True(form.HasCategoryNotice);
        Assert.Contains("Courses", form.CategoryNotice);
        Assert.Contains("Revenu", form.CategoryNotice);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Changer_de_type_sans_categorie_n_affiche_aucun_message()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());

        form.TypeOptions.Single(option => option.Type == OperationType.Income).SelectCommand.Execute(null);

        Assert.False(form.HasCategoryNotice);
    }

    [Fact]
    public void Choisir_a_nouveau_le_meme_type_ne_change_rien()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var courses = db.NewCategory("Courses");
        var form = Create(db, new DialogLog());
        form.SelectedCategory = form.CategoryChoices.Single(choice => choice.Id == courses.Id);

        form.TypeOptions.Single(option => option.Type == OperationType.Expense).SelectCommand.Execute(null);

        Assert.Equal(courses.Id, form.SelectedCategory!.Id);
        Assert.False(form.HasCategoryNotice);
    }

    [Fact]
    public void Une_date_future_affiche_l_avertissement_d_operation_prevue_et_la_date_du_jour_non()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var form = Create(db, new DialogLog());

        Assert.False(form.HasPlannedNotice);

        form.DateText = FrenchDateText(Today.AddDays(1));
        Assert.True(form.HasPlannedNotice);

        form.DateText = FrenchDateText(Today);
        Assert.False(form.HasPlannedNotice);

        form.DateText = "n'importe quoi";
        Assert.False(form.HasPlannedNotice);
    }

    [Fact]
    public async Task Une_operation_future_est_enregistree_comme_prevue_et_ne_compte_pas_dans_le_solde_reel()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 100000);
        var form = Create(db, new DialogLog());
        Fill(form, "50,00", date: FrenchDateText(Today.AddDays(10)));

        Assert.True(await SaveAsync(form));

        var saved = db.Operations.GetOperations().Single();
        Assert.Equal(OperationState.Planned, OperationStatus.StateOn(saved.Date, Today));
        Assert.Equal(Money.FromCents(100000), BalanceCalculator.RealBalance(account.InitialBalance, account.Id, [saved], Today));
    }

    [Fact]
    public void La_modification_prerempli_les_champs_de_l_operation()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var category = db.NewCategory("Courses");
        var operation = db.SaveExpense(account.Id, 8420, category.Id, new DateOnly(2026, 11, 3), "Courses de la semaine");

        var form = Edit(db, new DialogLog(), operation);

        Assert.Equal("Modifier l'opération", form.Title);
        Assert.Equal("03/11/2026", form.DateText);
        Assert.Equal("Courses de la semaine", form.Description);
        Assert.Equal(account.Id, form.SelectedAccount!.Id);
        Assert.Equal(category.Id, form.SelectedCategory!.Id);
        Assert.Equal(Money.FromCents(8420), MoneyParser.Parse(form.AmountText).Value);
        Assert.True(form.TypeOptions.Single(option => option.Type == OperationType.Expense).IsSelected);
    }

    [Fact]
    public async Task Modifier_une_operation_met_a_jour_la_meme_ligne()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var operation = db.SaveExpense(account.Id, 1000);
        var form = Edit(db, new DialogLog(), operation);
        form.AmountText = "25,00";
        form.Description = "Corrigé";

        Assert.True(await SaveAsync(form));

        var saved = Assert.Single(db.Operations.GetOperations());
        Assert.Equal(operation.Id, saved.Id);
        Assert.Equal(Money.FromCents(2500), saved.Amount);
        Assert.Equal("Corrigé", saved.Description);
    }

    [Fact]
    public async Task Passer_de_depense_a_revenu_retire_la_categorie_puis_enregistre()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var category = db.NewCategory("Courses");
        var operation = db.SaveExpense(account.Id, 1000, category.Id);
        var form = Edit(db, new DialogLog(), operation);

        form.TypeOptions.Single(option => option.Type == OperationType.Income).SelectCommand.Execute(null);
        Assert.True(form.HasCategoryNotice);

        Assert.True(await SaveAsync(form));

        var saved = db.Operations.GetOperations().Single();
        Assert.Equal(OperationType.Income, saved.Type);
        Assert.Null(saved.CategoryId);
    }

    [Fact]
    public async Task Une_categorie_inactive_deja_portee_reste_proposee_et_conservee()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var category = db.NewCategory("Courses");
        var operation = db.SaveExpense(account.Id, 1000, category.Id);
        db.Categories.Deactivate(category.Id);

        var form = Edit(db, new DialogLog(), operation);

        Assert.Contains(form.CategoryChoices, choice => choice.Id == category.Id && choice.Label == "Courses (inactive)");
        Assert.Equal(category.Id, form.SelectedCategory!.Id);

        form.Description = "Renommée";
        Assert.True(await SaveAsync(form));
        Assert.Equal(category.Id, db.Operations.GetOperations().Single().CategoryId);
    }

    [Fact]
    public void Une_categorie_inactive_n_est_pas_proposee_pour_une_nouvelle_saisie()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var category = db.NewCategory("Courses");
        db.Categories.Deactivate(category.Id);

        var form = Create(db, new DialogLog());

        Assert.Equal(["Aucune"], form.CategoryChoices.Select(choice => choice.Label));
    }

    [Fact]
    public async Task Modifier_une_operation_supprimee_entre_temps_annonce_qu_elle_n_existe_plus_et_ferme()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant");
        var operation = db.SaveExpense(account.Id);
        var log = new DialogLog();
        var form = Edit(db, log, operation);
        db.Operations.DeleteOperation(operation.Id);

        Assert.True(await SaveAsync(form));

        Assert.Contains(log.Messages, message => message.Title == "Opération introuvable");
    }

    [Fact]
    public void Le_formulaire_refuse_de_modifier_un_virement_ou_un_ajustement()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant");
        var second = db.NewAccount("Livret");
        var transfer = db.SaveTransfer(first.Id, second.Id);

        Assert.Throws<ArgumentException>(() => Edit(db, new DialogLog(), transfer));
        Assert.Throws<ArgumentNullException>(() => Edit(db, new DialogLog(), null!));
    }

    [Fact]
    public async Task Une_panne_de_stockage_est_annoncee_sans_fermer_le_formulaire()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var log = new DialogLog();
        var form = Create(db, log);
        Fill(form);
        using (var connection = db.Database.OpenConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE operations;";
            command.ExecuteNonQuery();
        }

        Assert.Null(await SaveAsync(form));

        var message = Assert.Single(log.Messages);
        Assert.Equal("Opération non enregistrée", message.Title);
        Assert.Contains("Rien n'a été modifié", message.Message);
    }

    private static string FrenchDateText(DateOnly date) => date.ToString("dd/MM/yyyy");
}
