using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les règles des opérations (§6.3, §7.4, §8.1, §8.4 ; points 12, 30, 32 et 34 du §28, version 2.9) : écart d'un ajustement et confirmation de solde négatif,
// changement de type, suppression d'un compte et virements, état effectif ou prévu, ordre d'affichage, périmètre « opération sur un compte », valeurs stables des énumérations.
public class OperationRulesTests
{
    // ---- Ajustement

    [Theory]
    [InlineData(115000L, 120000L, -5000L)]
    [InlineData(120000L, 115000L, 5000L)]
    [InlineData(100L, 100L, 0L)]
    [InlineData(-300L, 200L, -500L)]
    [InlineData(0L, -250L, 250L)]
    public void L_ecart_est_le_solde_constate_moins_le_solde_a_la_date(long observed, long atDate, long expected)
    {
        var difference = AdjustmentCalculator.Difference(Money.FromCents(observed), Money.FromCents(atDate));

        Assert.Equal(expected, difference.Cents);
    }

    [Fact]
    public void L_exemple_de_la_specification_donne_moins_cinquante_euros()
    {
        Assert.Equal(-5000, AdjustmentCalculator.Difference(Money.FromCents(115000), Money.FromCents(120000)).Cents);
    }

    [Fact]
    public void Un_ecart_qui_depasse_la_capacite_leve_une_erreur_explicite()
    {
        Assert.Throws<OverflowException>(() => AdjustmentCalculator.Difference(Money.FromCents(long.MinValue), Money.FromCents(1)));
        Assert.Throws<OverflowException>(() => AdjustmentCalculator.Difference(Money.FromCents(long.MaxValue), Money.FromCents(-1)));
    }

    [Theory]
    [InlineData(-1L, true)]
    [InlineData(long.MinValue, true)]
    [InlineData(0L, false)]
    [InlineData(1L, false)]
    public void La_confirmation_est_demandee_seulement_si_le_solde_devient_negatif(long balanceAfter, bool expected)
    {
        Assert.Equal(expected, AdjustmentConfirmation.IsRequired(Money.FromCents(balanceAfter)));
    }

    // ---- Changement de type

    [Theory]
    [InlineData(OperationType.Expense, OperationType.Expense, false, TypeChangeOutcome.Unchanged)]
    [InlineData(OperationType.Income, OperationType.Income, true, TypeChangeOutcome.Unchanged)]
    [InlineData(OperationType.Transfer, OperationType.Transfer, false, TypeChangeOutcome.Unchanged)]
    [InlineData(OperationType.Adjustment, OperationType.Adjustment, false, TypeChangeOutcome.Unchanged)]
    [InlineData(OperationType.Expense, OperationType.Income, false, TypeChangeOutcome.Allowed)]
    [InlineData(OperationType.Income, OperationType.Expense, false, TypeChangeOutcome.Allowed)]
    [InlineData(OperationType.Expense, OperationType.Income, true, TypeChangeOutcome.AllowedClearingCategory)]
    [InlineData(OperationType.Income, OperationType.Expense, true, TypeChangeOutcome.AllowedClearingCategory)]
    public void Le_passage_entre_depense_et_revenu_est_autorise_et_retire_la_categorie_incompatible(
        OperationType from, OperationType to, bool hasCategory, TypeChangeOutcome expected)
    {
        Assert.Equal(expected, TypeChangeRule.Evaluate(from, to, hasCategory));
    }

