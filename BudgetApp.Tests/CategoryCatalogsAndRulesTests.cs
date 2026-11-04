using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;

namespace BudgetApp.Tests;

// Protège la bibliothèque d'icônes de catégorie (seize clés provisoires, uniques), la règle de modification du type
// (point 25 du §28 : modifiable seulement si aucune opération n'utilise la catégorie) et les valeurs des deux énumérations.
// Le catalogue exact des icônes sera validé avec la maquette de la sous-étape 6.3 : ces tests protègent les effectifs
// et la cohérence, pas les noms choisis.
public class CategoryCatalogsAndRulesTests
{
    [Fact]
    public void La_bibliotheque_contient_seize_icones_distinctes()
    {
        Assert.Equal(16, CategoryIcons.Keys.Count);
        Assert.Equal(16, CategoryIcons.Keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Les_cles_sont_non_vides_en_minuscules_sans_espace()
    {
        foreach (var key in CategoryIcons.Keys)
        {
            Assert.False(string.IsNullOrWhiteSpace(key));
            Assert.Equal(key.ToLowerInvariant(), key);
            Assert.DoesNotContain(' ', key);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("inconnue")]
    [InlineData("GROCERIES")]
    public void Une_cle_inconnue_ou_absente_est_refusee(string? key)
    {
        Assert.False(CategoryIcons.IsValid(key));
    }

    [Fact]
    public void Aucune_icone_de_categorie_n_a_la_cle_d_une_couleur()
    {
        Assert.Empty(CategoryIcons.Keys.Intersect(AccountColors.Keys, StringComparer.Ordinal));
    }

    [Fact]
    public void Une_cle_commune_a_une_icone_de_compte_est_permise_car_la_meme_cle_designe_le_meme_dessin()
    {
        // La seule clé commune aujourd'hui est « travel » : elle réutilise la géométrie déjà dessinée pour les comptes.
        Assert.Equal(new[] { "travel" }, CategoryIcons.Keys.Intersect(AccountIcons.Keys, StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Le_type_n_est_modifiable_que_si_aucune_operation_n_utilise_la_categorie(bool isUsed, bool expected)
    {
        Assert.Equal(expected, CategoryKindRule.CanChange(isUsed));
    }

    [Fact]
    public void Les_valeurs_des_enumerations_sont_stables_pour_le_stockage()
    {
        Assert.Equal(0, (int)CategoryKind.Expense);
        Assert.Equal(1, (int)CategoryKind.Income);
        Assert.Equal(2, Enum.GetValues<CategoryKind>().Length);
        Assert.Equal(0, (int)CategoryState.Active);
        Assert.Equal(1, (int)CategoryState.Inactive);
        Assert.Equal(2, Enum.GetValues<CategoryState>().Length);
    }
}
