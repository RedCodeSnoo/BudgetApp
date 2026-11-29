using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Core.Forecasts;

/// <summary>
/// Moteur des prévisions et du cash flow (§13, phase 14 ; méthode : décisions D14.1 à D14.7). Principe, sans double comptage :
/// <list type="number">
/// <item>montants <b>connus</b> : opérations planifiées (datées après aujourd'hui) et occurrences futures des séries actives, à leur date ;</item>
/// <item>montants <b>estimés</b> : pour chaque compte actif et chaque catégorie (dépenses et revenus), moyenne mensuelle des six derniers mois
/// complets d'historique au plus, <b>hors occurrences de séries</b> (déjà prévues par les séries) et hors virements et ajustements ; pour le mois en
/// cours, seul le reste (moyenne − déjà réalisé, jamais négatif) est estimé ; chaque estimation est datée du dernier jour du mois ;</item>
/// <item>les <b>budgets</b> ne servent qu'à la comparaison (économie prévue), jamais à ajouter des dépenses.</item>
/// </list>
/// L'horizon va de demain à la fin du N-ième mois qui suit le mois en cours. Le solde prévisionnel part du solde réel actuel (§13.6), qui n'est
/// jamais modifié. Les comptes archivés sont exclus des prévisions. Tous les calculs sont en centimes exacts ; un seul arrondi par moyenne.
/// </summary>
public static class ForecastEngine
{
    public const int HistoryWindowMonths = 6;
    public const int MaxHorizonMonths = 120;