    [Theory]
    [InlineData(OperationType.Expense, OperationType.Transfer)]
    [InlineData(OperationType.Expense, OperationType.Adjustment)]
    [InlineData(OperationType.Income, OperationType.Transfer)]
    [InlineData(OperationType.Income, OperationType.Adjustment)]
    [InlineData(OperationType.Transfer, OperationType.Expense)]
    [InlineData(OperationType.Transfer, OperationType.Income)]
    [InlineData(OperationType.Transfer, OperationType.Adjustment)]
    [InlineData(OperationType.Adjustment, OperationType.Expense)]
    [InlineData(OperationType.Adjustment, OperationType.Income)]
    [InlineData(OperationType.Adjustment, OperationType.Transfer)]
    public void Le_passage_vers_ou_depuis_un_virement_ou_un_ajustement_est_refuse(OperationType from, OperationType to)
    {
        Assert.Equal(TypeChangeOutcome.Refused, TypeChangeRule.Evaluate(from, to, hasCategory: false));
        Assert.Equal(TypeChangeOutcome.Refused, TypeChangeRule.Evaluate(from, to, hasCategory: true));
    }

    [Fact]
    public void Un_type_inconnu_est_refuse()
    {
        Assert.Equal(TypeChangeOutcome.Refused, TypeChangeRule.Evaluate(OperationType.Expense, (OperationType)99, false));
        Assert.Equal(TypeChangeOutcome.Refused, TypeChangeRule.Evaluate((OperationType)99, OperationType.Income, false));
    }

    // ---- Suppression d'un compte

    [Theory]
    [InlineData(OperationType.Expense)]
    [InlineData(OperationType.Income)]
    [InlineData(OperationType.Adjustment)]
    public void Les_operations_propres_au_compte_supprime_sont_supprimees_avec_lui(OperationType type)
    {
        var operation = Operation(1, type, 1000, accountId: 1);

        Assert.Equal(AccountDeletionEffect.Delete, AccountDeletionRule.EffectOn(operation, 1));
        Assert.Null(AccountDeletionRule.Apply(operation, 1));
    }

    [Theory]
    [InlineData(OperationType.Expense)]
    [InlineData(OperationType.Income)]
    [InlineData(OperationType.Adjustment)]
    [InlineData(OperationType.Transfer)]
    public void Les_operations_d_un_autre_compte_ne_sont_pas_touchees(OperationType type)
    {
        var operation = Operation(1, type, 1000, accountId: 2, destinationAccountId: type == OperationType.Transfer ? 3 : null);

        Assert.Equal(AccountDeletionEffect.Unaffected, AccountDeletionRule.EffectOn(operation, 1));
        Assert.Same(operation, AccountDeletionRule.Apply(operation, 1));
    }

    [Fact]
    public void Un_virement_recu_est_conserve_avec_la_mention_compte_d_origine_supprime()
    {
        var transfer = Transfer(1, source: 1, destination: 2, amountCents: 20000);

        var kept = AccountDeletionRule.Apply(transfer, deletedAccountId: 1)!;

        Assert.Equal(AccountDeletionEffect.Keep, AccountDeletionRule.EffectOn(transfer, 1));
        Assert.Null(kept.AccountId);
        Assert.Equal(2, kept.DestinationAccountId);
        Assert.Equal(DeletedAccountMark.SourceDeleted, kept.DeletedMark);
        Assert.Equal(20000, kept.Amount.Cents);
    }

    [Fact]
    public void Un_virement_envoye_garde_son_debit_avec_la_mention_compte_destinataire_supprime()
    {
        var transfer = Transfer(1, source: 1, destination: 2, amountCents: 20000);

        var kept = AccountDeletionRule.Apply(transfer, deletedAccountId: 2)!;

        Assert.Equal(AccountDeletionEffect.Keep, AccountDeletionRule.EffectOn(transfer, 2));
        Assert.Equal(1, kept.AccountId);
        Assert.Null(kept.DestinationAccountId);
        Assert.Equal(DeletedAccountMark.DestinationDeleted, kept.DeletedMark);
        Assert.Equal(20000, kept.Amount.Cents);
    }

