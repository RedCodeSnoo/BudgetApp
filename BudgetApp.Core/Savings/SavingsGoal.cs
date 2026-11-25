using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Savings;

/// <summary>Objectif d'épargne lié à un compte (demande de l'utilisateur du 2026-11-25) : atteindre un montant, éventuellement avant une date.</summary>
public sealed record SavingsGoal(long Id, string Name, long AccountId, Money Target, DateOnly? TargetDate, DateOnly CreatedOn);

public sealed record SavingsGoalInput(string? Name, long AccountId, Money Target, DateOnly? TargetDate);

public enum SavingsGoalError
{
    NameEmpty,
    NameTooLong,
    NameInvalid,
    TargetNotPositive,
    TargetDateNotFuture,
    AccountMissing,
    AccountArchived,
}

public sealed record SavingsGoalValidation(IReadOnlyList<SavingsGoalError> Errors, SavingsGoalInput? Valid)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Avancement d'un objectif : solde actuel du compte, pourcentage atteint (dixièmes, plafonné à 100 %), reste à épargner, mois restants avant la
/// date, versement mensuel nécessaire, croissance moyenne observée sur les trois derniers mois et date estimée d'atteinte à ce rythme.
/// </summary>
public sealed record SavingsGoalProgress(
    Money Balance,
    long PercentTenths,
    Money Remaining,
    bool Reached,
    int? MonthsLeft,
    Money? MonthlyNeeded,
    bool Overdue,
    Money AverageMonthlyGrowth,
    DateOnly? ProjectedDate);

public static class SavingsGoalRules
{
    public const int NameMaxLength = 60;
    public const int GrowthMonths = 3;

    public static SavingsGoalValidation Validate(SavingsGoalInput input, DateOnly today, IReadOnlyDictionary<long, AccountState> accounts)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(accounts);
        var errors = new List<SavingsGoalError>();
        var name = NameRules.Validate(input.Name ?? string.Empty, NameMaxLength);
        if (name.Error == NameError.Empty)
            errors.Add(SavingsGoalError.NameEmpty);
        else if (name.Error == NameError.TooLong)
            errors.Add(SavingsGoalError.NameTooLong);
        else if (!name.IsValid)
            errors.Add(SavingsGoalError.NameInvalid);
        if (input.Target.Sign <= 0)
            errors.Add(SavingsGoalError.TargetNotPositive);
        if (input.TargetDate is { } date && date <= today)
            errors.Add(SavingsGoalError.TargetDateNotFuture);
        if (!accounts.TryGetValue(input.AccountId, out var state))
            errors.Add(SavingsGoalError.AccountMissing);
        else if (state == AccountState.Archived)
            errors.Add(SavingsGoalError.AccountArchived);
        return errors.Count == 0 ? new SavingsGoalValidation([], input with { Name = name.Name }) : new SavingsGoalValidation(errors, null);
    }

    public static SavingsGoalProgress Evaluate(SavingsGoal goal, Account account, IReadOnlyList<Operation> operations, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(goal);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(operations);

        var balance = BalanceCalculator.RealBalance(account.InitialBalance, account.Id, operations, today);
        var remaining = goal.Target - balance;
        var reached = remaining.Sign <= 0;
        if (reached)
            remaining = Money.Zero;
        var percent = balance.Sign <= 0 ? 0 : Math.Min(1000, (long)RoundedDivision.Divide((Int128)balance.Cents * 1000, goal.Target.Cents));
        if (!reached && percent == 1000)
            percent = 999; // jamais « 100 % » tant qu'il manque ne serait-ce qu'un centime

        int? monthsLeft = null;
        Money? monthly = null;
        var overdue = false;
        if (goal.TargetDate is { } targetDate && !reached)
        {
            if (targetDate <= today)
            {
                overdue = true;
            }
            else
            {
                monthsLeft = Math.Max(1, MonthsBetween(today, targetDate));
                monthly = Money.FromCents((long)CeilingDivide(remaining.Cents, monthsLeft.Value));
            }
        }

        var growth = AverageMonthlyGrowth(account, operations, today);
        DateOnly? projected = null;
        if (!reached && growth.Sign > 0)
        {
            var months = CeilingDivide(remaining.Cents, growth.Cents);
            if (months <= 1200)
                projected = today.AddMonths((int)months);
        }

        return new SavingsGoalProgress(balance, percent, remaining, reached, monthsLeft, monthly, overdue, growth, projected);
    }

    /// <summary>
    /// Croissance mensuelle moyenne du solde sur les <see cref="GrowthMonths"/> derniers mois : (solde aujourd'hui − solde à la même date trois
    /// mois plus tôt) ÷ 3, arrondi au centime. Négative si le compte diminue. Les opérations prévues ne comptent pas.
    /// </summary>
    public static Money AverageMonthlyGrowth(Account account, IReadOnlyList<Operation> operations, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(account);
        var now = BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, operations, today);
        var before = BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, operations, today.AddMonths(-GrowthMonths));
        return Money.FromCents((long)RoundedDivision.Divide((Int128)now.Cents - before.Cents, GrowthMonths));
    }

    /// <summary>Nombre de mois civils entiers entre deux dates : du 15 janvier au 15 mars, 2 ; du 15 janvier au 14 mars, 1.</summary>
    public static int MonthsBetween(DateOnly from, DateOnly to)
    {
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month;
        if (to.Day < from.Day && to.Day != MonthDays.LastDay(to.Year, to.Month))
            months--;
        return months;
    }

    private static Int128 CeilingDivide(Int128 numerator, Int128 denominator) => (numerator + denominator - 1) / denominator;
}
