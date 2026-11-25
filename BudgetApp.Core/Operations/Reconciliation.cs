using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// État d'un rapprochement bancaire : solde pointé (solde initial du compte et opérations pointées), solde du relevé saisi, écart entre les deux
/// et nombre d'opérations effectives non pointées jusqu'à la date du relevé.
/// </summary>
public sealed record ReconciliationStatus(Money ClearedBalance, Money StatementBalance, Money Gap, int UncheckedCount)
{
    /// <summary>Le compte est rapproché quand l'écart est exactement nul (au centime près).</summary>
    public bool IsBalanced => Gap.Sign == 0;
}

/// <summary>
/// Pointage et rapprochement (demande de l'utilisateur du 2026-11-25). Pointer une opération, c'est indiquer qu'on l'a vue sur le relevé de la banque ;
/// le solde pointé doit alors être égal au solde du relevé. Le pointage ne change aucun solde de l'application (réel ou prévisionnel).
/// </summary>
public static class Reconciliation
{
    /// <summary>
    /// Solde pointé du compte : solde initial plus l'effet des opérations pointées qui concernent le compte, quelle que soit leur date (une opération
    /// pointée est par définition passée à la banque). Un virement compte pour la source (sortie) et pour la destination (entrée).
    /// </summary>
    public static Money ClearedBalance(Money initialBalance, long accountId, IEnumerable<Operation> operations, IReadOnlySet<long> checkedIds)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(checkedIds);
        return BalanceCalculator.BalanceAt(initialBalance, accountId, operations.Where(o => checkedIds.Contains(o.Id)), DateOnly.MaxValue);
    }

    public static ReconciliationStatus Evaluate(
        Money initialBalance, long accountId, IReadOnlyList<Operation> operations, IReadOnlySet<long> checkedIds, DateOnly statementDate, Money statementBalance)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(checkedIds);
        var cleared = ClearedBalance(initialBalance, accountId, operations, checkedIds);
        var unchecked_ = operations.Count(o => Concerns(o, accountId) && o.Date <= statementDate && !checkedIds.Contains(o.Id));
        return new ReconciliationStatus(cleared, statementBalance, statementBalance - cleared, unchecked_);
    }

    /// <summary>Vrai si l'opération modifie le solde du compte (un virement d'un compte vers lui-même n'existe pas : il est refusé à la saisie).</summary>
    public static bool Concerns(Operation operation, long accountId)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return operation.AccountId == accountId || (operation.Type == OperationType.Transfer && operation.DestinationAccountId == accountId);
    }
}
