using BudgetApp.Core.Accounts;

namespace BudgetApp.Tests;

// Protège la règle du solde initial (§7, version 2.7) : modifiable tant qu'aucune opération n'existe sur le compte,
// et pas tant que le compte est archivé. La vérification en base est prévue en phase 7.
public class InitialBalanceRuleTests
{
    [Theory]
    [InlineData(AccountState.Active, false, true)]
    [InlineData(AccountState.Active, true, false)]
    [InlineData(AccountState.Archived, false, false)]
    [InlineData(AccountState.Archived, true, false)]
    public void Le_solde_initial_n_est_modifiable_que_pour_un_compte_actif_sans_operation(AccountState state, bool hasOperations, bool expected)
    {
        Assert.Equal(expected, InitialBalanceRule.CanEdit(state, hasOperations));
    }
}
