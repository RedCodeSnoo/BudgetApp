using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Calcul des soldes d'un compte (§7, §8, point 37 du §28 : tous les soldes sont calculés par <c>Core</c>, sans agrégation SQL).
/// Le solde est le solde initial plus l'effet de chaque opération du compte : une dépense diminue, un revenu augmente, un virement diminue
/// le compte source et augmente le compte destinataire, un ajustement ajoute son montant signé. Le calcul est exact (accumulateur
/// <see cref="Int128"/>), indépendant de l'ordre des opérations, et lève une erreur explicite en cas de dépassement de capacité.
/// </summary>
public static class BalanceCalculator
{
    /// <summary>
    /// Solde réel du jour : solde initial plus les seules opérations <b>effectives</b> (date antérieure ou égale à <paramref name="today"/>).
    /// Les opérations prévues (datées dans le futur) n'y figurent jamais (§6.3).
    /// </summary>
    /// <exception cref="OverflowException">Le solde dépasse la capacité de l'entier 64 bits.</exception>
    public static Money RealBalance(Money initialBalance, long accountId, IEnumerable<Operation> operations, DateOnly today) =>
        BalanceAt(initialBalance, accountId, operations, today);

    /// <summary>
    /// Solde à une date : solde initial plus les opérations dont la date est antérieure ou égale à <paramref name="date"/>.
    /// Avec une date future, il inclut les opérations prévues jusqu'à cette date ; ce n'est alors pas le solde réel.
    /// </summary>
    /// <exception cref="OverflowException">Le solde dépasse la capacité de l'entier 64 bits.</exception>
    public static Money BalanceAt(Money initialBalance, long accountId, IEnumerable<Operation> operations, DateOnly date)
    {
        ArgumentNullException.ThrowIfNull(operations);

        Int128 sum = initialBalance.Cents;
        foreach (var operation in operations)
        {
            if (operation.Date <= date)
                sum += Effect(operation, accountId);
        }

        if (sum > long.MaxValue || sum < long.MinValue)
            throw new OverflowException("Le solde du compte dépasse la capacité de l'entier 64 bits.");

        return Money.FromCents((long)sum);
    }

    // Effet d'une opération sur le solde d'un compte, en centimes exacts (un virement peut compter pour la source et pour la destination).
    private static Int128 Effect(Operation operation, long accountId)
    {
        Int128 effect = 0;
        var amount = (Int128)operation.Amount.Cents;

        switch (operation.Type)
        {
            case OperationType.Expense:
                if (operation.AccountId == accountId)
                    effect -= amount;
                break;
            case OperationType.Income:
                if (operation.AccountId == accountId)
                    effect += amount;
                break;
            case OperationType.Adjustment:
                if (operation.AccountId == accountId)
                    effect += amount;
                break;
            case OperationType.Transfer:
                if (operation.AccountId == accountId)
                    effect -= amount;
                if (operation.DestinationAccountId == accountId)
                    effect += amount;
                break;
        }

        return effect;
    }
}