    [Fact]
    public void Le_solde_du_compte_conserve_est_identique_avant_et_apres_la_suppression_de_l_autre_compte()
    {
        var transfer = Transfer(1, source: 1, destination: 2, amountCents: 20000);
        var initial = Money.FromCents(100000);

        var before = BalanceCalculator.RealBalance(initial, 1, new[] { transfer }, Today);
        var after = BalanceCalculator.RealBalance(initial, 1, new[] { AccountDeletionRule.Apply(transfer, 2)! }, Today);

        Assert.Equal(before, after);
    }

    [Fact]
    public void Un_virement_dont_les_deux_comptes_sont_supprimes_l_un_apres_l_autre_disparait()
    {
        var transfer = Transfer(1, source: 1, destination: 2);

        var afterFirst = AccountDeletionRule.Apply(transfer, 1)!;

        Assert.Equal(AccountDeletionEffect.Delete, AccountDeletionRule.EffectOn(afterFirst, 2));
        Assert.Null(AccountDeletionRule.Apply(afterFirst, 2));
    }

    [Fact]
    public void La_mention_ne_contient_aucun_nom_de_compte_et_les_autres_champs_sont_conserves()
    {
        var transfer = Operation(1, OperationType.Transfer, 20000, accountId: 1, destinationAccountId: 2) with { Note = "Épargne", Description = "Virement mensuel" };

        var kept = AccountDeletionRule.Apply(transfer, 2)!;

        Assert.Equal("Virement mensuel", kept.Description);
        Assert.Equal("Épargne", kept.Note);
        Assert.Equal(transfer.Date, kept.Date);
        Assert.Equal(transfer.Id, kept.Id);
    }

