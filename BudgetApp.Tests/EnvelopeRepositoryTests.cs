using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Envelopes;
using BudgetApp.Infrastructure.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le stockage des enveloppes et des types d'épargne (phase 12) : création, nom unique, règle de catégorie, mouvements, retrait plafonné,
// affectation d'une dépense avec l'opération (atomique), modification et suppression d'une dépense affectée, changement de type, suppression
// d'une enveloppe sans suppression des opérations, type de compte d'épargne. Base temporaire dédiée.
public sealed class EnvelopeRepositoryTests : IDisposable
{
    private readonly OperationsDatabase _db = new();
    private readonly EnvelopeRepository _envelopes;

    public EnvelopeRepositoryTests() => _envelopes = new EnvelopeRepository(_db.Database);

    public void Dispose() => _db.Dispose();

    private Envelope NewEnvelope(string name = "Vacances", long? ruleCategory = null)
    {
        var result = _envelopes.Create(new EnvelopeInput(name, "blue", Money.FromCents(100000), new DateOnly(2027, 7, 1), ruleCategory), Today);
        Assert.True(result.IsSaved, result.Status.ToString());
        return result.Envelope!;
    }

    private EnvelopeStatus StatusOf(long envelopeId)
    {
        var data = _envelopes.GetData();
        var envelope = data.Envelopes.Single(e => e.Id == envelopeId);
        return EnvelopeRules.Status(envelope, data.Movements, EnvelopeRules.AssignedExpenses(envelopeId, _db.Operations.GetOperations(), data.Assignments, Today));
    }

    [Fact]
    public void Une_enveloppe_est_creee_lue_et_son_nom_est_unique_sans_casse()
    {
        var created = NewEnvelope();

        Assert.Equal(created, _envelopes.GetData().Envelopes.Single());
        Assert.Equal(EnvelopeSaveStatus.DuplicateName, _envelopes.Create(new EnvelopeInput("VACANCES", null, null, null, null), Today).Status);
        Assert.Equal(EnvelopeSaveStatus.Invalid, _envelopes.Create(new EnvelopeInput("", null, null, null, null), Today).Status);
    }

    [Fact]
    public void Une_regle_de_categorie_doit_etre_une_categorie_de_depense_unique()
    {
        var expense = _db.NewCategory("Voyages");
        var income = _db.NewCategory("Salaire", Core.Categories.CategoryKind.Income);
        NewEnvelope("Vacances", expense.Id);

        Assert.Equal(EnvelopeSaveStatus.RuleCategoryTaken, _envelopes.Create(new EnvelopeInput("Autre", null, null, null, expense.Id), Today).Status);
        Assert.Equal(EnvelopeSaveStatus.RuleCategoryInvalid, _envelopes.Create(new EnvelopeInput("Autre", null, null, null, income.Id), Today).Status);
        Assert.Equal(EnvelopeSaveStatus.RuleCategoryInvalid, _envelopes.Create(new EnvelopeInput("Autre", null, null, null, 999), Today).Status);
    }

    [Fact]
    public void Supprimer_la_categorie_de_la_regle_retire_la_regle()
    {
        var category = _db.NewCategory("Voyages");
        var envelope = NewEnvelope("Vacances", category.Id);

        _db.Categories.DeleteCategory(category.Id);

        Assert.Null(_envelopes.GetData().Envelopes.Single(e => e.Id == envelope.Id).RuleCategoryId);
    }

    [Fact]
    public void Modifier_une_enveloppe_et_les_refus()
    {
        var envelope = NewEnvelope();
        NewEnvelope("Voiture");

        var updated = _envelopes.Update(envelope.Id, new EnvelopeInput("Été", null, null, null, null));

        Assert.True(updated.IsSaved);
        Assert.Equal(("Été", (Money?)null), (updated.Envelope!.Name, updated.Envelope.Target));
        Assert.Equal(EnvelopeSaveStatus.DuplicateName, _envelopes.Update(envelope.Id, new EnvelopeInput("voiture", null, null, null, null)).Status);
        Assert.Equal(EnvelopeSaveStatus.NotFound, _envelopes.Update(999, new EnvelopeInput("X", null, null, null, null)).Status);
    }

