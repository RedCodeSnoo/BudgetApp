using BudgetApp.Core.Accounts;
using BudgetApp.Core.Import;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Core.Reports;

/// <summary>Une opération d'une journée : enregistrée (effective ou prévue) ou occurrence à venir d'une série, pas encore créée.</summary>
public sealed record DayOperation(Operation Operation, bool IsUpcomingOccurrence, long? SeriesId);

/// <summary>
/// Une journée du calendrier pour un périmètre (un compte ou tous les comptes actifs) : dépenses, revenus, virements reçus et envoyés (avec un
/// compte hors du périmètre), virements internes (entre deux comptes du périmètre), solde de fin de journée et opérations du jour.
/// </summary>
public sealed record DaySummary(
    DateOnly Date,
    Money Expenses,
    Money Income,
    Money TransfersIn,
    Money TransfersOut,
    Money InternalTransfers,
    Money Balance,
    bool IsFuture,
    IReadOnlyList<DayOperation> Operations)
{
    public bool HasTransfers => TransfersIn.Sign != 0 || TransfersOut.Sign != 0 || InternalTransfers.Sign != 0;
}

/// <summary>
/// Calendrier jour par jour (demande de l'utilisateur du 2026-11-29). Jusqu'à aujourd'hui, le solde est le solde réel ; après aujourd'hui, c'est un
/// solde prévu qui ajoute les opérations prévues saisies et les occurrences à venir des opérations récurrentes actives (pas les estimations tirées de
/// l'historique). Une occurrence passée n'existe que comme opération générée : rien n'est compté deux fois. Les ajustements changent le solde mais ne
/// sont ni des dépenses ni des revenus.
/// </summary>
public static class DailyCalendar
{
    public static IReadOnlyList<DaySummary> Build(
        DatePeriod range,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Operation> operations,
        IEnumerable<Series> series,
        DateOnly today,
        long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(series);

        var scope = accounts.Where(a => accountId is { } id ? a.Id == id : a.State == AccountState.Active).ToList();
        var scopeIds = scope.Select(a => a.Id).ToHashSet();
        var states = accounts.ToDictionary(a => a.Id, a => a.State);

        // Occurrences à venir des séries, sous forme d'opérations non enregistrées (identifiant 0).
        var upcoming = new List<DayOperation>();
        if (range.End > today)
        {
            foreach (var item in series)
            {
                foreach (var date in SeriesRules.Upcoming(item, today, range.End, SeriesRules.TouchesArchivedAccount(item, states)))
                {
                    var occurrence = new Operation(0, item.Type, date, item.Description, item.Amount, item.AccountId, item.DestinationAccountId,
                        DeletedAccountMark.None, item.CategoryId, item.Note, null, null, date, date);
                    if (Touches(occurrence, scopeIds))
                        upcoming.Add(new DayOperation(occurrence, true, item.Id));
                }
            }
        }

        var byDay = operations
            .Where(o => range.Contains(o.Date) && Touches(o, scopeIds))
            .Select(o => new DayOperation(o, false, null))
            .Concat(upcoming.Where(u => range.Contains(u.Operation.Date)))
            .GroupBy(d => d.Operation.Date)
            .ToDictionary(g => g.Key, g => g.OrderBy(d => d.Operation.Type == OperationType.Expense ? 1 : 0).ThenBy(d => d.IsUpcomingOccurrence).ToList());

        // Solde à la veille du premier jour : opérations enregistrées jusque-là, plus les occurrences à venir déjà passées à cette date.
        var before = range.Start.AddDays(-1);
        Int128 balance = 0;
        foreach (var account in scope)
            balance += BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, operations, before).Cents;
        foreach (var occurrence in upcoming.Where(u => u.Operation.Date <= before))
            balance += Effect(occurrence.Operation, scopeIds);

        var result = new List<DaySummary>();
        for (var day = range.Start; day <= range.End; day = day.AddDays(1))
        {
            Int128 expenses = 0, income = 0, transfersIn = 0, transfersOut = 0, internalTransfers = 0;
            var list = byDay.GetValueOrDefault(day) ?? [];
            foreach (var entry in list)
            {
                var operation = entry.Operation;
                var cents = (Int128)operation.Amount.Cents;
                balance += Effect(operation, scopeIds);
                switch (operation.Type)
                {
                    case OperationType.Expense:
                        expenses += cents;
                        break;
                    case OperationType.Income:
                        income += cents;
                        break;
                    case OperationType.Transfer:
                        var fromInside = operation.AccountId is { } s && scopeIds.Contains(s);
                        var toInside = operation.DestinationAccountId is { } d && scopeIds.Contains(d);
                        if (fromInside && toInside)
                            internalTransfers += cents;
                        else if (toInside)
                            transfersIn += cents;
                        else if (fromInside)
                            transfersOut += cents;
                        break;
                }
            }

            result.Add(new DaySummary(day, ToMoney(expenses), ToMoney(income), ToMoney(transfersIn), ToMoney(transfersOut), ToMoney(internalTransfers),
                ToMoney(balance), day > today, list));
            if (day == DateOnly.MaxValue)
                break;
        }

        return result;
    }

    /// <summary>Totaux de plusieurs journées (le mois affiché) : dépenses, revenus, virements reçus et envoyés.</summary>
    public static (Money Expenses, Money Income, Money TransfersIn, Money TransfersOut) Totals(IEnumerable<DaySummary> days)
    {
        ArgumentNullException.ThrowIfNull(days);
        Int128 expenses = 0, income = 0, transfersIn = 0, transfersOut = 0;
        foreach (var day in days)
        {
            expenses += day.Expenses.Cents;
            income += day.Income.Cents;
            transfersIn += day.TransfersIn.Cents;
            transfersOut += day.TransfersOut.Cents;
        }

        return (ToMoney(expenses), ToMoney(income), ToMoney(transfersIn), ToMoney(transfersOut));
    }

    private static bool Touches(Operation operation, IReadOnlySet<long> scopeIds) =>
        (operation.AccountId is { } s && scopeIds.Contains(s)) || (operation.DestinationAccountId is { } d && scopeIds.Contains(d));

    // Effet sur le total du périmètre : un virement entre deux comptes du périmètre ne change rien.
    private static Int128 Effect(Operation operation, IReadOnlySet<long> scopeIds)
    {
        Int128 effect = 0;
        foreach (var id in scopeIds)
            effect += ImportPlanner.SignedEffect(operation, id) ?? 0;
        return effect;
    }

    private static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Un total du calendrier dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}
