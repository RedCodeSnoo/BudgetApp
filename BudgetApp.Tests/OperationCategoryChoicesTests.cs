using BudgetApp.Core.Categories;
using BudgetApp.Core.Operations;

namespace BudgetApp.Tests;

// Protège les catégories proposées pour une dépense ou un revenu (point 25 du §28) : type compatible, catégories inactives exclues
// sauf celle que l'opération modifiée porte déjà, aucune catégorie pour un virement ou un ajustement, ordre conservé.
public class OperationCategoryChoicesTests
{
    private static Category Cat(long id, CategoryKind kind, CategoryState state = CategoryState.Active) =>
        new(id, "Catégorie " + id, kind, state, null, null);

    private static readonly Category[] All =
    [
        Cat(1, CategoryKind.Expense),
        Cat(2, CategoryKind.Income),
        Cat(3, CategoryKind.Expense, CategoryState.Inactive),
        Cat(4, CategoryKind.Income, CategoryState.Inactive),
        Cat(5, CategoryKind.Expense),
    ];

    private static IEnumerable<long> Ids(OperationType type, long? current = null) =>
        OperationCategoryChoices.For(type, All, current).Select(category => category.Id);

    [Fact]
    public void Une_depense_ne_propose_que_les_categories_de_depense_actives_dans_l_ordre_recu()
    {
        Assert.Equal([1L, 5], Ids(OperationType.Expense));
    }

    [Fact]
    public void Un_revenu_ne_propose_que_les_categories_de_revenu_actives()
    {
        Assert.Equal([2L], Ids(OperationType.Income));
    }

    [Fact]
    public void La_categorie_inactive_deja_portee_reste_proposee_dans_son_ordre()
    {
        Assert.Equal([1L, 3, 5], Ids(OperationType.Expense, current: 3));
        Assert.Equal([2L, 4], Ids(OperationType.Income, current: 4));
    }

    [Fact]
    public void La_categorie_portee_n_est_pas_proposee_si_son_type_ne_convient_pas()
    {
        // Passage d'une dépense à un revenu : la catégorie de dépense portée n'est plus compatible.
        Assert.Equal([2L], Ids(OperationType.Income, current: 3));
        Assert.Equal([1L, 5], Ids(OperationType.Expense, current: 4));
    }

    [Theory]
    [InlineData(OperationType.Transfer)]
    [InlineData(OperationType.Adjustment)]
    public void Un_virement_ou_un_ajustement_n_ont_jamais_de_categorie(OperationType type)
    {
        Assert.Empty(Ids(type, current: 1));
    }

    [Fact]
    public void Le_type_de_categorie_associe_a_chaque_type_d_operation()
    {
        Assert.Equal(CategoryKind.Expense, OperationCategoryChoices.KindFor(OperationType.Expense));
        Assert.Equal(CategoryKind.Income, OperationCategoryChoices.KindFor(OperationType.Income));
        Assert.Null(OperationCategoryChoices.KindFor(OperationType.Transfer));
        Assert.Null(OperationCategoryChoices.KindFor(OperationType.Adjustment));
    }

    [Fact]
    public void Une_liste_vide_donne_un_resultat_vide_et_un_argument_nul_leve_une_exception()
    {
        Assert.Empty(OperationCategoryChoices.For(OperationType.Expense, [], null));
        Assert.Throws<ArgumentNullException>(() => OperationCategoryChoices.For(OperationType.Expense, null!, null));
    }
}
