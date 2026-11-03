namespace BudgetApp.Core.Accounts;

/// <summary>
/// Règle de modification du solde initial (§7, version 2.7) : modifiable tant qu'aucune opération n'existe sur le compte
/// et tant que le compte n'est pas archivé. Dès qu'une opération existe, toute correction passe par un ajustement.
/// En phase 5 aucune opération n'existe ; la vérification en base se fera en phase 7, dans la même transaction que la modification.
/// </summary>
public static class InitialBalanceRule
{
    public static bool CanEdit(AccountState state, bool hasOperations) => state == AccountState.Active && !hasOperations;
}
