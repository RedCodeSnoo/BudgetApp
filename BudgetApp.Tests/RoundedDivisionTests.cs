using System.Globalization;
using System.Reflection;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège la division arrondie exacte (§28, points 20 et 28) : plus proche entier, moitié exacte arrondie en s'éloignant de zéro,
// quatre combinaisons de signes, bornes de l'entier 128 bits, dépassement explicite et division par zéro.
// Les valeurs attendues sont écrites en dur ; les grands nombres sont passés en texte décimal puis lus avec la culture invariante.
public class RoundedDivisionTests
{
    private const string MaxText = "170141183460469231731687303715884105727";    // 2^127 - 1
    private const string MinText = "-170141183460469231731687303715884105728";   // -2^127
    private const string MinPlusOneText = "-170141183460469231731687303715884105727";
    private const string MaxMinusOneText = "170141183460469231731687303715884105726";
    private const string HalfPowerText = "85070591730234615865843651857942052864";    // 2^126

    [Theory]
    // Divisions exactes et quatre combinaisons de signes.
    [InlineData(6L, 3L, 2L)]
    [InlineData(-6L, 3L, -2L)]
    [InlineData(6L, -3L, -2L)]
    [InlineData(-6L, -3L, 2L)]
    [InlineData(0L, 5L, 0L)]
    [InlineData(0L, -5L, 0L)]
    [InlineData(7L, 1L, 7L)]
    [InlineData(-7L, 1L, -7L)]
    [InlineData(7L, -1L, -7L)]
    [InlineData(5L, 5L, 1L)]
    // Moitiés exactes : arrondies en s'éloignant de zéro.
    [InlineData(1L, 2L, 1L)]
    [InlineData(-1L, 2L, -1L)]
    [InlineData(1L, -2L, -1L)]
    [InlineData(-1L, -2L, 1L)]
    [InlineData(3L, 2L, 2L)]
    [InlineData(-3L, 2L, -2L)]
    [InlineData(5L, 2L, 3L)]
    [InlineData(-5L, 2L, -3L)]
    [InlineData(5L, 10L, 1L)]
    [InlineData(15L, 10L, 2L)]
    [InlineData(-15L, 10L, -2L)]
    [InlineData(25L, 10L, 3L)]
    [InlineData(-25L, 10L, -3L)]
    // Juste en dessous et juste au-dessus de la moitié.
    [InlineData(49L, 100L, 0L)]
    [InlineData(51L, 100L, 1L)]
    [InlineData(499L, 1000L, 0L)]
    [InlineData(501L, 1000L, 1L)]
    [InlineData(4999L, 10000L, 0L)]
    [InlineData(5001L, 10000L, 1L)]
    [InlineData(-49L, 100L, 0L)]
    [InlineData(-51L, 100L, -1L)]
    [InlineData(-4999L, 10000L, 0L)]
    [InlineData(-5001L, 10000L, -1L)]
    [InlineData(49L, -100L, 0L)]
    [InlineData(51L, -100L, -1L)]
    // Absence de double arrondi : 0,46 arrondi d'abord au dixième (0,5) puis à l'unité donnerait 1.
    [InlineData(46L, 100L, 0L)]
    [InlineData(-46L, 100L, 0L)]
    [InlineData(54L, 100L, 1L)]
    // Fractions courantes.
    [InlineData(1L, 3L, 0L)]
    [InlineData(2L, 3L, 1L)]
    [InlineData(7L, 3L, 2L)]
    [InlineData(8L, 3L, 3L)]
    [InlineData(-7L, 3L, -2L)]
    [InlineData(-8L, 3L, -3L)]
    [InlineData(7L, -3L, -2L)]
    [InlineData(-8L, -3L, 3L)]
    [InlineData(2L, 5L, 0L)]
    [InlineData(3L, 5L, 1L)]
    [InlineData(7L, 5L, 1L)]
    [InlineData(10000L, 3L, 3333L)]
    [InlineData(10001L, 3L, 3334L)]
    // Fractions équivalentes à 1/2 (voir plus haut), à 1/4 et à 3/4 : même résultat.
    [InlineData(2L, 4L, 1L)]
    [InlineData(50L, 100L, 1L)]
    [InlineData(500L, 1000L, 1L)]
    [InlineData(1L, 4L, 0L)]
    [InlineData(25L, 100L, 0L)]
    [InlineData(3L, 4L, 1L)]
    [InlineData(75L, 100L, 1L)]
    public void Divide_arrondit_au_plus_proche_avec_la_moitie_eloignee_de_zero(long numerator, long denominator, long expected)
    {
        Assert.Equal((Int128)expected, RoundedDivision.Divide(numerator, denominator));
    }

