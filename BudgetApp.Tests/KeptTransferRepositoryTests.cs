using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la modification d'un virement conservé après la suppression d'un compte (version 2.10) : seules la date, le montant, la description
// et la note changent ; comptes, mention et date de création restent ; refus hors du cas prévu ; verrou du compte restant archivé ; atomicité.
public class KeptTransferRepositoryTests
{
    private static readonly DateOnly Later = Today.AddDays(3);

    private static KeptTransferInput Input(string description = "Corrigé", long cents = 7500, string? note = "n", DateOnly? date = null) =>
        new(date ?? new DateOnly(2026, 10, 20), description, Money.FromCents(cents), note);

    /// <summary>Un virement du compte A vers le compte B ; l'un des deux est ensuite supprimé.</summary>
    private static (Operation Kept, long RemainingId) KeptTransfer(OperationsDatabase db, bool deleteDestination)
    {
        var a = db.NewAccount("A", 100000);
        var b = db.NewAccount("B", 50000);
        var transfer = db.SaveTransfer(a.Id, b.Id, 20000, new DateOnly(2026, 10, 1));
        Assert.True(db.Accounts.DeleteAccount(deleteDestination ? b.Id : a.Id));
        return (db.Operations.GetOperation(transfer.Id)!, deleteDestination ? a.Id : b.Id);
    }

    [Theory]
    [InlineData(true, DeletedAccountMark.DestinationDeleted)]
    [InlineData(false, DeletedAccountMark.SourceDeleted)]
    public void Les_quatre_champs_changent_et_le_reste_est_conserve(bool deleteDestination, DeletedAccountMark mark)
    {
        using var db = new OperationsDatabase();
        var (kept, remaining) = KeptTransfer(db, deleteDestination);

        var result = db.Operations.UpdateKeptTransfer(kept.Id, Input(), Later);

        Assert.True(result.IsSaved);
        var saved = db.Operations.GetOperation(kept.Id)!;
        Assert.Equal(new DateOnly(2026, 10, 20), saved.Date);
        Assert.Equal("Corrigé", saved.Description);
        Assert.Equal(Money.FromCents(7500), saved.Amount);
        Assert.Equal("n", saved.Note);
        Assert.Equal(Later, saved.ModifiedOn);
        Assert.Equal(kept.CreatedOn, saved.CreatedOn);
        Assert.Equal(mark, saved.DeletedMark);
        Assert.Equal(kept.AccountId, saved.AccountId);
        Assert.Equal(kept.DestinationAccountId, saved.DestinationAccountId);
        Assert.Equal(OperationType.Transfer, saved.Type);
        Assert.Equal(remaining, saved.AccountId ?? saved.DestinationAccountId);
        Assert.Equal(saved, result.Operation);
    }

    [Fact]
    public void Le_solde_du_compte_restant_suit_le_nouveau_montant()
    {
        using var db = new OperationsDatabase();
        var (kept, remainingId) = KeptTransfer(db, deleteDestination: true);
        var account = db.Accounts.GetAccount(remainingId)!;
        var before = BalanceCalculator.RealBalance(account.InitialBalance, account.Id, db.Operations.GetOperations(), Today);

        db.Operations.UpdateKeptTransfer(kept.Id, Input(cents: 30000, date: new DateOnly(2026, 10, 1)), Today);

        var after = BalanceCalculator.RealBalance(account.InitialBalance, account.Id, db.Operations.GetOperations(), Today);
        Assert.Equal(Money.FromCents(80000), before);
        Assert.Equal(Money.FromCents(70000), after);
    }

    [Fact]
    public void Une_saisie_invalide_ne_change_rien()
    {
        using var db = new OperationsDatabase();
        var (kept, _) = KeptTransfer(db, deleteDestination: true);

        var result = db.Operations.UpdateKeptTransfer(kept.Id, Input(description: "", cents: 0), Later);

        Assert.Equal(OperationSaveStatus.Invalid, result.Status);
        Assert.Equal([OperationError.DescriptionEmpty, OperationError.AmountNotPositive], result.Errors);
        Assert.Equal(kept, db.Operations.GetOperation(kept.Id));
    }

    [Fact]
    public void Une_operation_inconnue_est_introuvable()
    {
        using var db = new OperationsDatabase();

        Assert.Equal(OperationSaveStatus.NotFound, db.Operations.UpdateKeptTransfer(999, Input(), Today).Status);
    }

    [Fact]
    public void Un_virement_complet_une_depense_et_un_ajustement_ne_sont_pas_des_virements_conserves()
    {
        using var db = new OperationsDatabase();
        var a = db.NewAccount("A");
        var b = db.NewAccount("B");
        var transfer = db.SaveTransfer(a.Id, b.Id);
        var expense = db.SaveExpense(a.Id);
        var adjustment = db.SaveAdjustment(a.Id);

        foreach (var operation in new[] { transfer, expense, adjustment })
        {
            Assert.Equal(OperationSaveStatus.NotAKeptTransfer, db.Operations.UpdateKeptTransfer(operation.Id, Input(), Today).Status);
            Assert.Equal(operation, db.Operations.GetOperation(operation.Id));
        }
    }

    [Fact]
    public void Si_le_compte_restant_est_archive_le_virement_est_verrouille()
    {
        using var db = new OperationsDatabase();
        var (kept, remainingId) = KeptTransfer(db, deleteDestination: true);
        db.Accounts.Archive(remainingId);

        var result = db.Operations.UpdateKeptTransfer(kept.Id, Input(), Today);

        Assert.Equal(OperationSaveStatus.AccountArchived, result.Status);
        Assert.Equal(kept, db.Operations.GetOperation(kept.Id));
    }

    [Fact]
    public void Apres_reactivation_du_compte_la_modification_redevient_possible()
    {
        using var db = new OperationsDatabase();
        var (kept, remainingId) = KeptTransfer(db, deleteDestination: false);
        db.Accounts.Archive(remainingId);
        db.Accounts.Reactivate(remainingId);

        Assert.True(db.Operations.UpdateKeptTransfer(kept.Id, Input(), Today).IsSaved);
    }

    [Fact]
    public void La_modification_generale_refuse_toujours_un_virement_conserve()
    {
        using var db = new OperationsDatabase();
        var (kept, remainingId) = KeptTransfer(db, deleteDestination: true);

        var result = db.Operations.UpdateOperation(kept.Id, Input(OperationType.Transfer, "x", 100, remainingId), Today);

        Assert.Equal(OperationSaveStatus.CounterpartAccountDeleted, result.Status);
        Assert.Equal(kept, db.Operations.GetOperation(kept.Id));
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        using var db = new OperationsDatabase();

        Assert.Throws<ArgumentNullException>(() => db.Operations.UpdateKeptTransfer(1, null!, Today));
    }

    private static OperationInput Input(OperationType type, string description, long cents, long accountId) =>
        OperationTestData.Input(type, description, cents, null, accountId);
}
