using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les nombres affichés dans la confirmation de suppression d'un compte : ils doivent coïncider avec ce que
// AccountDeletionRule fera réellement (opérations propres supprimées, virements conservés, virement orphelin supprimé).
public class AccountDeletionSummaryTests
{
    [Fact]
    public void Un_compte_sans_operation_n_a_rien_a_signaler()
    {
        var summary = AccountDeletionSummary.Of(1, []);

        Assert.Equal(new AccountDeletionSummary(0, 0), summary);
        Assert.False(summary.HasOperations);
    }

    [Fact]
    public void Les_operations_propres_sont_comptees_comme_supprimees()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Expense, accountId: 1),
            Operation(2, OperationType.Income, accountId: 1),
            Operation(3, OperationType.Adjustment, accountId: 1),
            Operation(4, OperationType.Expense, accountId: 2),
        };

        var summary = AccountDeletionSummary.Of(1, operations);

        Assert.Equal(3, summary.DeletedCount);
        Assert.Equal(0, summary.KeptTransferCount);
        Assert.True(summary.HasOperations);
    }

    [Fact]
    public void Un_virement_envoye_ou_recu_est_compte_comme_conserve()
    {
        var operations = new[] { Transfer(1, 1, 2), Transfer(2, 2, 1), Transfer(3, 2, 3) };

        var summary = AccountDeletionSummary.Of(1, operations);

        Assert.Equal(0, summary.DeletedCount);
        Assert.Equal(2, summary.KeptTransferCount);
        Assert.True(summary.HasOperations);
    }

    [Fact]
    public void Un_virement_dont_l_autre_compte_est_deja_supprime_disparait_avec_le_compte()
    {
        var orphan = Operation(1, OperationType.Transfer, accountId: 1, destinationAccountId: null, mark: DeletedAccountMark.DestinationDeleted);

        var summary = AccountDeletionSummary.Of(1, [orphan]);

        Assert.Equal(1, summary.DeletedCount);
        Assert.Equal(0, summary.KeptTransferCount);
    }

    [Fact]
    public void Le_resume_coincide_avec_la_regle_de_suppression_pour_chaque_operation()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Expense, accountId: 1),
            Transfer(2, 1, 2),
            Transfer(3, 3, 1),
            Transfer(4, 2, 3),
            Operation(5, OperationType.Transfer, accountId: 1, destinationAccountId: null, mark: DeletedAccountMark.DestinationDeleted),
        };

        var summary = AccountDeletionSummary.Of(1, operations);

        Assert.Equal(operations.Count(o => AccountDeletionRule.EffectOn(o, 1) == AccountDeletionEffect.Delete), summary.DeletedCount);
        Assert.Equal(operations.Count(o => AccountDeletionRule.EffectOn(o, 1) == AccountDeletionEffect.Keep), summary.KeptTransferCount);
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => AccountDeletionSummary.Of(1, null!));
    }
}
