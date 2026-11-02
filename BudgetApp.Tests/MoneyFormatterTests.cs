using System.Globalization;
using System.Reflection;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège l'affichage des montants (§28, point 21) : « 1 234,50 € », espace fine insécable pour les milliers,
// virgule, toujours deux décimales, signe « − » collé au premier chiffre, espace insécable avant « € ».
// Les caractères et les valeurs attendues sont écrits ici indépendamment du code testé, avec des échappements Unicode.
public class MoneyFormatterTests
{
    private const string Thin = "\u202F";   // espace fine insécable (milliers)
    private const string Nbsp = "\u00A0";   // espace insécable (avant le symbole)
    private const string Minus = "\u2212";  // signe moins typographique
    private const string Euro = "\u20AC";

    [Theory]
    [InlineData(0L, "0,00" + Nbsp + Euro)]
    [InlineData(1L, "0,01" + Nbsp + Euro)]
    [InlineData(5L, "0,05" + Nbsp + Euro)]
    [InlineData(10L, "0,10" + Nbsp + Euro)]
    [InlineData(99L, "0,99" + Nbsp + Euro)]
    [InlineData(100L, "1,00" + Nbsp + Euro)]
    [InlineData(1250L, "12,50" + Nbsp + Euro)]
    [InlineData(10000L, "100,00" + Nbsp + Euro)]
    [InlineData(99999L, "999,99" + Nbsp + Euro)]
    [InlineData(100000L, "1" + Thin + "000,00" + Nbsp + Euro)]
    [InlineData(123450L, "1" + Thin + "234,50" + Nbsp + Euro)]
    [InlineData(100000000L, "1" + Thin + "000" + Thin + "000,00" + Nbsp + Euro)]
    [InlineData(123456789L, "1" + Thin + "234" + Thin + "567,89" + Nbsp + Euro)]
    [InlineData(100000000000L, "1" + Thin + "000" + Thin + "000" + Thin + "000,00" + Nbsp + Euro)]
    public void Format_affiche_les_montants_positifs(long cents, string expected)
    {
        Assert.Equal(expected, MoneyFormatter.Format(Money.FromCents(cents)));
    }

    [Theory]
    [InlineData(-1L, Minus + "0,01" + Nbsp + Euro)]
    [InlineData(-1250L, Minus + "12,50" + Nbsp + Euro)]
    [InlineData(-99999L, Minus + "999,99" + Nbsp + Euro)]
    [InlineData(-100000L, Minus + "1" + Thin + "000,00" + Nbsp + Euro)]
    [InlineData(-123450L, Minus + "1" + Thin + "234,50" + Nbsp + Euro)]
    [InlineData(-123456789L, Minus + "1" + Thin + "234" + Thin + "567,89" + Nbsp + Euro)]
    public void Format_affiche_les_montants_negatifs_avec_le_signe_moins_colle_au_premier_chiffre(long cents, string expected)
    {
        Assert.Equal(expected, MoneyFormatter.Format(Money.FromCents(cents)));
    }

    [Theory]
    [InlineData(long.MaxValue, "92" + Thin + "233" + Thin + "720" + Thin + "368" + Thin + "547" + Thin + "758,07" + Nbsp + Euro)]
    [InlineData(long.MinValue, Minus + "92" + Thin + "233" + Thin + "720" + Thin + "368" + Thin + "547" + Thin + "758,08" + Nbsp + Euro)]
    [InlineData(long.MinValue + 1, Minus + "92" + Thin + "233" + Thin + "720" + Thin + "368" + Thin + "547" + Thin + "758,07" + Nbsp + Euro)]
    public void Format_gere_les_bornes_de_l_entier_sans_depassement(long cents, string expected)
    {
        Assert.Equal(expected, MoneyFormatter.Format(Money.FromCents(cents)));
    }

    [Fact]
    public void Format_utilise_exactement_les_caracteres_attendus_pour_un_montant_positif()
    {
        var result = MoneyFormatter.Format(Money.FromCents(123450));

        // 1, espace fine insécable, 2, 3, 4, virgule, 5, 0, espace insécable, euro.
        var expected = new[] { 0x31, 0x202F, 0x32, 0x33, 0x34, 0x2C, 0x35, 0x30, 0x00A0, 0x20AC };

        Assert.Equal(expected, result.Select(character => (int)character).ToArray());
    }

    [Fact]
    public void Format_utilise_exactement_les_caracteres_attendus_pour_un_montant_negatif()
    {
        var result = MoneyFormatter.Format(Money.FromCents(-123450));

        // Signe moins typographique, puis le même texte que pour le montant positif.
        var expected = new[] { 0x2212, 0x31, 0x202F, 0x32, 0x33, 0x34, 0x2C, 0x35, 0x30, 0x00A0, 0x20AC };

        Assert.Equal(expected, result.Select(character => (int)character).ToArray());
        Assert.Equal('1', result[1]);
    }

    [Fact]
    public void Zero_n_a_pas_de_signe()
    {
        var result = MoneyFormatter.Format(Money.Zero);

        Assert.Equal("0,00" + Nbsp + Euro, result);
        Assert.DoesNotContain(Minus, result);
        Assert.DoesNotContain("-", result);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(-1L)]
    [InlineData(123450L)]
    [InlineData(-123450L)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void Format_ne_contient_ni_tiret_ni_espace_ordinaire(long cents)
    {
        var result = MoneyFormatter.Format(Money.FromCents(cents));

        Assert.DoesNotContain("-", result);
        Assert.DoesNotContain(" ", result);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("tr-TR")]
    [InlineData("ar-SA")]
    public void Le_resultat_ne_depend_pas_de_la_culture_courante(string cultureName)
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;

        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;

            var result = MoneyFormatter.Format(Money.FromCents(-123450));

            Assert.Equal(Minus + "1" + Thin + "234,50" + Nbsp + Euro, result);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Fact]
    public void MoneyFormatter_n_expose_qu_une_methode_publique_Format()
    {
        var type = typeof(MoneyFormatter);
        var publicMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        var method = Assert.Single(publicMethods);
        Assert.Equal("Format", method.Name);
        Assert.Equal(typeof(string), method.ReturnType);
        Assert.Equal(new[] { typeof(Money) }, method.GetParameters().Select(parameter => parameter.ParameterType).ToArray());

        Assert.True(type.IsAbstract && type.IsSealed, "Le type doit être une classe statique.");
        Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(type.GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(type.GetNestedTypes(BindingFlags.Public));
    }
}