    [Theory]
    // Précision exacte avec de grands nombres : une approximation à virgule se tromperait ici.
    [InlineData("1000000000000000000001", "2000000000000000000000", "1")]
    [InlineData("999999999999999999999", "2000000000000000000000", "0")]
    [InlineData("-1000000000000000000001", "2000000000000000000000", "-1")]
    [InlineData("-999999999999999999999", "2000000000000000000000", "0")]
    [InlineData("1000000000000000000001", "-2000000000000000000000", "-1")]
    [InlineData("-1000000000000000000001", "-2000000000000000000000", "1")]
    [InlineData("1000000000000000000000", "2000000000000000000000", "1")]
    [InlineData("3000000000000000000000", "2000000000000000000000", "2")]
    [InlineData("-3000000000000000000000", "2000000000000000000000", "-2")]
    // Bornes de l'entier 128 bits.
    [InlineData(MaxText, "1", MaxText)]
    [InlineData(MinText, "1", MinText)]
    [InlineData(MaxText, "-1", MinPlusOneText)]
    [InlineData(MinPlusOneText, "-1", MaxText)]
    [InlineData(MinText, MinText, "1")]
    [InlineData(MaxText, MaxText, "1")]
    [InlineData(MinText, MaxText, "-1")]
    [InlineData(MaxText, MinText, "-1")]
    [InlineData(MaxMinusOneText, MaxText, "1")]
    [InlineData(MinPlusOneText, MinText, "1")]
    [InlineData("1", MaxText, "0")]
    [InlineData("1", MinText, "0")]
    [InlineData("-1", MinText, "0")]
    [InlineData(MaxText, "2", HalfPowerText)]
    [InlineData(MinText, "2", "-" + HalfPowerText)]
    [InlineData(MinText, "-2", HalfPowerText)]
    [InlineData(MaxText, "-2", "-" + HalfPowerText)]
    [InlineData(MaxText, "3", "56713727820156410577229101238628035242")]
    [InlineData(MinText, "3", "-56713727820156410577229101238628035243")]
    // Produits de deux valeurs de l'entier 64 bits représentés dans l'entier 128 bits.
    [InlineData("85070591730234615847396907784232501249", "9223372036854775807", "9223372036854775807")]
    [InlineData("-85070591730234615856620279821087277056", "9223372036854775807", "-9223372036854775808")]
    [InlineData(HalfPowerText, "1", HalfPowerText)]
    [InlineData("9223372036854775807000", "7", "1317624576693539401000")]
    [InlineData("-9223372036854775808000", "7", "-1317624576693539401143")]
    public void Divide_est_exact_sur_les_grands_nombres_et_aux_bornes(string numerator, string denominator, string expected)
    {
        Assert.Equal(Big(expected), RoundedDivision.Divide(Big(numerator), Big(denominator)));
    }

    [Fact]
    public void Les_textes_de_reference_correspondent_aux_bornes_de_l_entier_128_bits()
    {
        Assert.Equal(Int128.MaxValue, Big(MaxText));
        Assert.Equal(Int128.MinValue, Big(MinText));
        Assert.Equal(Int128.MaxValue - 1, Big(MaxMinusOneText));
        Assert.Equal(Int128.MinValue + 1, Big(MinPlusOneText));
        Assert.Equal(Int128.One << 126, Big(HalfPowerText));
    }

