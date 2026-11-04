using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Calcul d'un ajustement de solde (§8.4, point 32 du §28, version 2.9) : l'utilisateur saisit le solde réel constaté, l'application calcule
/// l'écart par rapport au solde du compte <b>à la date de l'ajustement</b>. Exemple : solde affiché 1 200 €, solde constaté 1 150 € : écart de −50 €.
/// </summary>
public static class AdjustmentCalculator
{
    /// <summary>Écart à enregistrer : solde constaté moins solde du compte à la date de l'ajustement.</summary>
    /// <exception cref="OverflowException">L'écart dépasse la capacité de l'entier 64 bits.</exception>
    public static Money Difference(Money observedBalance, Money balanceAtDate) => observedBalance - balanceAtDate;
}

/// <summary>
/// Confirmation avant l'enregistrement d'un ajustement qui rend le solde négatif (§7.2, §8.4, point 32(c) du §28, version 2.9) :
/// elle s'applique aussi à la modification d'un ajustement. L'ajustement n'est jamais refusé pour cette seule raison.
/// </summary>
public static class AdjustmentConfirmation
{
    /// <param name="realBalanceAfter">Solde réel du compte une fois l'ajustement pris en compte (créé ou modifié).</param>
    public static bool IsRequired(Money realBalanceAfter) => realBalanceAfter.Sign < 0;
}
