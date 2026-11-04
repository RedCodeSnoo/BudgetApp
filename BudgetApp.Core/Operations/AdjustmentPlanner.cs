using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Saisie d'un ajustement de solde : l'utilisateur donne le solde réellement constaté, pas l'écart (point 23 du §28). L'écart est calculé
/// par <see cref="AdjustmentPlanner"/>.
/// </summary>
public sealed record AdjustmentRequest(long AccountId, DateOnly Date, Money ObservedBalance, string? Description, string? Reason, string? Note);

/// <summary>Ce qu'un ajustement ferait au compte, calculé sans rien enregistrer.</summary>
/// <param name="BalanceBefore">Solde du compte à la date de l'ajustement, sans compter l'ajustement lui-même.</param>
/// <param name="Amount">Écart enregistré : solde constaté moins <paramref name="BalanceBefore"/>, ou montant conservé (voir <paramref name="IsAmountKept"/>).</param>
/// <param name="RealBalanceAfter">Solde réel du compte aujourd'hui une fois l'ajustement pris en compte.</param>
/// <param name="IsAmountKept">Vrai quand le montant d'un ajustement existant est conservé tel quel, sans recalcul.</param>
public sealed record AdjustmentPlan(Money BalanceBefore, Money Amount, Money RealBalanceAfter, bool IsAmountKept)
{
    /// <summary>L'ajustement rend le solde réel négatif : une confirmation est demandée avant l'enregistrement (§7.2, point 32(c)).</summary>
    public bool RequiresConfirmation => AdjustmentConfirmation.IsRequired(RealBalanceAfter);
}

/// <summary>
/// Calcul d'un ajustement de solde (§8.4, points 23 et 32 du §28) : l'écart est le solde constaté moins le solde du compte à la date de
/// l'ajustement, calculé par <see cref="BalanceCalculator"/> sur les autres opérations. À la modification d'un ajustement, son propre montant
/// n'entre pas dans le solde de référence ; et si la date, le compte et le solde constaté ne changent pas, le montant existant est conservé :
/// il n'est jamais recalculé silencieusement (point 32(e)).
/// </summary>
public static class AdjustmentPlanner
{
    /// <param name="initialBalance">Solde initial du compte de l'ajustement.</param>
    /// <param name="operations">Les opérations connues (celles d'autres comptes sont ignorées par le calcul du solde).</param>
    /// <param name="current">L'ajustement modifié, ou <c>null</c> pour une création.</param>
    /// <param name="today">Date du jour, fournie par l'appelant.</param>
    /// <exception cref="OverflowException">Un solde ou l'écart dépasse la capacité de l'entier 64 bits.</exception>
    public static AdjustmentPlan Plan(
        Money initialBalance,
        IEnumerable<Operation> operations,
        Operation? current,
        AdjustmentRequest request,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(request);

        var others = current is null ? operations.ToList() : operations.Where(operation => operation.Id != current.Id).ToList();
        var balanceBefore = BalanceCalculator.BalanceAt(initialBalance, request.AccountId, others, request.Date);

        var keep = current is { Type: OperationType.Adjustment }
            && current.AccountId == request.AccountId
            && current.Date == request.Date
            && current.ObservedBalance is { } observed
            && observed == request.ObservedBalance;

        var amount = keep ? current!.Amount : AdjustmentCalculator.Difference(request.ObservedBalance, balanceBefore);

        // Solde réel d'aujourd'hui, ajustement compris : le montant compte à partir de sa date (jamais dans le futur pour un ajustement valide).
        var realBefore = BalanceCalculator.RealBalance(initialBalance, request.AccountId, others, today);
        var realAfter = request.Date <= today ? realBefore + amount : realBefore;

        return new AdjustmentPlan(balanceBefore, amount, realAfter, keep);
    }
}
