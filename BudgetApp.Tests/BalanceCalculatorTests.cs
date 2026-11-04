using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le calcul des soldes (§7, §8, §6.3, points 12 et 37 du §28) : solde initial plus l'effet de chaque opération du compte,
// opérations prévues (datées dans le futur) exclues du solde réel, solde à une date, virements des deux côtés, calcul exact et sans dépassement silencieux.
public class BalanceCalculatorTests
{
    private static Money Real(long initialCents, long accountId, params Operation[] operations) =>
        BalanceCalculator.RealBalance(Money.FromCents(initialCents), accountId, operations, Today);

    [Fact]
    public void Sans_operation_le_solde_est_le_solde_initial()
    {
        Assert.Equal(12345, Real(12345, 1).Cents);
        Assert.Equal(-500, Real(-500, 1).Cents);
        Assert.Equal(0, Real(0, 1).Cents);
    }

    [Fact]
    public void Une_depense_diminue_et_un_revenu_augmente_le_solde()
    {
        var balance = Real(100000, 1,
            Operation(1, OperationType.Expense, 2500),
            Operation(2, OperationType.Income, 40000));

        Assert.Equal(137500, balance.Cents);
    }

    [Fact]
    public void Un_ajustement_ajoute_son_montant_signe()
    {
        Assert.Equal(115000, Real(120000, 1, Operation(1, OperationType.Adjustment, -5000)).Cents);
        Assert.Equal(125000, Real(120000, 1, Operation(1, OperationType.Adjustment, 5000)).Cents);
    }

    [Fact]
    public void Un_virement_diminue_la_source_et_augmente_la_destination()
    {
        var transfer = Transfer(1, source: 1, destination: 2, amountCents: 20000);

        Assert.Equal(80000, Real(100000, 1, transfer).Cents);
        Assert.Equal(70000, Real(50000, 2, transfer).Cents);
    }

    [Fact]
    public void Un_virement_ne_modifie_pas_le_patrimoine_total_des_deux_comptes()
    {
        var transfer = Transfer(1, 1, 2, 20000);

        var total = Real(100000, 1, transfer).Cents + Real(50000, 2, transfer).Cents;

        Assert.Equal(150000, total);
    }

    [Fact]
    public void Un_virement_ne_touche_pas_un_troisieme_compte()
    {
        Assert.Equal(1000, Real(1000, 3, Transfer(1, 1, 2, 20000)).Cents);
    }

    [Fact]
    public void Les_operations_des_autres_comptes_sont_ignorees()
    {
        var balance = Real(1000, 1,
            Operation(1, OperationType.Expense, 300, accountId: 2),
            Operation(2, OperationType.Income, 900, accountId: 3));

        Assert.Equal(1000, balance.Cents);
    }

    [Fact]
    public void Les_soldes_negatifs_sont_calcules_normalement()
    {
        var balance = Real(1000, 1, Operation(1, OperationType.Expense, 5000));

        Assert.Equal(-4000, balance.Cents);
    }

    // ---- Opérations prévues et date

    [Fact]
    public void Une_operation_datee_dans_le_futur_n_affecte_pas_le_solde_reel()
    {
        var balance = Real(1000, 1,
            Operation(1, OperationType.Expense, 300, date: Today.AddDays(1)),
            Operation(2, OperationType.Income, 900, date: Today.AddYears(1)),
            Operation(3, OperationType.Adjustment, 50, date: Today.AddDays(40)));

        Assert.Equal(1000, balance.Cents);
    }

    [Fact]
    public void Une_operation_datee_d_aujourd_hui_est_effective_et_celle_de_demain_est_prevue()
    {
        Assert.Equal(700, Real(1000, 1, Operation(1, OperationType.Expense, 300, date: Today)).Cents);
        Assert.Equal(1000, Real(1000, 1, Operation(1, OperationType.Expense, 300, date: Today.AddDays(1))).Cents);
    }

    [Fact]
    public void Une_operation_prevue_devient_effective_le_jour_de_sa_date()
    {
        var planned = Operation(1, OperationType.Expense, 300, date: new DateOnly(2026, 11, 10));
        var initial = Money.FromCents(1000);

        Assert.Equal(1000, BalanceCalculator.RealBalance(initial, 1, new[] { planned }, new DateOnly(2026, 11, 9)).Cents);
        Assert.Equal(700, BalanceCalculator.RealBalance(initial, 1, new[] { planned }, new DateOnly(2026, 11, 10)).Cents);
        Assert.Equal(700, BalanceCalculator.RealBalance(initial, 1, new[] { planned }, new DateOnly(2026, 12, 31)).Cents);
    }

