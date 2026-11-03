using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Accounts;

/// <summary>Détermine l'alerte d'un compte à partir de son solde réel et de sa limite de découvert (§7.2).</summary>
public static class AccountAlerts
{
    /// <summary>
    /// Sans limite définie, un solde négatif donne seulement <see cref="AccountAlert.NegativeBalance"/>.
    /// Avec une limite, le dépassement est strict : une limite de 200 € autorise −200 €, et −200,01 € la dépasse.
    /// Avec une limite à zéro, tout solde négatif la dépasse.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">La limite est négative.</exception>
    public static AccountAlert Evaluate(Money balance, Money? overdraftLimit)
    {
        if (overdraftLimit is { Sign: < 0 })
            throw new ArgumentOutOfRangeException(nameof(overdraftLimit), "La limite de découvert doit être positive ou nulle.");

        if (balance.Sign >= 0)
            return AccountAlert.None;

        if (overdraftLimit is null)
            return AccountAlert.NegativeBalance;

        // Le solde est négatif et la limite positive ou nulle : leur somme ne peut pas dépasser la capacité de l'entier.
        // La limite est dépassée si, et seulement si, solde + limite < 0.
        return (balance + overdraftLimit.Value).Sign < 0 ? AccountAlert.OverdraftExceeded : AccountAlert.NegativeBalance;
    }
}
