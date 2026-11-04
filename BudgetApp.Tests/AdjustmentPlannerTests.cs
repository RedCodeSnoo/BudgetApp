using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le calcul d'un ajustement (§8.4, points 23 et 32) : écart = solde constaté − solde à la date de l'ajustement, ajustement modifié exclu
// de son propre solde de référence, montant conservé quand date, compte et solde constaté ne changent pas, solde réel après, confirmation.
public class AdjustmentPlannerTests
{
    private static Money M(long cents) => Money.FromCents(cents);

    private static AdjustmentRequest Request(long observed, DateOnly? date = null, long account = 1) =>
        new(account, date ?? Today, M(observed), "Ajustement", null, null);

    private static Operation Adjustment(long id, long amount, long observed, DateOnly? date = null, long account = 1) =>
        Operation(id, OperationType.Adjustment, amount, date, account) with { ObservedBalance = M(observed) };

    [Fact]
    public void L_ecart_est_le_solde_constate_moins_le_solde_du_compte_a_la_date()
    {
        // Exemple du cahier des charges : solde 1 200 €, constaté 1 150 € → −50 €.
        var plan = AdjustmentPlanner.Plan(M(120000), [], null, Request(115000), Today);

        Assert.Equal(M(120000), plan.BalanceBefore);
        Assert.Equal(M(-5000), plan.Amount);
        Assert.Equal(M(115000), plan.RealBalanceAfter);
        Assert.False(plan.IsAmountKept);
    }