    public static ForecastResult Compute(ForecastInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfNegative(input.HorizonMonths);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(input.HorizonMonths, MaxHorizonMonths);

        var today = input.Today;
        var currentMonth = CalendarPeriods.MonthContaining(today);
        var months = new List<DatePeriod> { currentMonth };
        for (var i = 0; i < input.HorizonMonths; i++)
            months.Add(CalendarPeriods.MonthContaining(months[^1].End.AddDays(1)));
        var horizonEnd = months[^1].End;
        var horizon = new DatePeriod(today.AddDays(1) <= horizonEnd ? today.AddDays(1) : horizonEnd, horizonEnd);

        var active = input.Accounts.Where(a => a.State == AccountState.Active).ToList();
        var states = input.Accounts.ToDictionary(a => a.Id, a => a.State);
        var scope = input.AccountId is { } only
            ? active.Where(a => a.Id == only).ToList()
            : active;
        var scopeIds = scope.Select(a => a.Id).ToHashSet();
        var activeIds = active.Select(a => a.Id).ToHashSet();

        // 1. Montants connus.
        var events = new List<ForecastEvent>();
        foreach (var operation in input.Operations)
        {
            if (operation.Date <= today || operation.Date > horizonEnd || operation.Type == OperationType.Adjustment)
                continue;
            if (!Touches(operation.AccountId, operation.DestinationAccountId, activeIds))
                continue;
            events.Add(new ForecastEvent(operation.Date, operation.Type, operation.AccountId, operation.DestinationAccountId, operation.CategoryId,
                operation.Amount, ForecastSource.Planned, operation.Description));
        }

        var recurring = new List<(Series Series, List<DateOnly> Dates)>();
        foreach (var series in input.Series)
        {
            var archived = SeriesRules.TouchesArchivedAccount(series, states);
            var dates = SeriesRules.Upcoming(series, today, horizonEnd, archived).ToList();
            if (dates.Count == 0)
                continue;
            recurring.Add((series, dates));
            foreach (var date in dates)
            {
                events.Add(new ForecastEvent(date, series.Type, series.AccountId, series.DestinationAccountId, series.CategoryId, series.Amount,
                    ForecastSource.Recurring, series.Description));
            }
        }

        // 2. Estimations tirées de l'historique (opérations effectives, hors séries, hors virements et ajustements).
        var history = HistoryLines(input, today);
        var historyMonths = new Dictionary<long, IReadOnlyList<DatePeriod>>();
        foreach (var account in active)
        {
            var first = history.Where(l => l.AccountId == account.Id).Select(l => l.Date).DefaultIfEmpty(DateOnly.MaxValue).Min();
            historyMonths[account.Id] = CompleteMonthsBefore(currentMonth, first);
        }

        var averages = new Dictionary<(long Account, OperationType Type, long? Category), Money>();
        foreach (var group in history.Where(l => l.AccountId is { } id && activeIds.Contains(id)).GroupBy(l => (Account: l.AccountId!.Value, l.Type, l.CategoryId)))
        {
            var window = historyMonths[group.Key.Account];
            if (window.Count == 0)
                continue;
            Int128 sum = 0;
            foreach (var line in group.Where(l => window.Any(m => m.Contains(l.Date))))
                sum += line.Amount.Cents;
            averages[group.Key] = ToMoney(RoundedDivision.Divide(sum, window.Count));
        }

        foreach (var ((accountId, type, categoryId), average) in averages)
        {
            if (average.Sign <= 0)
                continue;
            Int128 doneThisMonth = 0;
            foreach (var line in history.Where(l => l.AccountId == accountId && l.Type == type && l.CategoryId == categoryId && currentMonth.Contains(l.Date)))
                doneThisMonth += line.Amount.Cents;
            var remaining = RestOfMonth(average.Cents, doneThisMonth, today, currentMonth);
            if (remaining > 0 && currentMonth.End > today)
                events.Add(Estimate(currentMonth.End, type, accountId, categoryId, ToMoney(remaining)));
            foreach (var month in months.Skip(1))
                events.Add(Estimate(month.End, type, accountId, categoryId, average));
        }

        // 2 bis. Virements habituels entre comptes actifs (hors séries), estimés comme les revenus et les dépenses (correction du 2026-11-28 :
        // un compte alimenté par virements, comme un porte-monnaie, ne voyait que ses dépenses projetées et baissait sans fin).
        foreach (var estimate in TransferEstimates(input, today, currentMonth, activeIds))
        {
            if (estimate.Remaining.Sign > 0 && currentMonth.End > today)
                events.Add(TransferEstimate(currentMonth.End, estimate.Source, estimate.Destination, estimate.Remaining));
            foreach (var month in months.Skip(1))
                events.Add(TransferEstimate(month.End, estimate.Source, estimate.Destination, estimate.Average));
        }

        // Ordre des mouvements : par date ; le même jour, l'argent qui arrive (revenus, virements) passe avant les dépenses, pour ne pas
        // signaler un solde négatif qui n'existe qu'à cause de l'ordre d'écriture (tri stable : l'ordre d'origine départage le reste).
        events = events.Select((e, i) => (e, i)).OrderBy(x => x.e.Date).ThenBy(x => x.e.Type == OperationType.Expense ? 1 : 0).ThenBy(x => x.i).Select(x => x.e).ToList();

        // 3. Soldes : solde réel actuel, puis mouvements prévus dans l'ordre des dates.
        var balances = active.ToDictionary(a => a.Id, a => (Int128)BalanceCalculator.RealBalance(a.InitialBalance, a.Id, input.Operations, today).Cents);
        var realBalance = ToMoney(Sum(scope.Select(a => balances[a.Id])));
        var alerts = new Dictionary<(long Account, bool Exceeded), ForecastAlert>();
        var limits = active.ToDictionary(a => a.Id, a => a.OverdraftLimit);
        var monthRows = new List<ForecastMonth>();
        var eventIndex = 0;
        foreach (var month in months)
        {
            Int128 knownIncome = 0, knownExpense = 0, estimatedIncome = 0, estimatedExpense = 0, transfersIn = 0, transfersOut = 0;
            while (eventIndex < events.Count && events[eventIndex].Date <= month.End)
            {
                var e = events[eventIndex++];
                var cents = (Int128)e.Amount.Cents;
                switch (e.Type)
                {
                    case OperationType.Income when e.AccountId is { } account && balances.ContainsKey(account):
                        balances[account] += cents;
                        if (scopeIds.Contains(account))
                        {
                            if (e.Source == ForecastSource.Estimate)
                                estimatedIncome += cents;
                            else
                                knownIncome += cents;
                        }

                        Check(account, e.Date);
                        break;
                    case OperationType.Expense when e.AccountId is { } account && balances.ContainsKey(account):
                        balances[account] -= cents;
                        if (scopeIds.Contains(account))
                        {
                            if (e.Source == ForecastSource.Estimate)
                                estimatedExpense += cents;
                            else
                                knownExpense += cents;
                        }

                        Check(account, e.Date);
                        break;
                    case OperationType.Transfer:
                        if (e.AccountId is { } source && balances.ContainsKey(source))
                        {
                            balances[source] -= cents;
                            if (scopeIds.Contains(source) && !(e.DestinationAccountId is { } d && scopeIds.Contains(d)))
                                transfersOut += cents;
                            Check(source, e.Date);
                        }

                        if (e.DestinationAccountId is { } destination && balances.ContainsKey(destination))
                        {
                            balances[destination] += cents;
                            if (scopeIds.Contains(destination) && !(e.AccountId is { } s && scopeIds.Contains(s)))
                                transfersIn += cents;
                        }

                        break;
                }
            }

            monthRows.Add(new ForecastMonth(
                month,
                ToMoney(knownIncome), ToMoney(knownExpense), ToMoney(estimatedIncome), ToMoney(estimatedExpense),
                ToMoney(transfersIn), ToMoney(transfersOut),
                ToMoney(knownIncome + estimatedIncome - knownExpense - estimatedExpense),
                ToMoney(Sum(scope.Select(a => balances[a.Id]))),
                month == currentMonth));
        }

        void Check(long accountId, DateOnly date)
        {
            if (!scopeIds.Contains(accountId))
                return;
            var balance = balances[accountId];
            if (balance < 0 && !alerts.ContainsKey((accountId, false)))
                alerts[(accountId, false)] = new ForecastAlert(accountId, date, ToMoney(balance), false);
            if (limits[accountId] is { } limit && balance < -(Int128)limit.Cents && !alerts.ContainsKey((accountId, true)))
                alerts[(accountId, true)] = new ForecastAlert(accountId, date, ToMoney(balance), true);
        }

        Int128 totalIncome = 0, totalExpense = 0;
        foreach (var row in monthRows)
        {
            totalIncome += row.KnownIncome.Cents + row.EstimatedIncome.Cents;
            totalExpense += row.KnownExpense.Cents + row.EstimatedExpense.Cents;
        }

        var historyCount = scope.Select(a => historyMonths[a.Id].Count).DefaultIfEmpty(0).Max();
        return new ForecastResult(
            horizon,
            historyCount,
            realBalance,
            monthRows[^1].EndBalance,
            ToMoney(totalIncome),
            ToMoney(totalExpense),
            ToMoney(totalIncome - totalExpense),
            monthRows,
            alerts.Values.OrderBy(a => a.Date).ThenBy(a => a.AccountId).ThenBy(a => a.OverdraftExceeded).ToList(),
            CategoryForecasts(input, months.Skip(1).ToList(), averages, events, scopeIds),
            RecurringOf(recurring, OperationType.Expense, scopeIds),
            RecurringOf(recurring, OperationType.Income, scopeIds),
            RecurringOf(recurring, OperationType.Transfer, scopeIds),
            Checks(input, currentMonth, scopeIds),
            events.Where(e => InScope(e, scopeIds)).ToList());
    }

