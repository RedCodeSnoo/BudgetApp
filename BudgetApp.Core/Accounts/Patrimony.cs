using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Accounts;

/// <summary>Patrimoine total : somme des soldes réels des comptes actifs uniquement (§7, version 2.6).</summary>
public static class Patrimony
{
    /// <summary>
    /// Additionne les soldes des comptes actifs, négatifs compris ; les comptes archivés sont exclus.
    /// Le calcul est exact et ne dépend pas de l'ordre des comptes.
    /// </summary>
    /// <exception cref="OverflowException">Le total dépasse la capacité de l'entier 64 bits (erreur explicite, jamais de dépassement silencieux).</exception>
    public static Money Total(IEnumerable<(AccountState State, Money Balance)> accounts)
    {
        ArgumentNullException.ThrowIfNull(accounts);

        Int128 sum = 0;
        foreach (var (state, balance) in accounts)
        {
            if (state == AccountState.Active)
                sum += balance.Cents;
        }

        if (sum > long.MaxValue || sum < long.MinValue)
            throw new OverflowException("Le patrimoine total dépasse la capacité de l'entier 64 bits.");

        return Money.FromCents((long)sum);
    }
}