    [Fact]
    public void Le_solde_de_reference_compte_les_operations_jusqu_a_la_date_incluse_et_pas_apres()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Expense, 1000, Today.AddDays(-5)),
            Operation(2, OperationType.Income, 5000, Today.AddDays(-2)),
            Operation(3, OperationType.Expense, 7000, Today.AddDays(-1)),
        };

        var plan = AdjustmentPlanner.Plan(M(10000), operations, null, Request(20000, Today.AddDays(-2)), Today);

        Assert.Equal(M(14000), plan.BalanceBefore);
        Assert.Equal(M(6000), plan.Amount);
        // Aujourd'hui : 10000 − 1000 + 5000 − 7000 = 7000, plus l'ajustement de +6000.
        Assert.Equal(M(13000), plan.RealBalanceAfter);
    }

    [Fact]
    public void Les_operations_d_un_autre_compte_ne_comptent_pas()
    {
        var operations = new[] { Operation(1, OperationType.Expense, 9999, accountId: 2) };

        var plan = AdjustmentPlanner.Plan(M(10000), operations, null, Request(10000), Today);

        Assert.Equal(M(0), plan.Amount);
    }

    [Fact]
    public void Un_virement_recu_ou_envoye_compte_pour_le_compte_de_l_ajustement()
    {
        var operations = new[] { Transfer(1, 1, 2, 3000), Transfer(2, 2, 1, 500) };

        var plan = AdjustmentPlanner.Plan(M(10000), operations, null, Request(8000), Today);

        Assert.Equal(M(7500), plan.BalanceBefore);
        Assert.Equal(M(500), plan.Amount);
    }

    [Fact]
    public void Les_operations_prevues_ne_comptent_pas_dans_le_solde_reel_apres()
    {
        var operations = new[] { Operation(1, OperationType.Expense, 4000, Today.AddDays(10)) };

        var plan = AdjustmentPlanner.Plan(M(10000), operations, null, Request(9000), Today);

        Assert.Equal(M(10000), plan.BalanceBefore);
        Assert.Equal(M(-1000), plan.Amount);
        Assert.Equal(M(9000), plan.RealBalanceAfter);
    }

    [Fact]
    public void Plusieurs_ajustements_le_meme_jour_se_cumulent_dans_l_ordre_de_creation()
    {
        var first = Adjustment(1, -5000, 115000);

        var plan = AdjustmentPlanner.Plan(M(120000), [first], null, Request(110000), Today);

        Assert.Equal(M(115000), plan.BalanceBefore);
        Assert.Equal(M(-5000), plan.Amount);
        Assert.Equal(M(110000), plan.RealBalanceAfter);
    }

    [Fact]
    public void Un_ajustement_modifie_n_entre_pas_dans_son_propre_solde_de_reference()
    {
        var existing = Adjustment(1, -5000, 115000);

        // Date changée : l'écart est recalculé sur un solde qui ne contient pas l'ajustement lui-même.
        var plan = AdjustmentPlanner.Plan(M(120000), [existing], existing, Request(115000, Today.AddDays(-1)), Today);

        Assert.False(plan.IsAmountKept);
        Assert.Equal(M(120000), plan.BalanceBefore);
        Assert.Equal(M(-5000), plan.Amount);
        Assert.Equal(M(115000), plan.RealBalanceAfter);
    }

    [Fact]
    public void Le_montant_est_conserve_quand_date_compte_et_solde_constate_ne_changent_pas()
    {
        // Une opération antérieure a changé depuis la création : le montant existant n'est pas recalculé (point 32(e)).
        var existing = Adjustment(2, -5000, 115000, Today);
        var earlier = Operation(1, OperationType.Expense, 20000, Today.AddDays(-3));

        var plan = AdjustmentPlanner.Plan(M(120000), [earlier, existing], existing, Request(115000, Today), Today);

        Assert.True(plan.IsAmountKept);
        Assert.Equal(M(-5000), plan.Amount);
        Assert.Equal(M(95000), plan.RealBalanceAfter);
    }

    [Theory]
    [InlineData(0, 115001)]
    [InlineData(-1, 115000)]
    public void Le_montant_est_recalcule_si_le_solde_constate_ou_la_date_change(int dayShift, long observed)
    {
        var existing = Adjustment(2, -5000, 115000, Today);

        var plan = AdjustmentPlanner.Plan(M(120000), [existing], existing, Request(observed, Today.AddDays(dayShift)), Today);

        Assert.False(plan.IsAmountKept);
        Assert.Equal(M(observed - 120000), plan.Amount);
    }

    [Fact]
    public void Le_montant_est_recalcule_si_le_compte_change()
    {
        var existing = Adjustment(2, -5000, 115000, Today, account: 1);

        var plan = AdjustmentPlanner.Plan(M(50000), [existing], existing, Request(115000, Today, account: 2), Today);

        Assert.False(plan.IsAmountKept);
        Assert.Equal(M(65000), plan.Amount);
    }

    [Fact]
    public void Un_ancien_ajustement_sans_solde_constate_est_toujours_recalcule()
    {
        var existing = Operation(2, OperationType.Adjustment, -5000, Today, 1);

        var plan = AdjustmentPlanner.Plan(M(120000), [existing], existing, Request(115000), Today);

        Assert.False(plan.IsAmountKept);
    }

    [Theory]
    [InlineData(1000, false)]
    [InlineData(0, false)]
    [InlineData(-1, true)]
    [InlineData(-120000, true)]
    public void La_confirmation_est_demandee_quand_le_solde_reel_apres_est_negatif(long observed, bool expected)
    {
        var plan = AdjustmentPlanner.Plan(M(5000), [], null, Request(observed), Today);

        Assert.Equal(expected, plan.RequiresConfirmation);
    }

    [Fact]
    public void Un_solde_deja_negatif_qui_reste_negatif_demande_aussi_la_confirmation()
    {
        var plan = AdjustmentPlanner.Plan(M(-5000), [], null, Request(-2000), Today);

        Assert.True(plan.RequiresConfirmation);
        Assert.Equal(M(3000), plan.Amount);
    }

    [Fact]
    public void Un_ecart_qui_depasse_la_capacite_leve_une_erreur_explicite()
    {
        Assert.Throws<OverflowException>(() => AdjustmentPlanner.Plan(M(long.MaxValue), [], null, Request(long.MinValue), Today));
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => AdjustmentPlanner.Plan(M(0), null!, null, Request(0), Today));
        Assert.Throws<ArgumentNullException>(() => AdjustmentPlanner.Plan(M(0), [], null, null!, Today));
    }
}