    [Fact]
    public void Les_produits_de_deux_valeurs_64_bits_extremes_sont_divises_exactement()
    {
        var maxProduct = (Int128)long.MaxValue * long.MaxValue;
        var mixedProduct = (Int128)long.MinValue * long.MaxValue;
        var minProduct = (Int128)long.MinValue * long.MinValue;

        // 2^126 : le carré du plus petit entier 64 bits.
        Assert.Equal(Big(HalfPowerText), minProduct);

        Assert.Equal((Int128)long.MaxValue, RoundedDivision.Divide(maxProduct, long.MaxValue));
        Assert.Equal((Int128)long.MinValue, RoundedDivision.Divide(mixedProduct, long.MaxValue));
        Assert.Equal((Int128)long.MaxValue, RoundedDivision.Divide(mixedProduct, long.MinValue));
        Assert.Equal((Int128)long.MinValue, RoundedDivision.Divide(minProduct, long.MinValue));

        // 2^126 / (2^63 - 1) vaut 2^63 + 1 plus un reste infime : arrondi à 9223372036854775809, sans approximation.
        Assert.Equal(Big("9223372036854775809"), RoundedDivision.Divide(minProduct, long.MaxValue));

        Assert.Equal((Int128)long.MaxValue, RoundedDivision.Divide((Int128)long.MaxValue * 1000, 1000));
    }

    [Fact]
    public void Le_plus_petit_entier_divise_par_moins_un_leve_OverflowException()
    {
        Assert.Throws<OverflowException>(() => { _ = RoundedDivision.Divide(Int128.MinValue, -1); });
    }

    [Fact]
    public void Le_plus_petit_entier_divise_par_moins_un_se_distingue_des_cas_valides_voisins()
    {
        Assert.Equal(Int128.MinValue, RoundedDivision.Divide(Int128.MinValue, 1));
        Assert.Equal(Int128.MaxValue, RoundedDivision.Divide(Int128.MinValue + 1, -1));
        Assert.Equal(Int128.One << 126, RoundedDivision.Divide(Int128.MinValue, -2));
    }

    [Theory]
    [InlineData(5L, 0L)]
    [InlineData(-5L, 0L)]
    [InlineData(0L, 0L)]
    [InlineData(1L, 0L)]
    public void Un_denominateur_nul_leve_DivideByZeroException(long numerator, long denominator)
    {
        Assert.Throws<DivideByZeroException>(() => { _ = RoundedDivision.Divide(numerator, denominator); });
    }

    [Fact]
    public void Un_denominateur_nul_leve_DivideByZeroException_meme_aux_bornes()
    {
        Assert.Throws<DivideByZeroException>(() => { _ = RoundedDivision.Divide(Int128.MaxValue, Int128.Zero); });
        Assert.Throws<DivideByZeroException>(() => { _ = RoundedDivision.Divide(Int128.MinValue, Int128.Zero); });
    }

    [Fact]
    public void RoundedDivision_n_expose_qu_une_methode_publique_Divide()
    {
        var type = typeof(RoundedDivision);
        var publicMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        var method = Assert.Single(publicMethods);
        Assert.Equal("Divide", method.Name);
        Assert.Equal(typeof(Int128), method.ReturnType);
        Assert.Equal(new[] { typeof(Int128), typeof(Int128) }, method.GetParameters().Select(parameter => parameter.ParameterType).ToArray());

        Assert.True(type.IsAbstract && type.IsSealed, "Le type doit être une classe statique.");
        Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(type.GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(type.GetNestedTypes(BindingFlags.Public));
    }

    private static Int128 Big(string text) => Int128.Parse(text, CultureInfo.InvariantCulture);
}