    /// <summary>Les mois complets précédant <paramref name="current"/>, six au plus, à partir du mois de la première ligne d'historique (le plus récent d'abord).</summary>
    public static IReadOnlyList<DatePeriod> CompleteMonthsBefore(DatePeriod current, DateOnly historyStart)
    {
        var list = new List<DatePeriod>();
        var month = current;
        while (list.Count < HistoryWindowMonths && month.Start > DateOnly.MinValue)
        {
            month = CalendarPeriods.MonthContaining(month.Start.AddDays(-1));
            if (month.End < historyStart)
                break;
            list.Add(month);
        }

        return list;
    }

    /// <summary>
    /// Moyenne mensuelle des virements effectifs (hors séries) de chaque couple de comptes actifs, sur les mois complets (six au plus) depuis la
    /// première opération de l'un des deux comptes (et non depuis le premier virement : un virement exceptionnel n'est pas une habitude mensuelle,
    /// correction du 2026-11-29), et reste à prévoir pour le mois en cours (moyenne moins les virements déjà faits ce mois-ci).
    /// </summary>
    public static IReadOnlyList<(long Source, long Destination, Money Average, Money Remaining)> TransferEstimates(
        ForecastInput input, DateOnly today, DatePeriod currentMonth, IReadOnlySet<long> activeIds)
    {
        ArgumentNullException.ThrowIfNull(input);
        var result = new List<(long, long, Money, Money)>();
        var firstActivity = new Dictionary<long, DateOnly>();
        foreach (var operation in input.Operations.Where(o => o.Date <= today))
        {
            foreach (var account in new[] { operation.AccountId, operation.DestinationAccountId })
            {
                if (account is { } id && (!firstActivity.TryGetValue(id, out var first) || operation.Date < first))
                    firstActivity[id] = operation.Date;
            }
        }

        var transfers = input.Operations
            .Where(o => o.Type == OperationType.Transfer && o.Date <= today && !input.SeriesOperationIds.Contains(o.Id)
                && o.AccountId is { } s && o.DestinationAccountId is { } d && activeIds.Contains(s) && activeIds.Contains(d))
            .GroupBy(o => (Source: o.AccountId!.Value, Destination: o.DestinationAccountId!.Value))
            .OrderBy(g => g.Key.Source).ThenBy(g => g.Key.Destination);
        foreach (var pair in transfers)
        {
            var start = firstActivity[pair.Key.Source] < firstActivity[pair.Key.Destination] ? firstActivity[pair.Key.Source] : firstActivity[pair.Key.Destination];
            var window = CompleteMonthsBefore(currentMonth, start);
            if (window.Count == 0)
                continue;
            Int128 sum = 0, done = 0;
            foreach (var operation in pair)
            {
                if (window.Any(m => m.Contains(operation.Date)))
                    sum += operation.Amount.Cents;
                if (currentMonth.Contains(operation.Date))
                    done += operation.Amount.Cents;
            }

            var average = RoundedDivision.Divide(sum, window.Count);
            if (average <= 0)
                continue;
            result.Add((pair.Key.Source, pair.Key.Destination, ToMoney(average), ToMoney(RestOfMonth(average, done, today, currentMonth))));
        }

        return result;
    }