    [Fact]
    public void Contributions_et_retraits_avec_retrait_plafonne_au_disponible()
    {
        var envelope = NewEnvelope();

        Assert.True(_envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Contribution, Money.FromCents(10000), "  Prime ", Today).IsSaved);
        var refused = _envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Withdrawal, Money.FromCents(10001), null, Today);
        Assert.Equal(EnvelopeSaveStatus.Invalid, refused.Status);
        Assert.Equal([EnvelopeError.WithdrawalExceedsAvailable], refused.Errors);
        Assert.True(_envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Withdrawal, Money.FromCents(4000), null, Today).IsSaved);
        Assert.Equal(EnvelopeSaveStatus.NotFound, _envelopes.AddMovement(999, EnvelopeMovementKind.Contribution, Money.FromCents(1), null, Today).Status);

        var data = _envelopes.GetData();
        Assert.Equal("Prime", data.Movements.First().Note);
        Assert.Equal(Today, data.Movements.First().Date);
        Assert.Equal(6000, StatusOf(envelope.Id).Available.Cents);
    }

    [Fact]
    public void Un_retrait_tient_compte_des_depenses_affectees()
    {
        var account = _db.NewAccount("Courant");
        var envelope = NewEnvelope();
        _envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Contribution, Money.FromCents(10000), null, Today);
        _db.Operations.CreateOperation(Input(OperationType.Expense, "Billet", 7000, Today, account.Id), Today, new EnvelopeChoice(envelope.Id));

        Assert.Equal(EnvelopeSaveStatus.Invalid, _envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Withdrawal, Money.FromCents(3001), null, Today).Status);
        Assert.True(_envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Withdrawal, Money.FromCents(3000), null, Today).IsSaved);
    }

    [Fact]
    public void Une_depense_affectee_est_enregistree_avec_son_enveloppe_et_suit_ses_modifications()
    {
        var account = _db.NewAccount("Courant");
        var envelope = NewEnvelope();
        _envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Contribution, Money.FromCents(50000), null, Today);

        var created = _db.Operations.CreateOperation(Input(OperationType.Expense, "Hôtel", 20000, Today, account.Id), Today, new EnvelopeChoice(envelope.Id));
        Assert.Equal(envelope.Id, _db.Operations.GetEnvelopeOf(created.Operation!.Id));
        Assert.Equal(30000, StatusOf(envelope.Id).Available.Cents);

        // Modifier le montant met à jour l'enveloppe ; ne pas passer de choix garde l'affectation.
        _db.Operations.UpdateOperation(created.Operation.Id, Input(OperationType.Expense, "Hôtel", 25000, Today, account.Id), Today);
        Assert.Equal(25000, StatusOf(envelope.Id).Available.Cents);

        // Retirer l'affectation restitue le montant.
        _db.Operations.UpdateOperation(created.Operation.Id, Input(OperationType.Expense, "Hôtel", 25000, Today, account.Id), Today, new EnvelopeChoice(null));
        Assert.Null(_db.Operations.GetEnvelopeOf(created.Operation.Id));
        Assert.Equal(50000, StatusOf(envelope.Id).Available.Cents);
    }

    [Fact]
    public void Supprimer_une_depense_affectee_restitue_le_montant()
    {
        var account = _db.NewAccount("Courant");
        var envelope = NewEnvelope();
        _envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Contribution, Money.FromCents(10000), null, Today);
        var created = _db.Operations.CreateOperation(Input(OperationType.Expense, "Hôtel", 13000, Today, account.Id), Today, new EnvelopeChoice(envelope.Id));
        Assert.Equal(3000, StatusOf(envelope.Id).Deficit.Cents);

        _db.Operations.DeleteOperation(created.Operation!.Id);

        Assert.Equal((10000L, 0L), (StatusOf(envelope.Id).Available.Cents, StatusOf(envelope.Id).Deficit.Cents));
        Assert.Empty(_envelopes.GetData().Assignments);
    }

    [Fact]
    public void Une_depense_qui_devient_un_revenu_perd_son_enveloppe_et_un_revenu_n_est_jamais_affecte()
    {
        var account = _db.NewAccount("Courant");
        var envelope = NewEnvelope();
        var created = _db.Operations.CreateOperation(Input(OperationType.Expense, "Achat", 1000, Today, account.Id), Today, new EnvelopeChoice(envelope.Id));

        _db.Operations.UpdateOperation(created.Operation!.Id, Input(OperationType.Income, "Remboursement", 1000, Today, account.Id), Today, new EnvelopeChoice(envelope.Id));
        var income = _db.Operations.CreateOperation(Input(OperationType.Income, "Salaire", 1000, Today, account.Id), Today, new EnvelopeChoice(envelope.Id));

        Assert.Null(_db.Operations.GetEnvelopeOf(created.Operation.Id));
        Assert.Null(_db.Operations.GetEnvelopeOf(income.Operation!.Id));
    }

    [Fact]
    public void Une_enveloppe_disparue_refuse_l_enregistrement_sans_rien_ecrire()
    {
        var account = _db.NewAccount("Courant");

        var result = _db.Operations.CreateOperation(Input(OperationType.Expense, "Achat", 1000, Today, account.Id), Today, new EnvelopeChoice(999));

        Assert.Equal(OperationSaveStatus.EnvelopeMissing, result.Status);
        Assert.Empty(_db.Operations.GetOperations());
    }

    [Fact]
    public void Supprimer_une_enveloppe_garde_les_operations_sans_enveloppe()
    {
        var account = _db.NewAccount("Courant");
        var envelope = NewEnvelope();
        _envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Contribution, Money.FromCents(10000), null, Today);
        var created = _db.Operations.CreateOperation(Input(OperationType.Expense, "Achat", 1000, Today, account.Id), Today, new EnvelopeChoice(envelope.Id));

        Assert.True(_envelopes.Delete(envelope.Id));

        Assert.Single(_db.Operations.GetOperations());
        Assert.Null(_db.Operations.GetEnvelopeOf(created.Operation!.Id));
        var data = _envelopes.GetData();
        Assert.Empty(data.Envelopes);
        Assert.Empty(data.Movements);
        Assert.False(_envelopes.Delete(envelope.Id));
    }

    [Fact]
    public void Supprimer_un_mouvement_corrige_l_historique()
    {
        var envelope = NewEnvelope();
        _envelopes.AddMovement(envelope.Id, EnvelopeMovementKind.Contribution, Money.FromCents(10000), null, Today);
        var movement = _envelopes.GetData().Movements.Single();

        Assert.True(_envelopes.DeleteMovement(movement.Id));

        Assert.Equal(0, StatusOf(envelope.Id).Available.Cents);
        Assert.False(_envelopes.DeleteMovement(movement.Id));
    }

    [Fact]
    public void Un_type_de_compte_peut_etre_marque_epargne_a_la_creation_ou_a_la_modification()
    {
        var livret = _db.Accounts.CreateType("Livret A", isSavings: true);
        var courant = _db.Accounts.CreateType("Courant bis");

        Assert.True(livret.Type!.IsSavings);
        Assert.False(courant.Type!.IsSavings);
        var renamed = _db.Accounts.RenameType(courant.Type.Id, "PEL", isSavings: true);
        Assert.True(renamed.Type!.IsSavings);
        var kept = _db.Accounts.RenameType(courant.Type.Id, "PEL 2");
        Assert.True(kept.Type!.IsSavings);
        Assert.All(_db.Accounts.GetTypes().Where(t => t.Name is "Livret A" or "PEL 2"), t => Assert.True(t.IsSavings));
        _db.Accounts.RenameType(courant.Type.Id, "PEL 2", isSavings: false);
        Assert.False(_db.Accounts.GetTypes().Single(t => t.Name == "PEL 2").IsSavings);
    }
}
