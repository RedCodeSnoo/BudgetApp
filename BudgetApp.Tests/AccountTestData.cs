using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Fabrique de comptes pour les tests : valeurs par défaut valides, seul ce qui compte pour le test est précisé.
internal static class AccountTestData
{
    public static Account Account(
        long id,
        string name,
        long typeId = 1,
        AccountState state = AccountState.Active,
        long initialBalanceCents = 0)
    {
        return new Account(
            id,
            name,
            typeId,
            Money.FromCents(initialBalanceCents),
            new DateOnly(2026, 1, 15),
            state,
            AccountColors.Default,
            null,
            null);
    }
}