    /// <summary>
    /// Reste à prévoir pour la fin du mois en cours (correction du 2026-11-29) : la part de la moyenne mensuelle qui correspond aux jours restants
    /// après aujourd'hui, sans dépasser ce qui manque pour atteindre la moyenne. Avant, tout l'écart à la moyenne était prévu le dernier jour :
    /// le 29 novembre, 418 € de dépenses « habituelles » tombaient sur le seul 30 novembre. Jamais négatif.
    /// </summary>
    public static Int128 RestOfMonth(Int128 average, Int128 doneThisMonth, DateOnly today, DatePeriod month)
    {
        if (average <= 0 || today >= month.End)
            return 0;
        var daysInMonth = month.End.DayNumber - month.Start.DayNumber + 1;
        var daysLeft = today < month.Start ? daysInMonth : month.End.DayNumber - today.DayNumber;
        var prorata = RoundedDivision.Divide(average * daysLeft, daysInMonth);
        var missing = average - doneThisMonth;
        var rest = missing < prorata ? missing : prorata;
        return rest > 0 ? rest : 0;
    }

    private static ForecastEvent TransferEstimate(DateOnly date, long source, long destination, Money amount) =>
        new(date, OperationType.Transfer, source, destination, null, amount, ForecastSource.Estimate, "Virements habituels (estimation)");

    private sealed record HistoryLine(DateOnly Date, long? AccountId, OperationType Type, long? CategoryId, Money Amount);

    // Revenus et dépenses effectifs hors séries ; les dépenses détaillées sont réparties par catégorie (sous-opérations, reste dans la catégorie parente).
    private static List<HistoryLine> HistoryLines(ForecastInput input, DateOnly today)
    {
        var lines = new List<HistoryLine>();
        foreach (var operation in input.Operations)
        {
            if (operation.Date > today || input.SeriesOperationIds.Contains(operation.Id))
                continue;
            if (operation.Type is not (OperationType.Expense or OperationType.Income))
                continue;
            if (input.Splits.TryGetValue(operation.Id, out var parts) && parts.Count > 0)
            {
                foreach (var line in SplitRules.Lines(operation, parts))
                    lines.Add(new HistoryLine(operation.Date, operation.AccountId, operation.Type, line.CategoryId, line.Amount));
            }
            else
            {
                lines.Add(new HistoryLine(operation.Date, operation.AccountId, operation.Type, operation.CategoryId, operation.Amount));
            }
        }

        return lines;
    }

    private static IReadOnlyList<CategoryForecast> CategoryForecasts(
        ForecastInput input,
        IReadOnlyList<DatePeriod> fullMonths,
        Dictionary<(long Account, OperationType Type, long? Category), Money> averages,
        List<ForecastEvent> events,
        HashSet<long> scopeIds)
    {
        var result = new List<CategoryForecast>();
        var categories = input.Categories.Where(c => c.Kind == CategoryKind.Expense).OrderBy(c => c, CategoryOrdering.Instance).Cast<Category?>().Append(null);
        foreach (var category in categories)
        {
            var id = category?.Id;
            Int128 average = 0;
            var hasAverage = false;
            foreach (var ((account, type, categoryId), value) in averages)
            {
                if (type == OperationType.Expense && categoryId == id && scopeIds.Contains(account))
                {
                    average += value.Cents;
                    hasAverage = true;
                }
            }

            Int128 known = 0;
            foreach (var e in events)
            {
                if (e.Type == OperationType.Expense && e.Source != ForecastSource.Estimate && e.CategoryId == id
                    && e.AccountId is { } account && scopeIds.Contains(account) && fullMonths.Any(m => m.Contains(e.Date)))
                {
                    known += e.Amount.Cents;
                }
            }

            var budget = id is { } budgetCategory && input.AccountId is null
                ? input.Budgets.FirstOrDefault(b => b.CategoryId == budgetCategory && b.Kind == BudgetPeriodKind.Monthly)
                : null;
            var monthlyBudget = budget is null ? null : BudgetRules.AmountFor(budget, CalendarPeriods.MonthContaining(input.Today));
            Int128? budgetFull = null;
            if (budget is not null)
            {
                Int128 sum = 0;
                foreach (var month in fullMonths)
                    sum += BudgetRules.AmountFor(budget, month)?.Cents ?? 0;
                budgetFull = sum;
            }

            var forecast = average * fullMonths.Count + known;
            if (!hasAverage && known == 0 && monthlyBudget is null)
                continue;

            result.Add(new CategoryForecast(
                category,
                hasAverage ? ToMoney(average) : null,
                monthlyBudget,
                monthlyBudget is { } mb && hasAverage ? ToMoney(mb.Cents - average) : null,
                ToMoney(forecast),
                budgetFull is { } bf ? ToMoney(bf) : null,
                budgetFull is { } full ? ToMoney(full - forecast) : null));
        }

        return result;
    }

