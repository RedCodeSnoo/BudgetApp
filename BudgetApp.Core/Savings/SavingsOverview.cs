using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Savings;

/// <summary>Solde réel d'un compte d'épargne actif.</summary>
public sealed record SavingsAccountBalance(Account Account, Money Balance);

/// <summary>Sous-totaux du patrimoine (§7, version 2.6) : comptes courants (tous les comptes qui ne sont pas d'épargne), comptes d'épargne, total.</summary>
public sealed record PatrimonySplit(Money Current, Money Savings, Money Total);

/// <summary>Solde total de l'épargne à la fin d'un mois (ou aujourd'hui pour le mois en cours).</summary>
public sealed record SavingsPoint(DatePeriod Month, DateOnly Date, Money Total);

/// <summary>
/// Mouvements de l'épargne sur une période (§7.1) : versements (virements d'un compte courant vers un compte d'épargne), retraits (virements
/// d'un compte d'épargne vers un compte courant), revenus reçus sur les comptes d'épargne (intérêts, saisis comme des revenus) et dépenses
/// payées depuis un compte d'épargne. Un virement entre deux comptes d'épargne ne change pas l'épargne : il n'est compté nulle part.
/// <see cref="Net"/> = versements − retraits + revenus − dépenses = variation du total de l'épargne sur la période (hors ajustements).
/// </summary>
public sealed record SavingsFlows(Money Deposits, Money Withdrawals, Money Income, Money Expenses, Money Net);

/// <summary>
/// Règles du suivi de l'épargne réelle (§7.1, phase 12). Un compte d'épargne est un compte dont le type est marqué « épargne »
/// (décision D12.1). Seules les opérations effectives comptent (§6.3) ; les comptes archivés sont exclus des totaux (§7).
/// Tous les calculs sont exacts, en centimes ; un dépassement de capacité lève une <see cref="OverflowException"/>.
/// </summary>
public static class SavingsOverview
{
    /// <summary>Les identifiants des comptes d'épargne (actifs ou archivés).</summary>
    public static IReadOnlySet<long> SavingsAccountIds(IEnumerable<Account> accounts, IEnumerable<AccountType> types)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(types);
        var savingsTypes = types.Where(type => type.IsSavings).Select(type => type.Id).ToHashSet();
        return accounts.Where(account => savingsTypes.Contains(account.TypeId)).Select(account => account.Id).ToHashSet();
    }

    /// <summary>Les comptes d'épargne actifs et leur solde réel du jour, dans l'ordre reçu.</summary>
    public static IReadOnlyList<SavingsAccountBalance> Balances(
        IEnumerable<Account> accounts, IReadOnlySet<long> savingsIds, IReadOnlyList<Operation> operations, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(savingsIds);
        ArgumentNullException.ThrowIfNull(operations);
        return accounts
            .Where(account => account.State == AccountState.Active && savingsIds.Contains(account.Id))
            .Select(account => new SavingsAccountBalance(account, BalanceCalculator.RealBalance(account.InitialBalance, account.Id, operations, today)))
            .ToList();
    }

    /// <summary>Patrimoine total et ses deux sous-totaux, comptes actifs seulement (§7).</summary>
    public static PatrimonySplit Split(IEnumerable<Account> accounts, IReadOnlySet<long> savingsIds, IReadOnlyList<Operation> operations, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(savingsIds);
        var active = accounts.Where(account => account.State == AccountState.Active).ToList();
        var current = Sum(active.Where(a => !savingsIds.Contains(a.Id)).Select(a => BalanceCalculator.RealBalance(a.InitialBalance, a.Id, operations, today)));
        var savings = Sum(active.Where(a => savingsIds.Contains(a.Id)).Select(a => BalanceCalculator.RealBalance(a.InitialBalance, a.Id, operations, today)));
        return new PatrimonySplit(current, savings, Sum([current, savings]));
    }

    /// <summary>
    /// Évolution du total de l'épargne (comptes d'épargne actifs) sur les <paramref name="months"/> derniers mois, mois en cours compris :
    /// solde au dernier jour de chaque mois passé et solde du jour pour le mois en cours. Du plus ancien au plus récent.
    /// </summary>
    public static IReadOnlyList<SavingsPoint> Evolution(
        IEnumerable<Account> accounts, IReadOnlySet<long> savingsIds, IReadOnlyList<Operation> operations, DateOnly today, int months)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentOutOfRangeException.ThrowIfLessThan(months, 1);
        var savings = accounts.Where(a => a.State == AccountState.Active && savingsIds.Contains(a.Id)).ToList();
        var points = new List<SavingsPoint>();
        var month = CalendarPeriods.MonthContaining(today);
        for (var i = 0; i < months; i++)
        {
            var date = month.End < today ? month.End : today;
            points.Add(new SavingsPoint(month, date, Sum(savings.Select(a => BalanceCalculator.BalanceAt(a.InitialBalance, a.Id, operations, date)))));
            if (month.Start.Year == 1 && month.Start.Month == 1)
                break;
            month = CalendarPeriods.MonthContaining(month.Start.AddDays(-1));
        }

        points.Reverse();
        return points;
    }

    /// <summary>Mouvements de l'épargne sur une période, opérations effectives seulement (date ≤ aujourd'hui).</summary>
    public static SavingsFlows Flows(IEnumerable<Operation> operations, IReadOnlySet<long> savingsIds, DatePeriod period, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(savingsIds);
        Int128 deposits = 0, withdrawals = 0, income = 0, expenses = 0;
        foreach (var operation in operations)
        {
            if (operation.Date > today || !period.Contains(operation.Date))
                continue;

            var source = operation.AccountId is { } s && savingsIds.Contains(s);
            var destination = operation.DestinationAccountId is { } d && savingsIds.Contains(d);
            switch (operation.Type)
            {
                case OperationType.Transfer when destination && !source:
                    deposits += operation.Amount.Cents;
                    break;
                case OperationType.Transfer when source && !destination:
                    withdrawals += operation.Amount.Cents;
                    break;
                case OperationType.Income when source:
                    income += operation.Amount.Cents;
                    break;
                case OperationType.Expense when source:
                    expenses += operation.Amount.Cents;
                    break;
            }
        }

        return new SavingsFlows(ToMoney(deposits), ToMoney(withdrawals), ToMoney(income), ToMoney(expenses), ToMoney(deposits - withdrawals + income - expenses));
    }

    private static Money Sum(IEnumerable<Money> amounts)
    {
        Int128 sum = 0;
        foreach (var amount in amounts)
            sum += amount.Cents;
        return ToMoney(sum);
    }

    private static Money ToMoney(Int128 cents)
    {
        if (cents > long.MaxValue || cents < long.MinValue)
            throw new OverflowException("Un total d'épargne dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)cents);
    }
}