    [Fact]
    public void Le_solde_a_une_date_inclut_les_operations_jusqu_a_cette_date_incluse()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Expense, 100, date: new DateOnly(2026, 11, 1)),
            Operation(2, OperationType.Expense, 200, date: new DateOnly(2026, 11, 5)),
            Operation(3, OperationType.Income, 1000, date: new DateOnly(2026, 11, 20)),
        };
        var initial = Money.FromCents(5000);

        Assert.Equal(5000, BalanceCalculator.BalanceAt(initial, 1, operations, new DateOnly(2026, 10, 31)).Cents);
        Assert.Equal(4900, BalanceCalculator.BalanceAt(initial, 1, operations, new DateOnly(2026, 11, 1)).Cents);
        Assert.Equal(4700, BalanceCalculator.BalanceAt(initial, 1, operations, new DateOnly(2026, 11, 19)).Cents);
        Assert.Equal(5700, BalanceCalculator.BalanceAt(initial, 1, operations, new DateOnly(2026, 11, 20)).Cents);
    }

    [Fact]
    public void Le_solde_a_une_date_future_inclut_les_operations_prevues_sans_etre_le_solde_reel()
    {
        var operations = new[] { Operation(1, OperationType.Income, 800, date: Today.AddDays(10)) };
        var initial = Money.FromCents(1000);

        Assert.Equal(1000, BalanceCalculator.RealBalance(initial, 1, operations, Today).Cents);
        Assert.Equal(1800, BalanceCalculator.BalanceAt(initial, 1, operations, Today.AddDays(10)).Cents);
    }

    [Fact]
    public void Un_ajustement_modifie_le_solde_a_partir_de_sa_date_sans_changer_le_solde_d_une_date_anterieure()
    {
        var adjustment = Operation(1, OperationType.Adjustment, -5000, date: new DateOnly(2026, 6, 15));
        var initial = Money.FromCents(120000);

        Assert.Equal(120000, BalanceCalculator.BalanceAt(initial, 1, new[] { adjustment }, new DateOnly(2026, 6, 14)).Cents);
        Assert.Equal(115000, BalanceCalculator.BalanceAt(initial, 1, new[] { adjustment }, new DateOnly(2026, 6, 15)).Cents);
        Assert.Equal(115000, Real(120000, 1, adjustment).Cents);
    }

    // ---- Exactitude

    [Fact]
    public void Le_solde_ne_depend_pas_de_l_ordre_des_operations()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Expense, 300),
            Operation(2, OperationType.Income, 900),
            Operation(3, OperationType.Adjustment, -150),
            Transfer(4, 1, 2, 100),
            Transfer(5, 2, 1, 40),
        };
        var initial = Money.FromCents(1000);

        var forward = BalanceCalculator.RealBalance(initial, 1, operations, Today);
        var backward = BalanceCalculator.RealBalance(initial, 1, operations.Reverse(), Today);

        Assert.Equal(forward, backward);
        Assert.Equal(1000 - 300 + 900 - 150 - 100 + 40, forward.Cents);
    }

    [Fact]
    public void Un_dep_assement_passager_n_est_pas_une_erreur_si_le_solde_final_tient_dans_un_entier_64_bits()
    {
        var operations = new[]
        {
            Operation(1, OperationType.Income, 10),
            Operation(2, OperationType.Expense, 10),
        };

        Assert.Equal(long.MaxValue, Real(long.MaxValue, 1, operations).Cents);
    }

    [Fact]
    public void Un_solde_qui_depasse_la_capacite_leve_une_erreur_explicite()
    {
        Assert.Throws<OverflowException>(() => Real(long.MaxValue, 1, Operation(1, OperationType.Income, 1)));
        Assert.Throws<OverflowException>(() => Real(long.MinValue, 1, Operation(1, OperationType.Expense, 1)));
    }

    [Fact]
    public void Le_plus_petit_solde_possible_est_calcule_sans_erreur()
    {
        Assert.Equal(long.MinValue, Real(long.MinValue + 1, 1, Operation(1, OperationType.Expense, 1)).Cents);
    }

    [Fact]
    public void Un_virement_dont_le_compte_source_a_ete_supprime_ne_compte_que_pour_le_destinataire()
    {
        var received = Operation(1, OperationType.Transfer, 20000, accountId: null, destinationAccountId: 2, mark: DeletedAccountMark.SourceDeleted);

        Assert.Equal(70000, Real(50000, 2, received).Cents);
    }

    [Fact]
    public void Un_virement_dont_le_destinataire_a_ete_supprime_garde_son_debit_sur_la_source()
    {
        var sent = Operation(1, OperationType.Transfer, 20000, accountId: 1, destinationAccountId: null, mark: DeletedAccountMark.DestinationDeleted);

        Assert.Equal(80000, Real(100000, 1, sent).Cents);
    }

    [Fact]
    public void Un_virement_d_un_compte_vers_lui_meme_ne_change_rien()
    {
        Assert.Equal(1000, Real(1000, 1, Operation(1, OperationType.Transfer, 500, accountId: 1, destinationAccountId: 1)).Cents);
    }

    [Fact]
    public void La_liste_d_operations_nulle_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => BalanceCalculator.RealBalance(Money.Zero, 1, null!, Today));
        Assert.Throws<ArgumentNullException>(() => BalanceCalculator.BalanceAt(Money.Zero, 1, null!, Today));
    }
}
