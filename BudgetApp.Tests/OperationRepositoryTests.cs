using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using Microsoft.Data.Sqlite;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le dépôt des opérations sur une base temporaire migrée avec le catalogue de production : création de chaque type, validation par Core dans la
// transaction, virement en une seule écriture, modification (comptes archivés, changement de type, virement dont un compte est supprimé), suppression,
// lecture ordonnée, accès simultanés, atomicité, et fidélité des montants et des dates relus pour le calcul des soldes.
public class OperationRepositoryTests
{
    private static readonly DateOnly Later = new(2026, 11, 20);

    // ---- Création

    [Fact]
    public void Une_depense_est_enregistree_avec_ses_champs_et_ses_dates_de_creation_et_de_modification()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Compte courant");
        var category = db.NewCategory("Courses");

        var result = db.Operations.CreateOperation(
            Input(OperationType.Expense, "  Courses du samedi  ", 2550, new DateOnly(2026, 10, 31), account.Id, null, category.Id, "Ticket n° 12"),
            Today);

        Assert.True(result.IsSaved);
        var operation = result.Operation!;
        Assert.True(operation.Id > 0);
        Assert.Equal(OperationType.Expense, operation.Type);
        Assert.Equal("Courses du samedi", operation.Description);
        Assert.Equal(2550, operation.Amount.Cents);
        Assert.Equal(new DateOnly(2026, 10, 31), operation.Date);
        Assert.Equal(account.Id, operation.AccountId);
        Assert.Null(operation.DestinationAccountId);
        Assert.Equal(DeletedAccountMark.None, operation.DeletedMark);
        Assert.Equal(category.Id, operation.CategoryId);
        Assert.Equal("Ticket n° 12", operation.Note);
        Assert.Equal(Today, operation.CreatedOn);
        Assert.Equal(Today, operation.ModifiedOn);
        Assert.Equal(operation, db.Operations.GetOperation(operation.Id));
    }

    [Fact]
    public void Chaque_type_d_operation_est_enregistre_et_relu_a_l_identique()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var income = db.NewCategory("Salaire", BudgetApp.Core.Categories.CategoryKind.Income);

        var saved = new[]
        {
            db.SaveExpense(a.Id),
            db.SaveIncome(a.Id, 250000, income.Id),
            db.SaveTransfer(a.Id, b.Id, 20000),
            db.Save(Input(OperationType.Adjustment, "Ajustement", -5000, Today, a.Id, null, null, "Vérifié", 115000, "Oubli de ticket")),
        };

        foreach (var operation in saved)
            Assert.Equal(operation, db.Operations.GetOperation(operation.Id));

        var adjustment = saved[3];
        Assert.Equal(115000, adjustment.ObservedBalance!.Value.Cents);
        Assert.Equal("Oubli de ticket", adjustment.Reason);
        Assert.Null(adjustment.CategoryId);
    }

    [Fact]
    public void Une_saisie_invalide_est_refusee_sans_rien_ecrire()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");

        var result = db.Operations.CreateOperation(Input(OperationType.Expense, "", 0, null, account.Id), Today);

        Assert.Equal(OperationSaveStatus.Invalid, result.Status);
        Assert.Null(result.Operation);
        Assert.Equal(new[] { OperationError.DescriptionEmpty, OperationError.AmountNotPositive }, result.Errors);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Un_compte_archive_ou_inexistant_refuse_une_nouvelle_operation()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        db.Accounts.Archive(account.Id);

        var archived = db.Operations.CreateOperation(Input(accountId: account.Id), Today);
        var missing = db.Operations.CreateOperation(Input(accountId: 99), Today);

        Assert.Equal(new[] { OperationError.AccountArchived }, archived.Errors);
        Assert.Equal(new[] { OperationError.AccountMissing }, missing.Errors);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Une_categorie_de_mauvais_type_ou_inexistante_est_refusee()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var income = db.NewCategory("Salaire", BudgetApp.Core.Categories.CategoryKind.Income);

        Assert.Equal(new[] { OperationError.CategoryKindMismatch }, db.Operations.CreateOperation(Input(accountId: account.Id, categoryId: income.Id), Today).Errors);
        Assert.Equal(new[] { OperationError.CategoryMissing }, db.Operations.CreateOperation(Input(accountId: account.Id, categoryId: 99), Today).Errors);
    }

    [Fact]
    public void Un_ajustement_date_apres_aujourd_hui_est_refuse_et_une_depense_future_est_acceptee()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");

        var adjustment = db.Operations.CreateOperation(Input(OperationType.Adjustment, "Ajustement", -5, Later, account.Id, null, null, null, 100), Today);
        var planned = db.Operations.CreateOperation(Input(date: Later, accountId: account.Id), Today);

        Assert.Equal(new[] { OperationError.AdjustmentDateInFuture }, adjustment.Errors);
        Assert.True(planned.IsSaved);
        Assert.Equal(Later, planned.Operation!.Date);
    }

    [Fact]
    public void Un_virement_est_une_seule_ligne_visible_pour_les_deux_comptes()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var c = db.NewAccount("C");

        var transfer = db.SaveTransfer(a.Id, b.Id, 20000);

        Assert.Single(db.Operations.GetOperations());
        Assert.Equal(transfer, Assert.Single(db.Operations.GetOperationsOfAccount(a.Id)));
        Assert.Equal(transfer, Assert.Single(db.Operations.GetOperationsOfAccount(b.Id)));
        Assert.Empty(db.Operations.GetOperationsOfAccount(c.Id));
    }

    [Fact]
    public void Un_virement_invalide_n_ecrit_rien()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");

        Assert.Equal(new[] { OperationError.SameAccount }, db.Operations.CreateOperation(Input(OperationType.Transfer, "Virement", 1000, null, a.Id, a.Id), Today).Errors);
        Assert.Equal(new[] { OperationError.DestinationMissing }, db.Operations.CreateOperation(Input(OperationType.Transfer, "Virement", 1000, null, a.Id, 99), Today).Errors);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Une_panne_en_cours_d_ecriture_n_enregistre_rien()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        using (var connection = db.Database.OpenConnection())
        {
            connection.Execute(
                "CREATE TRIGGER panne BEFORE INSERT ON operations WHEN NEW.description = 'PANNE' BEGIN SELECT RAISE(ABORT, 'panne simulée'); END");
        }

        Assert.Throws<SqliteException>(() => db.Operations.CreateOperation(Input(OperationType.Transfer, "PANNE", 1000, null, a.Id, b.Id), Today));

        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Les_identifiants_sont_distincts_et_ne_sont_jamais_reutilises()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var first = db.SaveExpense(account.Id);
        db.Operations.DeleteOperation(first.Id);

        var second = db.SaveExpense(account.Id);

        Assert.True(second.Id > first.Id);
    }

    [Fact]
    public async Task Des_creations_simultanees_enregistrent_toutes_leur_operation_avec_un_identifiant_distinct()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(i => Task.Run(() => db.Operations.CreateOperation(Input(description: $"Dépense {i}", accountId: account.Id), Today))));

        Assert.All(results, result => Assert.True(result.IsSaved));
        Assert.Equal(8, results.Select(result => result.Operation!.Id).Distinct().Count());
        Assert.Equal(8, db.Operations.GetOperations().Count);
    }

    // ---- Lecture

    [Fact]
    public void Les_operations_sont_lues_de_la_plus_recente_a_la_plus_ancienne()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var old = db.SaveExpense(account.Id, date: new DateOnly(2026, 10, 1));
        var recent = db.SaveExpense(account.Id, date: new DateOnly(2026, 11, 2));
        var sameDay = db.SaveExpense(account.Id, date: new DateOnly(2026, 11, 2));

        var ids = db.Operations.GetOperations().Select(operation => operation.Id).ToList();

        Assert.Equal(new[] { sameDay.Id, recent.Id, old.Id }, ids);
    }

    [Fact]
    public void Une_base_sans_operation_donne_une_liste_vide_et_un_acces_par_identifiant_nul()
    {
        using var db = new OperationsDatabase();

        Assert.Empty(db.Operations.GetOperations());
        Assert.Empty(db.Operations.GetOperationsOfAccount(1));
        Assert.Null(db.Operations.GetOperation(1));
    }

    [Fact]
    public void Les_soldes_calcules_par_Core_sur_les_operations_relues_sont_exacts()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A", 100000);
        var b = db.NewAccount("B", 50000);
        db.SaveExpense(a.Id, 2500);
        db.SaveIncome(a.Id, 40000);
        db.SaveTransfer(a.Id, b.Id, 20000);
        db.SaveAdjustment(a.Id, -5000);
        db.SaveExpense(a.Id, 999, date: Later);

        var balanceA = BalanceCalculator.RealBalance(Money.FromCents(100000), a.Id, db.Operations.GetOperationsOfAccount(a.Id), Today);
        var balanceB = BalanceCalculator.RealBalance(Money.FromCents(50000), b.Id, db.Operations.GetOperationsOfAccount(b.Id), Today);
        var balanceALater = BalanceCalculator.BalanceAt(Money.FromCents(100000), a.Id, db.Operations.GetOperationsOfAccount(a.Id), Later);

        Assert.Equal(100000 - 2500 + 40000 - 20000 - 5000, balanceA.Cents);
        Assert.Equal(70000, balanceB.Cents);
        Assert.Equal(balanceA.Cents - 999, balanceALater.Cents);
    }

    [Fact]
    public void Les_montants_extremes_font_l_aller_retour_exact()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");

        var large = db.SaveExpense(account.Id, long.MaxValue);
        var adjustment = db.Save(Input(OperationType.Adjustment, "Ajustement", long.MinValue, Today, account.Id, null, null, null, long.MaxValue));

        Assert.Equal(long.MaxValue, db.Operations.GetOperation(large.Id)!.Amount.Cents);
        Assert.Equal(long.MinValue, db.Operations.GetOperation(adjustment.Id)!.Amount.Cents);
        Assert.Equal(long.MaxValue, db.Operations.GetOperation(adjustment.Id)!.ObservedBalance!.Value.Cents);
    }

    // ---- Modification

    [Fact]
    public void Une_modification_change_les_champs_conserve_la_creation_et_met_a_jour_la_modification()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var category = db.NewCategory("Courses");
        var operation = db.SaveExpense(account.Id, 1000);
        var tomorrow = Today.AddDays(1);

        var result = db.Operations.UpdateOperation(
            operation.Id,
            Input(OperationType.Expense, "Courses bio", 2000, new DateOnly(2026, 11, 1), account.Id, null, category.Id, "Marché"),
            tomorrow);

        Assert.True(result.IsSaved);
        var stored = db.Operations.GetOperation(operation.Id)!;
        Assert.Equal("Courses bio", stored.Description);
        Assert.Equal(2000, stored.Amount.Cents);
        Assert.Equal(new DateOnly(2026, 11, 1), stored.Date);
        Assert.Equal(category.Id, stored.CategoryId);
        Assert.Equal("Marché", stored.Note);
        Assert.Equal(Today, stored.CreatedOn);
        Assert.Equal(tomorrow, stored.ModifiedOn);
        Assert.Equal(stored, result.Operation);
    }

    [Fact]
    public void Modifier_une_operation_inexistante_est_signale()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");

        Assert.Equal(OperationSaveStatus.NotFound, db.Operations.UpdateOperation(99, Input(accountId: account.Id), Today).Status);
    }

    [Fact]
    public void Une_modification_invalide_ne_change_rien()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var operation = db.SaveExpense(account.Id);

        var result = db.Operations.UpdateOperation(operation.Id, Input(description: "", accountId: account.Id), Today.AddDays(5));

        Assert.Equal(OperationSaveStatus.Invalid, result.Status);
        Assert.Equal(operation, db.Operations.GetOperation(operation.Id));
    }

    [Fact]
    public void Une_operation_d_un_compte_archive_n_est_ni_modifiable_ni_supprimable_puis_l_est_apres_la_reactivation()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var operation = db.SaveExpense(a.Id);
        db.Accounts.Archive(a.Id);

        Assert.Equal(OperationSaveStatus.AccountArchived, db.Operations.UpdateOperation(operation.Id, Input(accountId: b.Id), Today).Status);
        Assert.Equal(OperationSaveStatus.AccountArchived, db.Operations.UpdateOperation(operation.Id, Input(description: "Autre", accountId: a.Id), Today).Status);
        Assert.Equal(OperationDeleteStatus.AccountArchived, db.Operations.DeleteOperation(operation.Id).Status);
        Assert.Equal(operation, db.Operations.GetOperation(operation.Id));

        db.Accounts.Reactivate(a.Id);

        Assert.True(db.Operations.UpdateOperation(operation.Id, Input(description: "Autre", accountId: a.Id), Today).IsSaved);
        Assert.True(db.Operations.DeleteOperation(operation.Id).IsDeleted);
    }

    [Fact]
    public void Un_virement_dont_un_seul_compte_est_archive_est_verrouille()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var transfer = db.SaveTransfer(a.Id, b.Id);
        db.Accounts.Archive(b.Id);

        Assert.Equal(OperationSaveStatus.AccountArchived, db.Operations.UpdateOperation(transfer.Id, Input(OperationType.Transfer, "Virement", 5, null, a.Id, b.Id), Today).Status);
        Assert.Equal(OperationDeleteStatus.AccountArchived, db.Operations.DeleteOperation(transfer.Id).Status);
    }

    [Fact]
    public void Le_passage_entre_depense_et_revenu_est_autorise_si_la_categorie_est_retiree()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var expenseCategory = db.NewCategory("Courses");
        var income = db.NewCategory("Salaire", BudgetApp.Core.Categories.CategoryKind.Income);
        var operation = db.SaveExpense(account.Id, categoryId: expenseCategory.Id);

        var kept = db.Operations.UpdateOperation(operation.Id, Input(OperationType.Income, accountId: account.Id, categoryId: expenseCategory.Id), Today);
        Assert.Equal(new[] { OperationError.CategoryKindMismatch }, kept.Errors);
        Assert.Equal(OperationType.Expense, db.Operations.GetOperation(operation.Id)!.Type);

        var cleared = db.Operations.UpdateOperation(operation.Id, Input(OperationType.Income, accountId: account.Id), Today);
        Assert.True(cleared.IsSaved);
        Assert.Equal(OperationType.Income, db.Operations.GetOperation(operation.Id)!.Type);
        Assert.Null(db.Operations.GetOperation(operation.Id)!.CategoryId);

        var recategorized = db.Operations.UpdateOperation(operation.Id, Input(OperationType.Income, accountId: account.Id, categoryId: income.Id), Today);
        Assert.True(recategorized.IsSaved);
        Assert.Equal(income.Id, db.Operations.GetOperation(operation.Id)!.CategoryId);
    }

    [Fact]
    public void Le_passage_vers_ou_depuis_un_virement_ou_un_ajustement_est_refuse()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var expense = db.SaveExpense(a.Id);
        var transfer = db.SaveTransfer(a.Id, b.Id);
        var adjustment = db.SaveAdjustment(a.Id);

        Assert.Equal(OperationSaveStatus.TypeChangeRefused, db.Operations.UpdateOperation(expense.Id, Input(OperationType.Transfer, "V", 100, null, a.Id, b.Id), Today).Status);
        Assert.Equal(OperationSaveStatus.TypeChangeRefused, db.Operations.UpdateOperation(expense.Id, Input(OperationType.Adjustment, "A", -100, null, a.Id, null, null, null, 5), Today).Status);
        Assert.Equal(OperationSaveStatus.TypeChangeRefused, db.Operations.UpdateOperation(transfer.Id, Input(OperationType.Expense, "D", 100, null, a.Id), Today).Status);
        Assert.Equal(OperationSaveStatus.TypeChangeRefused, db.Operations.UpdateOperation(adjustment.Id, Input(OperationType.Income, "R", 100, null, a.Id), Today).Status);
        Assert.Equal(expense, db.Operations.GetOperation(expense.Id));
        Assert.Equal(transfer, db.Operations.GetOperation(transfer.Id));
        Assert.Equal(adjustment, db.Operations.GetOperation(adjustment.Id));
    }

    [Fact]
    public void Un_virement_dont_un_compte_a_ete_supprime_n_est_plus_modifiable_mais_reste_supprimable()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var transfer = db.SaveTransfer(a.Id, b.Id);
        db.Accounts.DeleteAccount(b.Id);
        var kept = db.Operations.GetOperation(transfer.Id)!;

        var result = db.Operations.UpdateOperation(transfer.Id, Input(OperationType.Transfer, "Virement", 5, null, a.Id, a.Id + 100), Today);

        Assert.Equal(DeletedAccountMark.DestinationDeleted, kept.DeletedMark);
        Assert.Equal(OperationSaveStatus.CounterpartAccountDeleted, result.Status);
        Assert.True(db.Operations.DeleteOperation(transfer.Id).IsDeleted);
    }

    // ---- Suppression

    [Fact]
    public void Supprimer_une_operation_la_retire_sans_toucher_aux_autres()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("A");
        var first = db.SaveExpense(account.Id);
        var second = db.SaveExpense(account.Id);

        Assert.True(db.Operations.DeleteOperation(first.Id).IsDeleted);

        Assert.Null(db.Operations.GetOperation(first.Id));
        Assert.Equal(second, Assert.Single(db.Operations.GetOperations()));
    }

    [Fact]
    public void Supprimer_une_operation_inexistante_est_signale()
    {
        using var db = new OperationsDatabase();

        Assert.Equal(OperationDeleteStatus.NotFound, db.Operations.DeleteOperation(99).Status);
    }

    [Fact]
    public void Un_depot_sans_base_ou_une_saisie_nulle_sont_refuses()
    {
        using var db = new OperationsDatabase();

        Assert.Throws<ArgumentNullException>(() => new OperationRepository(null!));
        Assert.Throws<ArgumentNullException>(() => db.Operations.CreateOperation(null!, Today));
        Assert.Throws<ArgumentNullException>(() => db.Operations.UpdateOperation(1, null!, Today));
    }
}
