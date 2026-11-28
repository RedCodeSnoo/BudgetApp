using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Core.Reports;

namespace BudgetApp.Tests;

// Calendrier jour par jour (demande de l'utilisateur du 2026-11-29) : dépenses, revenus, virements et solde de chaque journée.
public class DailyCalendarTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static readonly DateOnly Today = D(2026, 11, 15);

    private static Account A(long id, long initial, AccountState state = AccountState.Active) =>
        new(id, "Compte " + id, 1, Money.FromCents(initial), D(2025, 1, 1), state, "blue", null, null);

    private static Operation Op(long id, OperationType type, long cents, DateOnly date, long account = 1, long? destination = null) =>
        new(id, type, date, "Op " + id, Money.FromCents(cents), account, destination, DeletedAccountMark.None, null, null, null, null, date, date);

    private static Series S(long id, OperationType type, long cents, DateOnly start, long account = 1, long? destination = null, SeriesState state = SeriesState.Active) =>
        new(id, type, "Série " + id, Money.FromCents(cents), account, destination, null, null, start, null, Recurrence.Monthly, state, false, null, start, start);

    private static readonly Account[] Accounts = [A(1, 100000), A(2, 50000), A(3, 0, AccountState.Archived)];

    [Fact]
    public void Chaque_journee_donne_depenses_revenus_et_solde_reel()
    {
        var ops = new[]
        {
            Op(1, OperationType.Expense, 4000, D(2026, 10, 31)), // avant la période : compte dans le solde de départ
            Op(2, OperationType.Expense, 2500, D(2026, 11, 2)),
            Op(3, OperationType.Expense, 1500, D(2026, 11, 2)),
            Op(4, OperationType.Income, 200000, D(2026, 11, 2)),
            Op(5, OperationType.Adjustment, -1000, D(2026, 11, 3)),
        };

        var days = DailyCalendar.Build(new DatePeriod(D(2026, 11, 1), D(2026, 11, 3)), Accounts, ops, [], Today, accountId: 1);

        Assert.Equal([(0L, 0L, 96000L), (4000L, 200000L, 292000L), (0L, 0L, 291000L)], days.Select(d => (d.Expenses.Cents, d.Income.Cents, d.Balance.Cents)));
        Assert.Equal(3, days[1].Operations.Count);
        Assert.Equal(OperationType.Income, days[1].Operations[0].Operation.Type); // l'argent qui arrive est listé en premier
        Assert.False(days[1].IsFuture);
    }

    [Fact]
    public void Les_virements_sont_recus_envoyes_ou_internes_selon_le_perimetre()
    {
        var ops = new[]
        {
            Op(1, OperationType.Transfer, 30000, D(2026, 11, 5), account: 1, destination: 2),
            Op(2, OperationType.Transfer, 7000, D(2026, 11, 5), account: 3, destination: 1), // depuis un compte archivé
        };
        var day = new DatePeriod(D(2026, 11, 5), D(2026, 11, 5));

        var one = DailyCalendar.Build(day, Accounts, ops, [], Today, accountId: 1).Single();
        var two = DailyCalendar.Build(day, Accounts, ops, [], Today, accountId: 2).Single();
        var all = DailyCalendar.Build(day, Accounts, ops, [], Today).Single();

        Assert.Equal((7000L, 30000L, 0L, 77000L), (one.TransfersIn.Cents, one.TransfersOut.Cents, one.InternalTransfers.Cents, one.Balance.Cents));
        Assert.Equal((30000L, 0L, 80000L), (two.TransfersIn.Cents, two.TransfersOut.Cents, two.Balance.Cents));
        // Tous les comptes actifs : le virement entre 1 et 2 ne change pas le total ; celui du compte archivé l'augmente.
        Assert.Equal((7000L, 0L, 30000L, 157000L), (all.TransfersIn.Cents, all.TransfersOut.Cents, all.InternalTransfers.Cents, all.Balance.Cents));
        Assert.True(all.HasTransfers);
        Assert.Equal((0L, 0L, 7000L, 30000L), (DailyCalendar.Totals([one]).Expenses.Cents, DailyCalendar.Totals([one]).Income.Cents,
            DailyCalendar.Totals([one]).TransfersIn.Cents, DailyCalendar.Totals([one, two]).TransfersOut.Cents));
    }

    [Fact]
    public void Apres_aujourd_hui_le_solde_prevu_ajoute_les_operations_prevues_et_les_echeances_sans_doublon()
    {
        var ops = new[]
        {
            Op(1, OperationType.Expense, 1000, D(2026, 11, 10)), // occurrence déjà générée de la série 1 (passée)
            Op(2, OperationType.Expense, 5000, D(2026, 11, 20)), // opération prévue saisie à la main
        };
        var series = new[] { S(1, OperationType.Expense, 1000, D(2026, 1, 10)), S(2, OperationType.Income, 9000, D(2026, 1, 18), state: SeriesState.Suspended) };

        var days = DailyCalendar.Build(new DatePeriod(D(2026, 11, 9), D(2026, 12, 11)), Accounts, ops, series, Today, accountId: 1);
        var byDate = days.ToDictionary(d => d.Date);

        Assert.Single(byDate[D(2026, 11, 10)].Operations);
        Assert.False(byDate[D(2026, 11, 10)].Operations[0].IsUpcomingOccurrence);
        Assert.Equal(99000, byDate[D(2026, 11, 15)].Balance.Cents);
        Assert.True(byDate[D(2026, 11, 16)].IsFuture);
        Assert.Equal(94000, byDate[D(2026, 11, 20)].Balance.Cents);
        Assert.True(byDate[D(2026, 12, 10)].Operations.Single().IsUpcomingOccurrence);
        Assert.Equal(1L, byDate[D(2026, 12, 10)].Operations.Single().SeriesId);
        Assert.Equal(93000, byDate[D(2026, 12, 11)].Balance.Cents);
        Assert.Empty(byDate[D(2026, 11, 18)].Operations); // série suspendue : aucune échéance
    }

    [Fact]
    public void Une_periode_qui_commence_dans_le_futur_compte_les_echeances_d_avant_dans_le_solde_de_depart()
    {
        var series = new[] { S(1, OperationType.Expense, 1000, D(2026, 1, 20)) };

        var january = DailyCalendar.Build(CalendarPeriods.MonthContaining(D(2027, 1, 1)), Accounts, [], series, Today, accountId: 1);

        // 20 novembre et 20 décembre déjà passés au 1er janvier, puis 20 janvier.
        Assert.Equal(98000, january[0].Balance.Cents);
        Assert.Equal(97000, january[^1].Balance.Cents);
        Assert.Equal(31, january.Count);
    }
}
