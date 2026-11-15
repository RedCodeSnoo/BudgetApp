using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Savings;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le suivi de l'épargne réelle (§7.1, §20.8) : comptes d'épargne par type, soldes, total, sous-totaux du patrimoine, évolution
// mensuelle, versements et retraits, virements entre comptes d'épargne neutres, opérations prévues exclues, comptes archivés exclus.
public class SavingsOverviewTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static Account A(long id, long type, long initial = 0, AccountState state = AccountState.Active) =>
        new(id, "Compte " + id, type, Money.FromCents(initial), D(2026, 1, 1), state, "blue", null, null);

    private static readonly AccountType Courant = new(1, "Courant");
    private static readonly AccountType Livret = new(2, "Livret", IsSavings: true);

    // Comptes : 1 courant (1 000 €), 2 livret (5 000 €), 3 livret archivé (700 €), 4 courant.
    private static readonly Account[] Accounts = [A(1, 1, 100000), A(2, 2, 500000), A(3, 2, 70000, AccountState.Archived), A(4, 1)];

    private static IReadOnlySet<long> Ids => SavingsOverview.SavingsAccountIds(Accounts, [Courant, Livret]);

    [Fact]
    public void Un_compte_est_d_epargne_si_son_type_est_d_epargne()
    {
        Assert.Equal(new HashSet<long> { 2, 3 }, Ids);
    }

    [Fact]
    public void Le_solde_et_le_total_de_l_epargne_suivent_les_versements_et_retraits()
    {
        var ops = new[]
        {
            Transfer(1, 1, 2, 20000, D(2026, 10, 5)),
            Transfer(2, 2, 1, 5000, D(2026, 10, 20)),
            Transfer(3, 1, 2, 99999, D(2026, 12, 1)), // prévu : ne compte pas
        };

        var balances = SavingsOverview.Balances(Accounts, Ids, ops, Today);

        var only = Assert.Single(balances); // le livret archivé est exclu
        Assert.Equal(515000, only.Balance.Cents);
    }

    [Fact]
    public void Le_patrimoine_est_presente_avec_ses_sous_totaux_sans_changer_avec_un_virement()
    {
        var before = SavingsOverview.Split(Accounts, Ids, [], Today);
        var after = SavingsOverview.Split(Accounts, Ids, [Transfer(1, 1, 2, 20000, D(2026, 10, 5))], Today);

        Assert.Equal((100000L, 500000L, 600000L), (before.Current.Cents, before.Savings.Cents, before.Total.Cents));
        Assert.Equal((80000L, 520000L, 600000L), (after.Current.Cents, after.Savings.Cents, after.Total.Cents));
    }

    [Fact]
    public void Les_mouvements_d_une_periode_distinguent_versements_retraits_interets_et_depenses()
    {
        var accounts = Accounts.Append(A(5, 2, 0)).ToArray();
        var ids = SavingsOverview.SavingsAccountIds(accounts, [Courant, Livret]);
        var november = CalendarPeriods.MonthContaining(Today);
        var ops = new[]
        {
            Transfer(1, 1, 2, 20000, D(2026, 11, 1)),
            Transfer(2, 2, 1, 5000, D(2026, 11, 2)),
            Transfer(3, 2, 5, 7777, D(2026, 11, 3)), // entre deux comptes d'épargne : neutre
            Operation(4, OperationType.Income, 1234, D(2026, 11, 3), 2),
            Operation(5, OperationType.Expense, 1000, D(2026, 11, 4), 2),
            Operation(6, OperationType.Income, 9999, D(2026, 11, 4), 1), // revenu d'un compte courant : hors épargne
            Transfer(7, 1, 2, 30000, D(2026, 10, 31)), // autre mois
            Transfer(8, 1, 2, 30000, D(2026, 11, 20)), // prévu
            Operation(9, OperationType.Adjustment, 500, D(2026, 11, 1), 2),
        };

        var flows = SavingsOverview.Flows(ops, ids, november, Today);

        Assert.Equal((20000L, 5000L, 1234L, 1000L, 15234L), (flows.Deposits.Cents, flows.Withdrawals.Cents, flows.Income.Cents, flows.Expenses.Cents, flows.Net.Cents));
    }

    [Fact]
    public void Un_virement_conserve_d_un_compte_supprime_vers_l_epargne_est_un_versement()
    {
        var kept = Operation(1, OperationType.Transfer, 4000, D(2026, 11, 1), null, 2, DeletedAccountMark.SourceDeleted);

        Assert.Equal(4000, SavingsOverview.Flows([kept], Ids, CalendarPeriods.MonthContaining(Today), Today).Deposits.Cents);
    }

    [Fact]
    public void L_evolution_donne_le_solde_de_fin_de_mois_et_celui_du_jour_pour_le_mois_en_cours()
    {
        var ops = new[]
        {
            Transfer(1, 1, 2, 10000, D(2026, 9, 15)),
            Transfer(2, 1, 2, 10000, D(2026, 10, 31)),
            Transfer(3, 1, 2, 10000, D(2026, 11, 2)),
            Transfer(4, 1, 2, 10000, D(2026, 11, 30)), // prévu
        };

        var points = SavingsOverview.Evolution(Accounts, Ids, ops, Today, 3);

        Assert.Equal([D(2026, 9, 30), D(2026, 10, 31), Today], points.Select(p => p.Date));
        Assert.Equal([510000L, 520000L, 530000L], points.Select(p => p.Total.Cents));
    }

    [Fact]
    public void L_evolution_change_d_annee_et_refuse_un_nombre_de_mois_nul()
    {
        var points = SavingsOverview.Evolution(Accounts, Ids, [], D(2026, 2, 10), 3);

        Assert.Equal([D(2025, 12, 31), D(2026, 1, 31), D(2026, 2, 10)], points.Select(p => p.Date));
        Assert.Throws<ArgumentOutOfRangeException>(() => SavingsOverview.Evolution(Accounts, Ids, [], Today, 0));
    }

    [Fact]
    public void Un_total_trop_grand_leve_une_erreur_explicite()
    {
        var huge = new[] { A(10, 2, long.MaxValue), A(11, 2, long.MaxValue) };
        var ids = SavingsOverview.SavingsAccountIds(huge, [Livret]);

        Assert.Throws<OverflowException>(() => SavingsOverview.Split(huge, ids, [], Today));
    }
}
