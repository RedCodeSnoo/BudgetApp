using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les sous-opérations (§10, §20.3) : stockage avec l'opération (atomique), modification, suppression, revalidation quand le montant
// baisse, somme égale ou supérieure, type sans sous-opérations, catégorie supprimée, recherche par catégorie (résultat distinct, filtres du
// parent), dépenses par catégorie sans double comptage. Base temporaire dédiée pour le stockage.
public sealed class SubOperationsTests : IDisposable
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private readonly OperationsDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private static SplitPart P(string name, long? category, long cents) => new(name, category, Money.FromCents(cents));

    [Fact]
    public void Une_depense_detaillee_est_enregistree_avec_ses_sous_operations_dans_l_ordre()
    {
        var account = _db.NewAccount("Courant");
        var courses = _db.NewCategory("Courses");
        var boissons = _db.NewCategory("Boissons");
        var legumes = _db.NewCategory("Légumes");

        var result = _db.Operations.CreateOperation(
            Input(OperationType.Expense, "Courses du samedi", 20000, Today, account.Id, null, courses.Id), Today, null,
            [P("  Eau ", boissons.Id, 300), P("Légumes", legumes.Id, 1000)]);

        Assert.True(result.IsSaved);
        var parts = _db.Operations.GetSplitsOf(result.Operation!.Id);
        Assert.Equal(["Eau", "Légumes"], parts.Select(p => p.Name));
        Assert.Equal([300L, 1000L], parts.Select(p => p.Amount.Cents));
        Assert.Equal(parts, _db.Operations.GetSplits()[result.Operation.Id]);
    }

    [Fact]
    public void Une_somme_superieure_au_parent_est_refusee_sans_rien_ecrire_et_une_somme_egale_acceptee()
    {
        var account = _db.NewAccount("Courant");
        var c = _db.NewCategory("Courses");

        var refused = _db.Operations.CreateOperation(Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("A", c.Id, 600), P("B", c.Id, 401)]);
        var equal = _db.Operations.CreateOperation(Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("A", c.Id, 600), P("B", c.Id, 400)]);

        Assert.Equal(OperationSaveStatus.SplitInvalid, refused.Status);
        Assert.Equal([SplitError.TotalExceedsParent], refused.SplitErrors);
        Assert.True(equal.IsSaved);
        Assert.Single(_db.Operations.GetOperations());
    }

    [Fact]
    public void Les_refus_de_saisie_des_sous_operations_sont_rendus()
    {
        var account = _db.NewAccount("Courant");
        var income = _db.NewCategory("Salaire", CategoryKind.Income);

        var result = _db.Operations.CreateOperation(
            Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("", income.Id, 0), P("B", null, 10)]);

        Assert.Equal(OperationSaveStatus.SplitInvalid, result.Status);
        Assert.Contains(SplitError.NameEmpty, result.SplitErrors);
        Assert.Contains(SplitError.AmountNotPositive, result.SplitErrors);
        Assert.Contains(SplitError.CategoryKindMismatch, result.SplitErrors);
        Assert.Contains(SplitError.CategoryMissing, result.SplitErrors);
    }

    [Fact]
    public void Un_virement_ne_peut_pas_avoir_de_sous_operations()
    {
        var a = _db.NewAccount("A");
        var b = _db.NewAccount("B");
        var c = _db.NewCategory("Courses");

        var result = _db.Operations.CreateOperation(TransferInput(a.Id, b.Id), Today, null, [P("A", c.Id, 100)]);

        Assert.Equal([SplitError.NotAllowedForType], result.SplitErrors);
    }

    [Fact]
    public void Modifier_remplace_retire_ou_garde_les_sous_operations()
    {
        var account = _db.NewAccount("Courant");
        var c = _db.NewCategory("Courses");
        var id = _db.Operations.CreateOperation(Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("A", c.Id, 600)]).Operation!.Id;

        _db.Operations.UpdateOperation(id, Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("B", c.Id, 100), P("C", c.Id, 200)]);
        Assert.Equal(["B", "C"], _db.Operations.GetSplitsOf(id).Select(p => p.Name));

        _db.Operations.UpdateOperation(id, Input(OperationType.Expense, "Y", 900, Today, account.Id), Today);
        Assert.Equal(2, _db.Operations.GetSplitsOf(id).Count);

        _db.Operations.UpdateOperation(id, Input(OperationType.Expense, "Y", 900, Today, account.Id), Today, null, []);
        Assert.Empty(_db.Operations.GetSplitsOf(id));
    }

    [Fact]
    public void Baisser_le_montant_sous_la_somme_des_sous_operations_est_refuse()
    {
        var account = _db.NewAccount("Courant");
        var c = _db.NewCategory("Courses");
        var id = _db.Operations.CreateOperation(Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("A", c.Id, 600)]).Operation!.Id;

        var result = _db.Operations.UpdateOperation(id, Input(OperationType.Expense, "X", 500, Today, account.Id), Today);

        Assert.Equal(OperationSaveStatus.SplitInvalid, result.Status);
        Assert.Equal(1000, _db.Operations.GetOperation(id)!.Amount.Cents);
    }

    [Fact]
    public void Changer_une_depense_detaillee_en_revenu_exige_des_categories_de_revenu()
    {
        var account = _db.NewAccount("Courant");
        var c = _db.NewCategory("Courses");
        var id = _db.Operations.CreateOperation(Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("A", c.Id, 600)]).Operation!.Id;

        var result = _db.Operations.UpdateOperation(id, Input(OperationType.Income, "X", 1000, Today, account.Id), Today);

        Assert.Equal([SplitError.CategoryKindMismatch], result.SplitErrors);
    }

    [Fact]
    public void Supprimer_l_operation_supprime_ses_sous_operations_et_une_categorie_supprimee_les_laisse_sans_categorie()
    {
        var account = _db.NewAccount("Courant");
        var c = _db.NewCategory("Courses");
        var keep = _db.Operations.CreateOperation(Input(OperationType.Expense, "X", 1000, Today, account.Id), Today, null, [P("A", c.Id, 600)]).Operation!.Id;
        var gone = _db.Operations.CreateOperation(Input(OperationType.Expense, "Y", 1000, Today, account.Id), Today, null, [P("B", c.Id, 600)]).Operation!.Id;

        Assert.True(_db.Operations.IsCategoryUsed(c.Id));
        _db.Operations.DeleteOperation(gone);
        _db.Categories.DeleteCategory(c.Id);

        Assert.False(_db.Operations.GetSplits().ContainsKey(gone));
        Assert.Null(_db.Operations.GetSplitsOf(keep).Single().CategoryId);
    }

    [Fact]
    public void Une_categorie_utilisee_seulement_par_une_sous_operation_est_utilisee()
    {
        var account = _db.NewAccount("Courant");
        var parent = _db.NewCategory("Courses");
        var part = _db.NewCategory("Légumes");
        _db.Operations.CreateOperation(Input(OperationType.Expense, "X", 1000, Today, account.Id, null, parent.Id), Today, null, [P("A", part.Id, 600)]);

        Assert.True(_db.Operations.IsCategoryUsed(part.Id));
    }

    [Fact]
    public void Les_depenses_par_categorie_attribuent_les_sous_operations_sans_double_comptage()
    {
        var parent = Operation(1, OperationType.Expense, 20000, categoryId: 10);
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>> { [1] = [P("Eau", 20, 300), P("Viande", 30, 2300)] };

        var lines = SpendingLines.From([parent], Today, splits);
        var period = Core.Periods.CalendarPeriods.MonthContaining(Today);

        Assert.Equal(20000, SpendingLines.Total(lines, period).Cents);
        Assert.Equal(17400, SpendingLines.Total(lines, period, 10).Cents);
        Assert.Equal(300, SpendingLines.Total(lines, period, 20).Cents);
        Assert.Equal(2300, SpendingLines.Total(lines, period, 30).Cents);
    }

    [Fact]
    public void La_recherche_par_categorie_retrouve_la_sous_operation_comme_resultat_distinct()
    {
        var parent = Operation(1, OperationType.Expense, 20000, D(2026, 11, 1), 1, categoryId: 10) with { Description = "Courses du samedi" };
        var alone = Operation(2, OperationType.Expense, 500, D(2026, 11, 2), 1, categoryId: 20) with { Description = "Achat de légumes" };
        var other = Operation(3, OperationType.Expense, 700, D(2026, 11, 3), 2, categoryId: 10) with { Description = "Autre" };
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>>
        {
            [1] = [P("Légumes", 20, 1000), P("Eau", 30, 300)],
            [3] = [P("Légumes bio", 20, 200)],
        };
        var names = new Dictionary<long, string>();

        var byCategory = new OperationFilter(CategoryId: 20).ApplyWithParts([parent, alone, other], splits, names, names);
        var byCategoryAndAccount = new OperationFilter(CategoryId: 20, AccountId: 2).ApplyWithParts([parent, alone, other], splits, names, names);
        var byDate = new OperationFilter(CategoryId: 20, From: D(2026, 11, 2)).ApplyWithParts([parent, alone, other], splits, names, names);
        var byAmount = new OperationFilter(CategoryId: 20, MinAmount: Money.FromCents(900)).ApplyWithParts([parent, alone, other], splits, names, names);
        var byMaxAmount = new OperationFilter(CategoryId: 20, MaxAmount: Money.FromCents(500)).ApplyWithParts([parent, alone, other], splits, names, names);

        Assert.Equal([(1L, "Légumes"), (2L, (string?)null), (3L, "Légumes bio")], byCategory.Select(m => (m.Operation.Id, m.Part?.Name)));
        Assert.Equal([(3L, "Légumes bio")], byCategoryAndAccount.Select(m => (m.Operation.Id, m.Part!.Name)));
        Assert.Equal([2L, 3L], byDate.Select(m => m.Operation.Id));
        Assert.Equal([(1L, "Légumes")], byAmount.Select(m => (m.Operation.Id, m.Part!.Name)));
        // Le montant comparé est celui de la sous-opération (2 €), pas celui du parent (7 €).
        Assert.Equal([(2L, (string?)null), (3L, "Légumes bio")], byMaxAmount.Select(m => (m.Operation.Id, m.Part?.Name)));
    }

    [Fact]
    public void Sans_filtre_de_categorie_les_sous_operations_ne_sont_pas_listees_mais_leur_nom_est_cherche()
    {
        var parent = Operation(1, OperationType.Expense, 20000, categoryId: 10) with { Description = "Courses du samedi" };
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>> { [1] = [P("Pastèque", 20, 1000)] };
        var names = new Dictionary<long, string>();

        Assert.Single(new OperationFilter().ApplyWithParts([parent], splits, names, names));
        var found = Assert.Single(new OperationFilter(Text: "pasteque").ApplyWithParts([parent], splits, names, names));
        Assert.Null(found.Part);
        Assert.Empty(new OperationFilter(Text: "melon").ApplyWithParts([parent], splits, names, names));
    }

    [Fact]
    public void Le_filtre_sans_categorie_retrouve_une_sous_operation_dont_la_categorie_a_ete_supprimee()
    {
        var parent = Operation(1, OperationType.Expense, 20000, categoryId: 10);
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>> { [1] = [P("Orpheline", null, 1000)] };
        var names = new Dictionary<long, string>();

        var found = Assert.Single(new OperationFilter(WithoutCategory: true).ApplyWithParts([parent], splits, names, names));

        Assert.Equal("Orpheline", found.Part!.Name);
    }
}
