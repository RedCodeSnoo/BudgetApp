using BudgetApp.Core.Accounts;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le verrou d'une opération par un compte archivé (§7.4) : ni modifiable ni supprimable tant que le compte est archivé ;
// un virement est verrouillé dès que l'un de ses deux comptes est archivé ; un compte absent ne verrouille rien.
public class OperationLockTests
{
    private static readonly IReadOnlyDictionary<long, AccountState> Accounts = new Dictionary<long, AccountState>
    {
        [1] = AccountState.Active,
        [2] = AccountState.Active,
        [3] = AccountState.Archived,
    };

    [Theory]
    [InlineData(OperationType.Expense)]
    [InlineData(OperationType.Income)]
    [InlineData(OperationType.Adjustment)]
    public void Une_operation_d_un_compte_archive_est_verrouillee(OperationType type)
    {
        Assert.True(OperationLock.IsLockedByArchivedAccount(Operation(1, type, accountId: 3), Accounts));
        Assert.False(OperationLock.IsLockedByArchivedAccount(Operation(1, type, accountId: 1), Accounts));
    }

    [Fact]
    public void Un_virement_est_verrouille_si_l_un_de_ses_comptes_est_archive()
    {
        Assert.True(OperationLock.IsLockedByArchivedAccount(Transfer(1, 3, 1), Accounts));
        Assert.True(OperationLock.IsLockedByArchivedAccount(Transfer(1, 1, 3), Accounts));
        Assert.True(OperationLock.IsLockedByArchivedAccount(Transfer(1, 3, 3), Accounts));
        Assert.False(OperationLock.IsLockedByArchivedAccount(Transfer(1, 1, 2), Accounts));
    }

    [Fact]
    public void Un_virement_dont_un_compte_est_supprime_n_est_verrouille_que_par_le_compte_restant()
    {
        var received = Operation(1, OperationType.Transfer, accountId: null, destinationAccountId: 3, mark: DeletedAccountMark.SourceDeleted);
        var sent = Operation(2, OperationType.Transfer, accountId: 1, destinationAccountId: null, mark: DeletedAccountMark.DestinationDeleted);

        Assert.True(OperationLock.IsLockedByArchivedAccount(received, Accounts));
        Assert.False(OperationLock.IsLockedByArchivedAccount(sent, Accounts));
    }

    [Fact]
    public void Un_compte_inconnu_ne_verrouille_rien_et_la_reactivation_deverrouille()
    {
        Assert.False(OperationLock.IsLockedByArchivedAccount(Operation(1, accountId: 99), Accounts));

        var reactivated = new Dictionary<long, AccountState> { [3] = AccountState.Active };
        Assert.False(OperationLock.IsLockedByArchivedAccount(Operation(1, accountId: 3), reactivated));
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => OperationLock.IsLockedByArchivedAccount(null!, Accounts));
        Assert.Throws<ArgumentNullException>(() => OperationLock.IsLockedByArchivedAccount(Operation(1), null!));
    }
}
