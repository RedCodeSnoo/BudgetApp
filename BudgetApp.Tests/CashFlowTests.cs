using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le cash flow réel d'une période et les sélections du tableau de bord : virements et ajustements exclus, opérations prévues exclues,
// filtre par compte, bornes de période, ordre des récentes et des prochaines.
public class CashFlowTests
{
    private static Money M(long cents) => Money.FromCents(cents);

    private static readonly DatePeriod November = CalendarPeriods.MonthContaining(Today);

    [Fact]
    public void Revenus_moins_depenses_virements_et_ajustements_exclus()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Income, 200000, Today),
            Operation(2, OperationType.Expense, 50000, Today),
            Transfer(3, 1, 2, 30000),
            Operation(4, OperationType.Adjustment, -12000, Today),
        };

        Assert.Equal(new CashFlowSummary(M(200000), M(50000), M(150000)), CashFlow.Summarize(operations, November, Today));
    }

    [Fact]
    public void Les_operations_prevues_et_hors_periode_sont_exclues()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Expense, 1000, Today.AddDays(1)),
            Operation(2, OperationType.Expense, 2000, new DateOnly(2026, 10, 31)),
            Operation(3, OperationType.Expense, 4000, new DateOnly(2026, 11, 1)),
        };

        Assert.Equal(new CashFlowSummary(M(0), M(4000), M(-4000)), CashFlow.Summarize(operations, November, Today));
    }

    [Fact]
    public void Un_mois_passe_entier_compte_toutes_ses_operations()
    {
        var october = CalendarPeriods.MonthContaining(new DateOnly(2026, 10, 1));
        var operations = new[] { Operation(1, OperationType.Expense, 1000, new DateOnly(2026, 10, 31)) };

        Assert.Equal(M(1000), CashFlow.Summarize(operations, october, Today).Expense);
    }

    [Fact]
    public void Le_filtre_de_compte_ne_garde_que_les_operations_du_compte()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Income, 1000, Today, accountId: 1),
            Operation(2, OperationType.Income, 2000, Today, accountId: 2),
        };

        Assert.Equal(M(1000), CashFlow.Summarize(operations, November, Today, 1).Income);
    }

    [Fact]
    public void Un_total_hors_capacite_leve_une_erreur()
    {
        var operations = new[] { Operation(1, OperationType.Income, long.MaxValue, Today), Operation(2, OperationType.Income, 1, Today) };

        Assert.Throws<OverflowException>(() => CashFlow.Summarize(operations, November, Today));
        Assert.Throws<ArgumentNullException>(() => CashFlow.Summarize(null!, November, Today));
    }

    [Fact]
    public void Les_recentes_sont_effectives_et_la_plus_recente_d_abord()
    {
        var operations = new[]
        {
            Operation(1, date: Today.AddDays(-3)),
            Operation(2, date: Today),
            Operation(3, date: Today.AddDays(2)),
            Operation(4, date: Today.AddDays(-1)),
        };

        Assert.Equal([2L, 4], OperationSelections.Recent(operations, Today, 2).Select(operation => operation.Id));
    }

    [Fact]
    public void Les_prochaines_sont_prevues_dans_la_fenetre_la_plus_proche_d_abord()
    {
        var operations = new[]
        {
            Operation(1, date: Today),
            Operation(2, date: Today.AddDays(30)),
            Operation(3, date: Today.AddDays(31)),
            Operation(4, date: Today.AddDays(1)),
        };

        Assert.Equal([4L, 2], OperationSelections.Upcoming(operations, Today, 30).Select(operation => operation.Id));
    }

    [Fact]
    public void Un_virement_concerne_ses_deux_comptes()
    {
        var transfer = Transfer(1, 1, 2);

        Assert.True(OperationSelections.Concerns(transfer, 1));
        Assert.True(OperationSelections.Concerns(transfer, 2));
        Assert.False(OperationSelections.Concerns(transfer, 3));
        Assert.True(OperationSelections.Concerns(transfer, null));
        Assert.Single(OperationSelections.Recent([transfer], Today, 5, 2));
    }
}
