using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les ajustements dans le dépôt (§8.4, points 23 et 32) : écart calculé dans la transaction à partir du solde constaté, aperçu sans écriture,
// règles de Core (date future, écart nul, compte archivé), montant conservé ou recalculé à la modification, verrou d'archivage, atomicité.
public class AdjustmentRepositoryTests
{
    private static AdjustmentRequest Request(long accountId, long observed, DateOnly? date = null, string? reason = null, string? note = null, string? description = "Ajustement de solde") =>
        new(accountId, date ?? Today, Money.FromCents(observed), description, reason, note);

    private static Money Balance(OperationsDatabase db, long accountId)
    {
        var account = db.Accounts.GetAccount(accountId)!;
        return BalanceCalculator.RealBalance(account.InitialBalance, accountId, db.Operations.GetOperations(), Today);
    }

    [Fact]
    public void Creer_un_ajustement_calcule_l_ecart_et_conserve_le_solde_constate()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);

        var result = db.Operations.CreateAdjustment(Request(account.Id, 115000, reason: "Tickets oubliés", note: "n"), Today);

        Assert.True(result.IsSaved);
        var saved = db.Operations.GetOperation(result.Operation!.Id)!;
        Assert.Equal(OperationType.Adjustment, saved.Type);
        Assert.Equal(Money.FromCents(-5000), saved.Amount);
        Assert.Equal(Money.FromCents(115000), saved.ObservedBalance);
        Assert.Equal("Tickets oubliés", saved.Reason);
        Assert.Equal("n", saved.Note);
        Assert.Null(saved.CategoryId);
        Assert.Null(saved.DestinationAccountId);
        Assert.Equal(Today, saved.CreatedOn);
        Assert.Equal(Money.FromCents(115000), Balance(db, account.Id));
        Assert.Equal(Money.FromCents(120000), db.Accounts.GetAccount(account.Id)!.InitialBalance);
    }

    [Fact]
    public void L_ecart_tient_compte_des_operations_jusqu_a_la_date_et_pas_apres()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 100000);
        db.SaveExpense(account.Id, 10000, date: Today.AddDays(-10));
        db.SaveExpense(account.Id, 30000, date: Today.AddDays(-1));

        var result = db.Operations.CreateAdjustment(Request(account.Id, 95000, Today.AddDays(-5)), Today);

        Assert.Equal(Money.FromCents(5000), result.Operation!.Amount);
        // Le solde d'aujourd'hui change aussi : 100000 − 10000 − 30000 + 5000.
        Assert.Equal(Money.FromCents(65000), Balance(db, account.Id));
    }

    [Fact]
    public void Deux_ajustements_le_meme_jour_se_cumulent()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);

        db.Operations.CreateAdjustment(Request(account.Id, 115000), Today);
        var second = db.Operations.CreateAdjustment(Request(account.Id, 110000), Today);

        Assert.Equal(Money.FromCents(-5000), second.Operation!.Amount);
        Assert.Equal(Money.FromCents(110000), Balance(db, account.Id));
    }

    [Fact]
    public void Un_ecart_nul_est_refuse_et_rien_n_est_ecrit()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);

        var result = db.Operations.CreateAdjustment(Request(account.Id, 120000), Today);

        Assert.Equal(OperationSaveStatus.Invalid, result.Status);
        Assert.Equal([OperationError.AdjustmentAmountZero], result.Errors);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Une_date_future_est_refusee()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);

        var result = db.Operations.CreateAdjustment(Request(account.Id, 100000, Today.AddDays(1)), Today);

        Assert.Equal(OperationSaveStatus.Invalid, result.Status);
        Assert.Contains(OperationError.AdjustmentDateInFuture, result.Errors);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Un_compte_archive_ou_inconnu_est_refuse()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        db.Accounts.Archive(account.Id);

        Assert.Contains(OperationError.AccountArchived, db.Operations.CreateAdjustment(Request(account.Id, 1), Today).Errors);
        Assert.Equal([OperationError.AccountMissing], db.Operations.CreateAdjustment(Request(9999, 1), Today).Errors);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Une_description_vide_et_un_motif_trop_long_sont_refuses()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);

        var result = db.Operations.CreateAdjustment(
            Request(account.Id, 100000, reason: new string('m', OperationLimits.ReasonMaxLength + 1), description: ""), Today);

        Assert.Contains(OperationError.DescriptionEmpty, result.Errors);
        Assert.Contains(OperationError.ReasonTooLong, result.Errors);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void Un_solde_constaste_negatif_est_accepte_par_le_depot()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 1000);

        var result = db.Operations.CreateAdjustment(Request(account.Id, -5000), Today);

        Assert.True(result.IsSaved);
        Assert.Equal(Money.FromCents(-5000), Balance(db, account.Id));
    }

    [Fact]
    public void Un_ecart_hors_capacite_est_refuse_explicitement()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", long.MaxValue);

        var result = db.Operations.CreateAdjustment(Request(account.Id, long.MinValue), Today);

        Assert.Equal(OperationSaveStatus.BalanceOverflow, result.Status);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public void L_apercu_ne_ecrit_rien_et_annonce_le_meme_ecart_que_la_creation()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);

        var preview = db.Operations.PreviewAdjustment(null, Request(account.Id, 115000), Today);

        Assert.Equal(AdjustmentPreviewStatus.Ready, preview.Status);
        Assert.Equal(Money.FromCents(120000), preview.Plan!.BalanceBefore);
        Assert.Equal(Money.FromCents(-5000), preview.Plan.Amount);
        Assert.False(preview.Plan.RequiresConfirmation);
        Assert.Empty(db.Operations.GetOperations());

        var created = db.Operations.CreateAdjustment(Request(account.Id, 115000), Today);
        Assert.Equal(preview.Plan.Amount, created.Operation!.Amount);
    }

    [Fact]
    public void L_apercu_demande_la_confirmation_quand_le_solde_devient_negatif()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 5000);

        Assert.True(db.Operations.PreviewAdjustment(null, Request(account.Id, -1), Today).Plan!.RequiresConfirmation);
        Assert.False(db.Operations.PreviewAdjustment(null, Request(account.Id, 0), Today).Plan!.RequiresConfirmation);
    }

    [Fact]
    public void L_apercu_signale_un_compte_inconnu_un_ajustement_inconnu_et_un_depassement()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", long.MaxValue);
        var expense = db.SaveExpense(account.Id, 1);

        Assert.Equal(AdjustmentPreviewStatus.AccountMissing, db.Operations.PreviewAdjustment(null, Request(9999, 0), Today).Status);
        Assert.Equal(AdjustmentPreviewStatus.NotFound, db.Operations.PreviewAdjustment(12345, Request(account.Id, 0), Today).Status);
        Assert.Equal(AdjustmentPreviewStatus.NotFound, db.Operations.PreviewAdjustment(expense.Id, Request(account.Id, 0), Today).Status);
        Assert.Equal(AdjustmentPreviewStatus.Overflow, db.Operations.PreviewAdjustment(null, Request(account.Id, long.MinValue), Today).Status);
    }

    [Fact]
    public void Modifier_seulement_le_motif_conserve_le_montant_meme_si_une_operation_anterieure_a_change()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(Request(account.Id, 115000), Today).Operation!;
        db.SaveExpense(account.Id, 20000, date: Today.AddDays(-3));

        var result = db.Operations.UpdateAdjustment(adjustment.Id, Request(account.Id, 115000, reason: "Nouveau motif"), Today.AddDays(1));

        Assert.True(result.IsSaved);
        var saved = db.Operations.GetOperation(adjustment.Id)!;
        Assert.Equal(Money.FromCents(-5000), saved.Amount);
        Assert.Equal("Nouveau motif", saved.Reason);
        Assert.Equal(Today.AddDays(1), saved.ModifiedOn);
        Assert.Equal(adjustment.CreatedOn, saved.CreatedOn);
    }

    [Fact]
    public void Modifier_le_solde_constate_recalcule_l_ecart_sans_compter_l_ajustement_lui_meme()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(Request(account.Id, 115000), Today).Operation!;

        var result = db.Operations.UpdateAdjustment(adjustment.Id, Request(account.Id, 100000), Today);

        Assert.Equal(Money.FromCents(-20000), result.Operation!.Amount);
        Assert.Equal(Money.FromCents(100000), result.Operation.ObservedBalance);
        Assert.Equal(Money.FromCents(100000), Balance(db, account.Id));
    }

    [Fact]
    public void Modifier_la_date_ou_le_compte_recalcule_l_ecart()
    {
        using var db = new OperationsDatabase();
        var first = db.NewAccount("Courant", 120000);
        var second = db.NewAccount("Livret", 50000);
        var adjustment = db.Operations.CreateAdjustment(Request(first.Id, 115000), Today).Operation!;

        var moved = db.Operations.UpdateAdjustment(adjustment.Id, Request(second.Id, 115000), Today);

        Assert.Equal(second.Id, moved.Operation!.AccountId);
        Assert.Equal(Money.FromCents(65000), moved.Operation.Amount);
        Assert.Equal(Money.FromCents(120000), Balance(db, first.Id));
    }

    [Fact]
    public void Un_ajustement_dont_le_compte_est_archive_est_verrouille()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(Request(account.Id, 115000), Today).Operation!;
        db.Accounts.Archive(account.Id);

        var result = db.Operations.UpdateAdjustment(adjustment.Id, Request(account.Id, 100000), Today);

        Assert.Equal(OperationSaveStatus.AccountArchived, result.Status);
        Assert.Equal(adjustment, db.Operations.GetOperation(adjustment.Id));
    }

    [Fact]
    public void La_modification_refuse_une_operation_inconnue_ou_qui_n_est_pas_un_ajustement()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var expense = db.SaveExpense(account.Id);

        Assert.Equal(OperationSaveStatus.NotFound, db.Operations.UpdateAdjustment(9999, Request(account.Id, 1), Today).Status);
        Assert.Equal(OperationSaveStatus.TypeChangeRefused, db.Operations.UpdateAdjustment(expense.Id, Request(account.Id, 1), Today).Status);
        Assert.Equal(expense, db.Operations.GetOperation(expense.Id));
    }

    [Fact]
    public void Une_modification_invalide_ne_change_rien()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var adjustment = db.Operations.CreateAdjustment(Request(account.Id, 115000), Today).Operation!;

        var result = db.Operations.UpdateAdjustment(adjustment.Id, Request(account.Id, 100000, Today.AddDays(2)), Today);

        Assert.Equal(OperationSaveStatus.Invalid, result.Status);
        Assert.Equal(adjustment, db.Operations.GetOperation(adjustment.Id));
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        using var db = new OperationsDatabase();

        Assert.Throws<ArgumentNullException>(() => db.Operations.CreateAdjustment(null!, Today));
        Assert.Throws<ArgumentNullException>(() => db.Operations.UpdateAdjustment(1, null!, Today));
        Assert.Throws<ArgumentNullException>(() => db.Operations.PreviewAdjustment(null, null!, Today));
    }
}
