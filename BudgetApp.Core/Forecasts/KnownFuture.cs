using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Core.Forecasts;

/// <summary>Un point de la courbe de l'épargne : total des comptes d'épargne actifs à une date ; projeté quand le mois est après le mois en cours.</summary>
public sealed record SavingsProjectionPoint(DatePeriod Month, DateOnly Date, Money Total, bool IsProjected);

/// <summary>
/// Avenir « connu » (demande de l'utilisateur du 2026-12-04, tableau de bord en mode Prévision et courbes d'épargne) : les opérations réelles, les
/// opérations prévues (datées après aujourd'hui) et les occurrences à venir des séries actives, sans aucune estimation tirée des habitudes. Les
/// occurrences sont des opérations ajoutées pour le calcul seulement (identifiants négatifs), jamais enregistrées. Avec cette liste, les calculs
/// habituels (soldes, revenus et dépenses d'un mois, répartition par catégorie) donnent la prévision en prenant pour « aujourd'hui » la fin de la
/// période voulue.
/// </summary>
public static class KnownFuture
{
    /// <summary>
    /// Les opérations, plus les occurrences des séries actives prévues après <paramref name="today"/> et au plus tard le <paramref name="until"/>.
    /// Une série qui touche un compte archivé ne prévoit rien (comme la page Prévisions).
    /// </summary>
    public static IReadOnlyList<Operation> WithUpcomingSeries(
        IReadOnlyList<Operation> operations, IEnumerable<Series> series, IReadOnlyDictionary<long, AccountState> accountStates, DateOnly today, DateOnly until)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(accountStates);
        var result = new List<Operation>(operations);
        if (until <= today)
            return result;

        long id = 0;
        foreach (var item in series)
        {
            var archived = SeriesRules.TouchesArchivedAccount(item, accountStates);
            foreach (var date in SeriesRules.Upcoming(item, today, until, archived))
            {
                result.Add(new Operation(--id, item.Type, date, item.Description, item.Amount, item.AccountId, item.DestinationAccountId,
                    DeletedAccountMark.None, item.CategoryId, null, null, null, today, today));
            }
        }

        return result;
    }

    /// <summary>Le jour qui sert d'« aujourd'hui » pour la prévision d'une période : sa fin si elle est dans le futur, sinon aujourd'hui.</summary>
    public static DateOnly AsOf(DatePeriod period, DateOnly today) => period.End > today ? period.End : today;

    /// <summary>
    /// Date de la première opération effective qui touche un compte d'épargne actif, ou <c>null</c> s'il n'y en a pas : point de départ de la
    /// courbe de la page Épargne.
    /// </summary>
    public static DateOnly? FirstSavingsActivity(IEnumerable<Account> accounts, IReadOnlySet<long> savingsIds, IEnumerable<Operation> operations, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(savingsIds);
        ArgumentNullException.ThrowIfNull(operations);
        var ids = accounts.Where(a => a.State == AccountState.Active && savingsIds.Contains(a.Id)).Select(a => a.Id).ToHashSet();
        DateOnly? first = null;
        foreach (var operation in operations)
        {
            if (operation.Date > today)
                continue;
            var touches = (operation.AccountId is { } a && ids.Contains(a)) || (operation.DestinationAccountId is { } d && ids.Contains(d));
            if (touches && (first is null || operation.Date < first))
                first = operation.Date;
        }

        return first;
    }

    /// <summary>
    /// Solde d'un compte (ou de tous les comptes actifs) à la fin de chaque période : réel pour une période passée, à aujourd'hui pour la période en
    /// cours, projeté (avenir connu) pour une période future. <paramref name="operations"/> doit contenir l'avenir connu jusqu'à la dernière période.
    /// </summary>
    public static IReadOnlyList<SavingsProjectionPoint> BalancesByPeriod(
        IEnumerable<Account> accounts, IReadOnlyList<Operation> operations, IEnumerable<DatePeriod> periods, DateOnly today, long? accountId = null)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(periods);
        var selected = accounts.Where(a => accountId is { } id ? a.Id == id : a.State == AccountState.Active).ToList();
        var points = new List<SavingsProjectionPoint>();
        foreach (var period in periods)
        {
            var date = period.Contains(today) ? today : period.End;
            Int128 total = 0;
            foreach (var account in selected)
                total += BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, operations, date).Cents;
            if (total > long.MaxValue || total < long.MinValue)
                throw new OverflowException("Un solde dépasse la capacité de l'entier 64 bits.");
            points.Add(new SavingsProjectionPoint(period, date, Money.FromCents((long)total), period.Start > today));
        }

        return points;
    }

    /// <summary>
    /// Total des comptes d'épargne actifs, un point par mois de <paramref name="fromMonth"/> à <paramref name="toMonth"/> (mois inclus) : fin de
    /// mois pour un mois passé, aujourd'hui pour le mois en cours, fin de mois projetée pour un mois futur. <paramref name="operations"/> doit
    /// contenir l'avenir connu (<see cref="WithUpcomingSeries"/>) jusqu'à la fin de <paramref name="toMonth"/> ; les opérations prévues y comptent
    /// à leur date. Au plus 1 200 mois.
    /// </summary>
    public static IReadOnlyList<SavingsProjectionPoint> SavingsByMonth(
        IEnumerable<Account> accounts, IReadOnlySet<long> savingsIds, IReadOnlyList<Operation> operations, DateOnly fromMonth, DateOnly toMonth,
        DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(savingsIds);
        ArgumentNullException.ThrowIfNull(operations);
        var savings = accounts.Where(a => a.State == AccountState.Active && savingsIds.Contains(a.Id)).ToList();
        var points = new List<SavingsProjectionPoint>();
        var month = CalendarPeriods.MonthContaining(fromMonth);
        var last = CalendarPeriods.MonthContaining(toMonth);
        while (month.Start <= last.Start && points.Count < 1200)
        {
            var date = month.Contains(today) ? today : month.End;
            Int128 total = 0;
            foreach (var account in savings)
                total += BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, operations, date).Cents;
            if (total > long.MaxValue || total < long.MinValue)
                throw new OverflowException("Le total de l'épargne dépasse la capacité de l'entier 64 bits.");
            points.Add(new SavingsProjectionPoint(month, date, Money.FromCents((long)total), month.Start > today));
            if (month.End.Year == 9999 && month.End.Month == 12)
                break;
            month = CalendarPeriods.MonthContaining(month.End.AddDays(1));
        }

        return points;
    }
}
