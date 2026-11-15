using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les règles des sous-opérations (§10, points 1 et 2 tranchés) : parts valides, somme au plus égale au parent, reste
// dans la catégorie du parent, aucune double comptabilisation, seulement pour les dépenses et les revenus.
public class SplitRulesTests
{
    private static Money M(long cents) => Money.FromCents(cents);

    private static readonly IReadOnlyDictionary<long, CategoryKind> Kinds = new Dictionary<long, CategoryKind>
    {
        [10] = CategoryKind.Expense,
        [20] = CategoryKind.Expense,
        [21] = CategoryKind.Expense,
        [30] = CategoryKind.Income,
    };

    [Fact]
    public void Une_liste_vide_est_toujours_valide()
    {
        Assert.Empty(SplitRules.Validate(OperationType.Transfer, M(100), [], Kinds));
    }

    [Fact]
    public void Exemple_du_10_courses_du_samedi()
    {
        var parts = new[] { new SplitPart("Eau", 20, M(300)), new SplitPart("Légumes", 21, M(1000)), new SplitPart("Viande", 20, M(2300)) };

        Assert.Empty(SplitRules.Validate(OperationType.Expense, M(20000), parts, Kinds));

        var lines = SplitRules.Lines(Operation(1, OperationType.Expense, 20000, categoryId: 10), parts);
        Assert.Equal(M(20000).Cents, lines.Sum(line => line.Amount.Cents));
        Assert.Equal(new SplitLine(10, M(16400)), lines[^1]);
    }

    [Fact]
    public void Le_reste_d_une_operation_sans_categorie_reste_sans_categorie()
    {
        var lines = SplitRules.Lines(Operation(1, OperationType.Expense, 1000), [new SplitPart("A", 20, M(400))]);

        Assert.Equal([new SplitLine(20, M(400)), new SplitLine(null, M(600))], lines);
    }

    [Fact]
    public void Une_somme_egale_au_parent_ne_laisse_aucun_reste()
    {
        var lines = SplitRules.Lines(Operation(1, OperationType.Expense, 1000, categoryId: 10), [new SplitPart("A", 20, M(1000))]);

        Assert.Equal([new SplitLine(20, M(1000))], lines);
        Assert.Empty(SplitRules.Validate(OperationType.Expense, M(1000), [new SplitPart("A", 20, M(1000))], Kinds));
    }

    [Fact]
    public void Une_somme_superieure_au_parent_est_refusee()
    {
        var errors = SplitRules.Validate(OperationType.Expense, M(1000), [new SplitPart("A", 20, M(600)), new SplitPart("B", 21, M(401))], Kinds);

        Assert.Equal([SplitError.TotalExceedsParent], errors);
    }

    [Theory]
    [InlineData(OperationType.Transfer)]
    [InlineData(OperationType.Adjustment)]
    public void Les_virements_et_ajustements_n_ont_pas_de_sous_operations(OperationType type)
    {
        Assert.Equal([SplitError.NotAllowedForType], SplitRules.Validate(type, M(1000), [new SplitPart("A", 20, M(100))], Kinds));
    }

    [Fact]
    public void Un_revenu_n_accepte_que_des_categories_de_revenu()
    {
        Assert.Empty(SplitRules.Validate(OperationType.Income, M(1000), [new SplitPart("Prime", 30, M(100))], Kinds));
        Assert.Equal([SplitError.CategoryKindMismatch], SplitRules.Validate(OperationType.Income, M(1000), [new SplitPart("A", 20, M(100))], Kinds));
    }

    [Fact]
    public void Chaque_part_doit_avoir_un_nom_un_montant_positif_et_une_categorie_existante()
    {
        var errors = SplitRules.Validate(OperationType.Expense, M(1000),
        [
            new SplitPart("  ", 20, M(100)),
            new SplitPart(new string('x', SplitRules.NameMaxLength + 1), 20, M(100)),
            new SplitPart("Ok", 99, M(100)),
            new SplitPart("Zéro", 20, M(0)),
            new SplitPart("Négatif", 20, M(-5)),
            new SplitPart("a\nb", 20, M(1)),
        ], Kinds);

        Assert.Equal(
            [SplitError.NameEmpty, SplitError.NameTooLong, SplitError.CategoryMissing, SplitError.AmountNotPositive, SplitError.NameInvalid],
            errors);
    }

    [Fact]
    public void Le_nom_d_une_part_est_normalise()
    {
        Assert.Equal("Eau", SplitRules.NormalizeName("  Eau  "));
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => SplitRules.Validate(OperationType.Expense, M(1), null!, Kinds));
        Assert.Throws<ArgumentNullException>(() => SplitRules.Lines(null!, []));
    }
}
