using BudgetApp.Core.Categories;

namespace BudgetApp.Tests;

// Protège l'ordre d'affichage des catégories : dépenses avant revenus, actives avant inactives, puis clé de tri des noms
// (sans accents ni casse, comparaison ordinale), forme sans accent avant forme accentuée, puis identifiant.
public class CategoryOrderingTests
{
    private static List<string> SortedNames(params Category[] categories) =>
        categories.OrderBy(c => c, CategoryOrdering.Instance).Select(c => c.Name).ToList();

    [Fact]
    public void Les_depenses_precedent_les_revenus()
    {
        var sorted = SortedNames(
            CategoryTestData.Category(1, "Abeille", CategoryKind.Income),
            CategoryTestData.Category(2, "Zèbre"),
            CategoryTestData.Category(3, "Banque", CategoryKind.Income),
            CategoryTestData.Category(4, "Courses"));

        Assert.Equal(new[] { "Courses", "Zèbre", "Abeille", "Banque" }, sorted);
    }

    [Fact]
    public void Dans_un_type_les_actives_precedent_les_inactives()
    {
        var sorted = SortedNames(
            CategoryTestData.Category(1, "Abeille", state: CategoryState.Inactive),
            CategoryTestData.Category(2, "Zèbre"),
            CategoryTestData.Category(3, "Banque"));

        Assert.Equal(new[] { "Banque", "Zèbre", "Abeille" }, sorted);
    }

    [Fact]
    public void Le_type_l_emporte_sur_l_etat()
    {
        var sorted = SortedNames(
            CategoryTestData.Category(1, "Salaire", CategoryKind.Income),
            CategoryTestData.Category(2, "Ancienne", state: CategoryState.Inactive));

        Assert.Equal(new[] { "Ancienne", "Salaire" }, sorted);
    }

    [Fact]
    public void L_ordre_alphabetique_ignore_les_accents_et_la_casse()
    {
        var sorted = SortedNames(
            CategoryTestData.Category(1, "zèbre"),
            CategoryTestData.Category(2, "Abeille"),
            CategoryTestData.Category(3, "école"),
            CategoryTestData.Category(4, "Éclair"),
            CategoryTestData.Category(5, "Banque"));

        Assert.Equal(new[] { "Abeille", "Banque", "Éclair", "école", "zèbre" }, sorted);
    }

    [Fact]
    public void La_forme_sans_accent_precede_la_forme_accentuee()
    {
        var sorted = SortedNames(
            CategoryTestData.Category(1, "Épargne"),
            CategoryTestData.Category(2, "Epargne"));

        Assert.Equal(new[] { "Epargne", "Épargne" }, sorted);
    }

    [Fact]
    public void Deux_noms_de_meme_cle_sont_departages_par_l_identifiant()
    {
        var sorted = new[]
        {
            CategoryTestData.Category(9, "Autre"),
            CategoryTestData.Category(3, "autre"),
        }.OrderBy(c => c, CategoryOrdering.Instance).Select(c => c.Id).ToList();

        Assert.Equal(new long[] { 3, 9 }, sorted);
    }

    [Fact]
    public void L_ordre_ne_depend_pas_de_la_culture_de_la_machine()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            var results = new List<string>();
            foreach (var culture in new[] { "fr-FR", "en-US", "tr-TR", "sv-SE" })
            {
                Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo(culture);
                results.Add(string.Join("|", SortedNames(
                    CategoryTestData.Category(1, "iris"),
                    CategoryTestData.Category(2, "Iris"),
                    CategoryTestData.Category(3, "Ärzte"),
                    CategoryTestData.Category(4, "Zèbre"))));
            }

            Assert.Single(results.Distinct());
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void La_comparaison_gere_les_valeurs_nulles_et_l_identite()
    {
        var category = CategoryTestData.Category(1, "A");

        Assert.Equal(0, CategoryOrdering.Instance.Compare(category, category));
        Assert.Equal(0, CategoryOrdering.Instance.Compare(null, null));
        Assert.True(CategoryOrdering.Instance.Compare(null, category) < 0);
        Assert.True(CategoryOrdering.Instance.Compare(category, null) > 0);
    }
}