    private static IReadOnlyList<RecurringForecast> RecurringOf(List<(Series Series, List<DateOnly> Dates)> recurring, OperationType type, HashSet<long> scopeIds) =>
        recurring
            .Where(r => r.Series.Type == type
                && (scopeIds.Contains(r.Series.AccountId) || (r.Series.DestinationAccountId is { } d && scopeIds.Contains(d))))
            .Select(r => new RecurringForecast(r.Series, r.Dates[0], r.Dates.Count, ToMoney((Int128)r.Series.Amount.Cents * r.Dates.Count)))
            .OrderBy(r => r.NextDate)
            .ThenBy(r => r.Series.Id)
            .ToList();

    // Comparaison réel / prévision a posteriori : pour chacun des six derniers mois complets, le réel (toutes opérations effectives, séries
    // comprises) et la moyenne des six mois complets qui le précèdent (ce que la méthode aurait estimé, sans les montants connus d'avance).
    private static IReadOnlyList<ForecastCheck> Checks(ForecastInput input, DatePeriod currentMonth, HashSet<long> scopeIds)
    {
        var effective = input.Operations
            .Where(o => o.Date <= input.Today && o.Type is OperationType.Income or OperationType.Expense && o.AccountId is { } a && scopeIds.Contains(a))
            .ToList();
        if (effective.Count == 0)
            return [];
        var first = effective.Min(o => o.Date);

        (Int128 Income, Int128 Expense) Totals(DatePeriod month)
        {
            Int128 income = 0, expense = 0;
            foreach (var o in effective.Where(o => month.Contains(o.Date)))
            {
                if (o.Type == OperationType.Income)
                    income += o.Amount.Cents;
                else
                    expense += o.Amount.Cents;
            }

            return (income, expense);
        }

        var checks = new List<ForecastCheck>();
        foreach (var month in CompleteMonthsBefore(currentMonth, first).Reverse())
        {
            var (income, expense) = Totals(month);
            var previous = CompleteMonthsBefore(month, first);
            Money? estimatedIncome = null, estimatedExpense = null;
            if (previous.Count > 0)
            {
                Int128 si = 0, se = 0;
                foreach (var p in previous)
                {
                    var t = Totals(p);
                    si += t.Income;
                    se += t.Expense;
                }

                estimatedIncome = ToMoney(RoundedDivision.Divide(si, previous.Count));
                estimatedExpense = ToMoney(RoundedDivision.Divide(se, previous.Count));
            }

            checks.Add(new ForecastCheck(month, ToMoney(income), ToMoney(expense), estimatedIncome, estimatedExpense));
        }

        return checks;
    }

    private static ForecastEvent Estimate(DateOnly date, OperationType type, long accountId, long? categoryId, Money amount) =>
        new(date, type, accountId, null, categoryId, amount, ForecastSource.Estimate, type == OperationType.Income ? "Revenus estimés" : "Dépenses estimées");

    private static bool Touches(long? account, long? destination, HashSet<long> ids) =>
        (account is { } a && ids.Contains(a)) || (destination is { } d && ids.Contains(d));

    private static bool InScope(ForecastEvent e, HashSet<long> scope) => Touches(e.AccountId, e.DestinationAccountId, scope);

    private static Int128 Sum(IEnumerable<Int128> values)
    {
        Int128 sum = 0;
        foreach (var value in values)
            sum += value;
        return sum;
    }

    private static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Une prévision dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}
