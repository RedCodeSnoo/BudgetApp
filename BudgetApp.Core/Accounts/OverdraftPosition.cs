using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Accounts;

/// <summary>
/// Position du solde d'un compte par rapport à sa limite de découvert (§7.2) : découvert utilisé, découvert restant,
/// dépassement. Les trois montants sont positifs ou nuls ; au plus un de « restant » et « dépassement » est non nul.
/// </summary>
/// <param name="Used">Découvert utilisé : l'opposé du solde s'il est négatif, sinon zéro.</param>
/// <param name="Remaining">Découvert encore disponible : limite moins découvert utilisé, ou zéro si la limite est dépassée.</param>
/// <param name="Exceeded">Dépassement de la limite : découvert utilisé moins limite, ou zéro si la limite n'est pas dépassée.</param>
public readonly record struct OverdraftPosition(Money Used, Money Remaining, Money Exceeded)
{
    /// <summary>
    /// Calcule la position pour un solde et une limite positive ou nulle.
    /// Le dépassement est strict : un découvert utilisé égal à la limite laisse zéro de restant et zéro de dépassement.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">La limite est négative.</exception>
    /// <exception cref="OverflowException">Le solde est le plus petit montant possible, dont l'opposé n'existe pas.</exception>
    public static OverdraftPosition Of(Money balance, Money limit)
    {
        if (limit.Sign < 0)
            throw new ArgumentOutOfRangeException(nameof(limit), "La limite de découvert doit être positive ou nulle.");

        var used = balance.Sign < 0 ? balance.Negate() : Money.Zero;

        // Découvert utilisé et limite sont positifs ou nuls : leur différence ne peut pas dépasser la capacité de l'entier.
        return used > limit
            ? new OverdraftPosition(used, Money.Zero, used - limit)
            : new OverdraftPosition(used, limit - used, Money.Zero);
    }
}