    [Fact]
    public void Une_operation_nulle_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => AccountDeletionRule.EffectOn(null!, 1));
    }

    // ---- État effectif ou prévu

    [Fact]
    public void Une_operation_datee_d_aujourd_hui_ou_du_passe_est_effective_et_une_future_est_prevue()
    {
        Assert.Equal(OperationState.Effective, OperationStatus.StateOn(Today, Today));
        Assert.Equal(OperationState.Effective, OperationStatus.StateOn(Today.AddDays(-1), Today));
        Assert.Equal(OperationState.Effective, OperationStatus.StateOn(DateOnly.MinValue, Today));
        Assert.Equal(OperationState.Planned, OperationStatus.StateOn(Today.AddDays(1), Today));
        Assert.Equal(OperationState.Planned, OperationStatus.StateOn(DateOnly.MaxValue, Today));
    }

    [Fact]
    public void L_etat_change_le_jour_de_la_date_sans_action()
    {
        var date = new DateOnly(2026, 2, 28);

        Assert.Equal(OperationState.Planned, OperationStatus.StateOn(date, new DateOnly(2026, 2, 27)));
        Assert.Equal(OperationState.Effective, OperationStatus.StateOn(date, new DateOnly(2026, 2, 28)));
    }

    [Fact]
    public void L_etat_traverse_correctement_la_fin_d_annee_et_les_annees_bissextiles()
    {
        Assert.Equal(OperationState.Planned, OperationStatus.StateOn(new DateOnly(2027, 1, 1), new DateOnly(2026, 12, 31)));
        Assert.Equal(OperationState.Effective, OperationStatus.StateOn(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 1)));
        Assert.Equal(OperationState.Planned, OperationStatus.StateOn(new DateOnly(2028, 2, 29), new DateOnly(2028, 2, 28)));
        Assert.Equal(OperationState.Effective, OperationStatus.StateOn(new DateOnly(2028, 2, 29), new DateOnly(2028, 3, 1)));
    }

    // ---- Ordre d'affichage

    [Fact]
    public void Les_operations_sont_triees_de_la_plus_recente_a_la_plus_ancienne_puis_par_creation_decroissante()
    {
        var operations = new[]
        {
            Operation(1, date: new DateOnly(2026, 11, 1)),
            Operation(2, date: new DateOnly(2026, 11, 3)),
            Operation(3, date: new DateOnly(2026, 11, 3)),
            Operation(4, date: new DateOnly(2026, 10, 30)),
        };

        var ids = operations.OrderBy(o => o, OperationOrdering.Instance).Select(o => o.Id).ToList();

        Assert.Equal(new long[] { 3, 2, 1, 4 }, ids);
    }

    [Fact]
    public void La_comparaison_gere_les_valeurs_nulles_et_l_identite()
    {
        var operation = Operation(1);

        Assert.Equal(0, OperationOrdering.Instance.Compare(operation, operation));
        Assert.Equal(0, OperationOrdering.Instance.Compare(null, null));
        Assert.True(OperationOrdering.Instance.Compare(null, operation) < 0);
        Assert.True(OperationOrdering.Instance.Compare(operation, null) > 0);
    }

    // ---- Opération sur un compte (verrou du solde initial)

    [Fact]
    public void Une_operation_concerne_un_compte_comme_compte_concerne_ou_comme_destinataire()
    {
        var expense = Operation(1, accountId: 1);
        var transfer = Transfer(2, 1, 2);

        Assert.True(OperationUsage.InvolvesAccount(expense, 1));
        Assert.False(OperationUsage.InvolvesAccount(expense, 2));
        Assert.True(OperationUsage.InvolvesAccount(transfer, 1));
        Assert.True(OperationUsage.InvolvesAccount(transfer, 2));
        Assert.False(OperationUsage.InvolvesAccount(transfer, 3));
    }

    [Fact]
    public void Une_operation_prevue_ou_un_virement_verrouille_le_solde_initial()
    {
        var planned = Operation(1, date: Today.AddDays(30), accountId: 1);
        var received = Transfer(2, 1, 2);

        Assert.True(OperationUsage.HasOperations(new[] { planned }, 1));
        Assert.False(InitialBalanceRule.CanEdit(AccountState.Active, OperationUsage.HasOperations(new[] { planned }, 1)));
        Assert.False(InitialBalanceRule.CanEdit(AccountState.Active, OperationUsage.HasOperations(new[] { received }, 2)));
        Assert.True(InitialBalanceRule.CanEdit(AccountState.Active, OperationUsage.HasOperations(new[] { planned }, 2)));
        Assert.True(InitialBalanceRule.CanEdit(AccountState.Active, OperationUsage.HasOperations(Array.Empty<Operation>(), 1)));
    }

    [Fact]
    public void Un_virement_dont_le_compte_source_est_supprime_verrouille_encore_le_destinataire()
    {
        var kept = AccountDeletionRule.Apply(Transfer(1, 1, 2), 1)!;

        Assert.True(OperationUsage.HasOperations(new[] { kept }, 2));
        Assert.False(OperationUsage.HasOperations(new[] { kept }, 1));
    }

    // ---- Valeurs stables pour le stockage

    [Fact]
    public void Les_valeurs_des_enumerations_sont_stables_pour_le_stockage()
    {
        Assert.Equal(0, (int)OperationType.Expense);
        Assert.Equal(1, (int)OperationType.Income);
        Assert.Equal(2, (int)OperationType.Transfer);
        Assert.Equal(3, (int)OperationType.Adjustment);
        Assert.Equal(4, Enum.GetValues<OperationType>().Length);
        Assert.Equal(0, (int)DeletedAccountMark.None);
        Assert.Equal(1, (int)DeletedAccountMark.SourceDeleted);
        Assert.Equal(2, (int)DeletedAccountMark.DestinationDeleted);
        Assert.Equal(3, Enum.GetValues<DeletedAccountMark>().Length);
    }

    [Fact]
    public void Les_longueurs_maximales_sont_celles_de_la_specification()
    {
        Assert.Equal(100, OperationLimits.DescriptionMaxLength);
        Assert.Equal(500, OperationLimits.NoteMaxLength);
        Assert.Equal(100, OperationLimits.ReasonMaxLength);
    }
}
