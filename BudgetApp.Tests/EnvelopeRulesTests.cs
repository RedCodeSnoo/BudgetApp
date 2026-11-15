using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les règles des enveloppes virtuelles (§7.5, §20.8) : disponible et déficit (exemple 100 € / 130 € / 20 € / 15 €), dépenses affectées
// effectives seulement, dépenses non affectées sans effet, retraits plafonnés, couverture, objectif, historique, règle de catégorie.
public class EnvelopeRulesTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static Envelope E(long id = 1, long? targetCents = null) =>
        new(id, "Vacances", null, targetCents is { } t ? Money.FromCents(t) : null, null, null, D(2026, 1, 1));

    private static EnvelopeMovement M(long id, long cents, EnvelopeMovementKind kind = EnvelopeMovementKind.Contribution, long envelope = 1) =>
        new(id, envelope, D(2026, 10, 1), kind, Money.FromCents(cents), null);

    [Fact]
    public void L_exemple_du_cahier_des_charges_deficit_puis_contributions()
    {
        var envelope = E();
        var expense = new[] { Operation(1, OperationType.Expense, 13000) };

        var step1 = EnvelopeRules.Status(envelope, [M(1, 10000)], expense);
        var step2 = EnvelopeRules.Status(envelope, [M(1, 10000), M(2, 2000)], expense);
        var step3 = EnvelopeRules.Status(envelope, [M(1, 10000), M(2, 2000), M(3, 1500)], expense);

        Assert.Equal((0L, 3000L), (step1.Available.Cents, step1.Deficit.Cents));
        Assert.True(step1.HasDeficit);
        Assert.Equal((0L, 1000L), (step2.Available.Cents, step2.Deficit.Cents));
        Assert.Equal((500L, 0L), (step3.Available.Cents, step3.Deficit.Cents));
        Assert.False(step3.HasDeficit);
    }

    [Fact]
    public void Seules_les_depenses_effectives_affectees_a_l_enveloppe_comptent()
    {
        var ops = new[]
        {
            Operation(1, OperationType.Expense, 1000),
            Operation(2, OperationType.Expense, 2000), // non affectée
            Operation(3, OperationType.Expense, 4000, D(2026, 12, 1)), // prévue
            Operation(4, OperationType.Expense, 8000), // autre enveloppe
            Operation(5, OperationType.Income, 16000), // association orpheline sur un revenu
        };
        var assignments = new Dictionary<long, long> { [1] = 1, [3] = 1, [4] = 2, [5] = 1 };

        var assigned = EnvelopeRules.AssignedExpenses(1, ops, assignments, Today);

        Assert.Equal([1L], assigned.Select(o => o.Id));
        Assert.Equal(1000, EnvelopeRules.Status(E(), [M(1, 50000)], assigned).Spent.Cents);
    }

    [Fact]
    public void Les_mouvements_d_une_autre_enveloppe_et_les_retraits_sont_comptes_correctement()
    {
        var status = EnvelopeRules.Status(E(), [M(1, 10000), M(2, 3000, EnvelopeMovementKind.Withdrawal), M(3, 99999, envelope: 2)], []);

        Assert.Equal((10000L, 3000L, 7000L), (status.Contributed.Cents, status.Withdrawn.Cents, status.Available.Cents));
    }

    [Fact]
    public void Un_retrait_ne_depasse_jamais_le_disponible_et_un_montant_doit_etre_positif()
    {
        var available = Money.FromCents(5000);

        Assert.Empty(EnvelopeRules.ValidateMovement(EnvelopeMovementKind.Withdrawal, Money.FromCents(5000), null, available));
        Assert.Equal([EnvelopeError.WithdrawalExceedsAvailable], EnvelopeRules.ValidateMovement(EnvelopeMovementKind.Withdrawal, Money.FromCents(5001), null, available));
        Assert.Empty(EnvelopeRules.ValidateMovement(EnvelopeMovementKind.Contribution, Money.FromCents(999999), null, available));
        Assert.Equal([EnvelopeError.AmountNotPositive], EnvelopeRules.ValidateMovement(EnvelopeMovementKind.Contribution, Money.Zero, null, available));
        Assert.Equal([EnvelopeError.NoteInvalid], EnvelopeRules.ValidateMovement(EnvelopeMovementKind.Contribution, Money.FromCents(1), new string('x', 5000), available));
    }

    [Fact]
    public void La_progression_vers_l_objectif_est_en_dixiemes_de_pour_cent()
    {
        Assert.Equal(452, EnvelopeRules.Status(E(targetCents: 100000), [M(1, 45200)], []).ProgressTenths);
        Assert.True(EnvelopeRules.Status(E(targetCents: 100000), [M(1, 120000)], []).TargetReached);
        Assert.Null(EnvelopeRules.Status(E(), [M(1, 45200)], []).ProgressTenths);
        Assert.Equal(0, EnvelopeRules.Status(E(targetCents: 100000), [], [Operation(1, OperationType.Expense, 500)]).ProgressTenths);
    }

    [Fact]
    public void La_couverture_compare_le_reserve_aux_soldes_des_comptes_actifs()
    {
        var statuses = new[]
        {
            EnvelopeRules.Status(E(1), [M(1, 50000)], []),
            EnvelopeRules.Status(E(2), [M(2, 10000, envelope: 2)], [Operation(9, OperationType.Expense, 30000)]), // déficit : ne réserve rien
        };

        var ok = EnvelopeRules.Coverage(statuses, Money.FromCents(200000));
        var exceeded = EnvelopeRules.Coverage(statuses, Money.FromCents(40000));

        Assert.Equal((50000L, 150000L), (ok.Reserved.Cents, ok.FreeFunds.Cents));
        Assert.False(ok.IsExceeded);
        Assert.True(exceeded.IsExceeded);
        Assert.Equal(-10000, exceeded.FreeFunds.Cents);
    }

    [Fact]
    public void L_historique_est_du_plus_recent_au_plus_ancien_avec_des_montants_signes()
    {
        var movements = new[]
        {
            new EnvelopeMovement(1, 1, D(2026, 9, 1), EnvelopeMovementKind.Contribution, Money.FromCents(10000), "Prime"),
            new EnvelopeMovement(2, 1, D(2026, 11, 1), EnvelopeMovementKind.Withdrawal, Money.FromCents(2000), null),
        };

        var history = EnvelopeRules.History(movements, [Operation(7, OperationType.Expense, 3000, D(2026, 10, 1))]);

        Assert.Equal([D(2026, 11, 1), D(2026, 10, 1), D(2026, 9, 1)], history.Select(h => h.Date));
        Assert.Equal([-2000L, -3000L, 10000L], history.Select(h => h.SignedAmount.Cents));
        Assert.Equal("Contribution · Prime", history[2].Label);
        Assert.Equal("Dépense · Opération", history[1].Label);
        Assert.Equal(7, history[1].OperationId);
    }

    [Fact]
    public void Validation_du_nom_de_la_couleur_et_de_l_objectif()
    {
        Assert.True(EnvelopeRules.Validate(new EnvelopeInput("  Vacances ", "blue", Money.FromCents(1), null, null)).IsValid);
        Assert.Equal("Vacances", EnvelopeRules.Validate(new EnvelopeInput("  Vacances ", null, null, null, null)).Valid!.Name);
        Assert.Contains(EnvelopeError.NameInvalid, EnvelopeRules.Validate(new EnvelopeInput(" ", null, null, null, null)).Errors);
        Assert.Contains(EnvelopeError.ColorInvalid, EnvelopeRules.Validate(new EnvelopeInput("A", "fuchsia-inconnu", null, null, null)).Errors);
        Assert.Contains(EnvelopeError.TargetNotPositive, EnvelopeRules.Validate(new EnvelopeInput("A", null, Money.Zero, null, null)).Errors);
    }

    [Fact]
    public void La_regle_de_categorie_propose_l_enveloppe_correspondante()
    {
        var envelopes = new[] { E(1) with { RuleCategoryId = 10 }, E(2) };

        Assert.Equal(1, EnvelopeRules.SuggestedFor(10, envelopes));
        Assert.Null(EnvelopeRules.SuggestedFor(11, envelopes));
        Assert.Null(EnvelopeRules.SuggestedFor(null, envelopes));
    }
}
