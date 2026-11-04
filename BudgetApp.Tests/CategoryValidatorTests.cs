using BudgetApp.Core.Categories;

namespace BudgetApp.Tests;

// Protège la validation d'une saisie de catégorie (§9, point 25 du §28) : nom aux règles des comptes, type obligatoire,
// couleur et icône facultatives mais, si elles sont données, choisies dans les catalogues.
// L'unicité du nom parmi les catégories du même type est vérifiée à l'enregistrement (sous-étape 6.2).
public class CategoryValidatorTests
{
    private static CategoryInput Input(
        string? name = "Courses",
        CategoryKind kind = CategoryKind.Expense,
        string? color = null,
        string? icon = null)
    {
        return new CategoryInput(name, kind, color, icon);
    }

    [Fact]
    public void Une_saisie_minimale_sans_couleur_ni_icone_est_valide_et_son_nom_est_normalise()
    {
        var result = CategoryValidator.Validate(Input(name: "  Courses  "));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal("Courses", result.Valid!.Name);
        Assert.Null(result.Valid.ColorKey);
        Assert.Null(result.Valid.IconKey);
    }

    [Theory]
    [InlineData(CategoryKind.Expense)]
    [InlineData(CategoryKind.Income)]
    public void Les_deux_types_sont_acceptes_et_conserves(CategoryKind kind)
    {
        var result = CategoryValidator.Validate(Input(kind: kind));

        Assert.True(result.IsValid);
        Assert.Equal(kind, result.Valid!.Kind);
    }

    [Fact]
    public void Un_type_inconnu_est_refuse()
    {
        var result = CategoryValidator.Validate(Input(kind: (CategoryKind)99));

        Assert.False(result.IsValid);
        Assert.Null(result.Valid);
        Assert.Equal(new[] { CategoryError.KindInvalid }, result.Errors);
    }

    [Fact]
    public void Le_nom_est_normalise_en_NFC()
    {
        var result = CategoryValidator.Validate(Input(name: "Éducation"));

        Assert.Equal("Éducation", result.Valid!.Name);
    }

    [Theory]
    [InlineData(null, CategoryError.NameEmpty)]
    [InlineData("", CategoryError.NameEmpty)]
    [InlineData("   ", CategoryError.NameEmpty)]
    [InlineData("Courses\tbio", CategoryError.NameHasControlCharacter)]
    [InlineData("Courses\nbio", CategoryError.NameHasControlCharacter)]
    public void Un_nom_invalide_est_refuse(string? name, CategoryError expected)
    {
        var result = CategoryValidator.Validate(Input(name: name));

        Assert.False(result.IsValid);
        Assert.Null(result.Valid);
        Assert.Equal(new[] { expected }, result.Errors);
    }

    [Fact]
    public void Un_nom_avec_un_demi_caractere_unicode_isole_est_refuse()
    {
        var result = CategoryValidator.Validate(Input(name: new string(new[] { 'A', (char)0xD800 })));

        Assert.Equal(new[] { CategoryError.NameInvalidText }, result.Errors);
    }

    [Fact]
    public void Un_nom_de_51_caracteres_est_refuse_et_un_nom_de_50_est_accepte()
    {
        Assert.True(CategoryValidator.Validate(Input(name: new string('a', 50))).IsValid);
        Assert.Equal(new[] { CategoryError.NameTooLong }, CategoryValidator.Validate(Input(name: new string('a', 51))).Errors);
    }

    [Fact]
    public void Chaque_couleur_de_la_palette_est_acceptee()
    {
        foreach (var key in BudgetApp.Core.Accounts.AccountColors.Keys)
            Assert.True(CategoryValidator.Validate(Input(color: key)).IsValid, key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("mauve")]
    [InlineData("BLUE")]      // les clés sont sensibles à la casse
    [InlineData(" blue")]
    public void Une_couleur_renseignee_hors_palette_est_refusee(string color)
    {
        var result = CategoryValidator.Validate(Input(color: color));

        Assert.Equal(new[] { CategoryError.ColorInvalid }, result.Errors);
    }

    [Fact]
    public void Chaque_icone_de_la_bibliotheque_est_acceptee()
    {
        foreach (var key in CategoryIcons.Keys)
            Assert.True(CategoryValidator.Validate(Input(icon: key)).IsValid, key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("inconnue")]
    [InlineData("GROCERIES")]
    [InlineData("wallet")]    // une icône de compte n'est pas une icône de catégorie
    public void Une_icone_renseignee_hors_bibliotheque_est_refusee(string icon)
    {
        var result = CategoryValidator.Validate(Input(icon: icon));

        Assert.Equal(new[] { CategoryError.IconInvalid }, result.Errors);
    }

    [Fact]
    public void Plusieurs_erreurs_sont_toutes_signalees_dans_un_ordre_stable()
    {
        var result = CategoryValidator.Validate(Input(name: "", kind: (CategoryKind)5, color: "mauve", icon: "inconnue"));

        Assert.Equal(
            new[] { CategoryError.NameEmpty, CategoryError.KindInvalid, CategoryError.ColorInvalid, CategoryError.IconInvalid },
            result.Errors);
        Assert.Null(result.Valid);
    }

    [Fact]
    public void Une_saisie_valide_conserve_la_couleur_et_l_icone()
    {
        var result = CategoryValidator.Validate(Input(color: "green", icon: "groceries"));

        Assert.Equal("green", result.Valid!.ColorKey);
        Assert.Equal("groceries", result.Valid.IconKey);
    }

    [Fact]
    public void Une_saisie_nulle_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => CategoryValidator.Validate(null!));
    }
}
