using BudgetApp.Core.Accounts;

namespace BudgetApp.Tests;

// Protège les catalogues de couleurs et d'icônes de compte (§7, version 2.7) : dix couleurs, douze icônes, clés uniques.
// Le catalogue exact reste à valider avant son implémentation graphique : ces tests protègent les effectifs et la cohérence, pas les noms choisis.
public class AccountCatalogsTests
{
    [Fact]
    public void La_palette_contient_dix_couleurs_distinctes()
    {
        Assert.Equal(10, AccountColors.Keys.Count);
        Assert.Equal(10, AccountColors.Keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void La_bibliotheque_contient_douze_icones_distinctes()
    {
        Assert.Equal(12, AccountIcons.Keys.Count);
        Assert.Equal(12, AccountIcons.Keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void La_couleur_par_defaut_fait_partie_de_la_palette()
    {
        Assert.True(AccountColors.IsValid(AccountColors.Default));
    }

    [Fact]
    public void Les_cles_sont_non_vides_en_minuscules_sans_espace()
    {
        foreach (var key in AccountColors.Keys.Concat(AccountIcons.Keys))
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
    [InlineData("BLUE")]
    public void Une_cle_inconnue_ou_absente_est_refusee(string? key)
    {
        Assert.False(AccountColors.IsValid(key));
        Assert.False(AccountIcons.IsValid(key));
    }

    [Fact]
    public void Aucune_cle_n_est_commune_aux_couleurs_et_aux_icones()
    {
        Assert.Empty(AccountColors.Keys.Intersect(AccountIcons.Keys, StringComparer.Ordinal));
    }
}
