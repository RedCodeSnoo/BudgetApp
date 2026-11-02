using System.Globalization;
using System.Reflection;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège l'analyse des montants saisis (§28, point 21) : espaces, signes, séparateurs, regroupement des milliers,
// symbole euro, refus des ambiguïtés, bornes de l'entier 64 bits, priorité des erreurs et absence d'exception.
// Les caractères et les valeurs attendues sont écrits ici indépendamment du code testé.
public class MoneyParserTests
{
    private const string Thin = "\u202F";   // espace fine insécable
    private const string Nbsp = "\u00A0";   // espace insécable
    private const string Minus = "\u2212";  // signe moins typographique
    private const string Euro = "\u20AC";

    [Theory]
    [InlineData("12", 1200L)]
    [InlineData("0", 0L)]
    [InlineData("0,5", 50L)]
    [InlineData("0,50", 50L)]
    [InlineData("0.05", 5L)]
    [InlineData("12,5", 1250L)]
    [InlineData("12,50", 1250L)]
    [InlineData("12.50", 1250L)]
    [InlineData("1234,50", 123450L)]
    [InlineData("1 234", 123400L)]
    [InlineData("1" + Nbsp + "234", 123400L)]
    [InlineData("1" + Thin + "234", 123400L)]
    [InlineData("1 234,50", 123450L)]
    [InlineData("1" + Nbsp + "234,50", 123450L)]
    [InlineData("1" + Thin + "234,50", 123450L)]
    [InlineData("1 234,5", 123450L)]
    [InlineData("12 345", 1234500L)]
    [InlineData("123 456", 12345600L)]
    [InlineData("999 999 999", 99999999900L)]
    [InlineData("1 234 567", 123456700L)]
    [InlineData("1 234 567,89", 123456789L)]
    [InlineData("1" + Thin + "234 567,89", 123456789L)]
    [InlineData("1 234 " + Euro, 123400L)]
    [InlineData("1 234,50 " + Euro, 123450L)]
    [InlineData("-12,50", -1250L)]
    [InlineData(Minus + "12,50", -1250L)]
    [InlineData("-0,01", -1L)]
    [InlineData("-0", 0L)]
    [InlineData(Minus + "0,00", 0L)]
    [InlineData("-1 234", -123400L)]
    [InlineData("  12,50  ", 1250L)]
    [InlineData(Nbsp + "12,50" + Nbsp, 1250L)]
    [InlineData(Thin + "12,50" + Thin, 1250L)]
    [InlineData("12,50 " + Euro, 1250L)]
    [InlineData("12,50" + Nbsp + Euro, 1250L)]
    [InlineData("12,50" + Thin + Euro, 1250L)]
    [InlineData("12,50" + Euro, 1250L)]
    [InlineData("12 " + Euro, 1200L)]
    [InlineData("12,50  " + Euro + "  ", 1250L)]
    [InlineData(" 12,50 " + Euro + " ", 1250L)]
    [InlineData(Minus + "1" + Thin + "234,50" + Nbsp + Euro, -123450L)]
    [InlineData("92233720368547758,07", long.MaxValue)]
    [InlineData("-92233720368547758,08", long.MinValue)]
    [InlineData(Minus + "92233720368547758,08", long.MinValue)]
    [InlineData("92233720368547757,99", 9223372036854775799L)]
    [InlineData("-92233720368547758,07", -9223372036854775807L)]
    [InlineData("92" + Thin + "233" + Thin + "720" + Thin + "368" + Thin + "547" + Thin + "758,07" + Nbsp + Euro, long.MaxValue)]
    [InlineData(Minus + "92" + Thin + "233" + Thin + "720" + Thin + "368" + Thin + "547" + Thin + "758,08" + Nbsp + Euro, long.MinValue)]
    public void Parse_accepte_les_saisies_valides(string text, long expectedCents)
    {
        AssertSuccess(text, expectedCents);
    }

    [Theory]
    [InlineData("-0")]
    [InlineData("-0,00")]
    [InlineData(Minus + "0")]
    [InlineData(Minus + "0,00 " + Euro)]
    public void Un_zero_negatif_est_converti_en_zero(string text)
    {
        var result = MoneyParser.Parse(text);

        Assert.True(result.IsSuccess);
        Assert.Equal(Money.Zero, result.Value);
        Assert.Equal(0, result.Value.Sign);
    }

    [Fact]
    public void Parse_de_null_donne_Empty()
    {
        AssertError(null, MoneyParseError.Empty);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData(Nbsp)]
    [InlineData(Thin)]
    [InlineData(Nbsp + Thin + " ")]
    public void Parse_d_un_texte_vide_ou_fait_d_espaces_donne_Empty(string text)
    {
        AssertError(text, MoneyParseError.Empty);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("12a")]
    [InlineData("12,5x")]
    [InlineData("1e5")]
    [InlineData("+12")]
    [InlineData(",5")]
    [InlineData("5,")]
    [InlineData(".5")]
    [InlineData("5.")]
    [InlineData("12-")]
    [InlineData("12-5")]
    [InlineData("- 12")]
    [InlineData("-" + Nbsp + "12")]
    [InlineData("-" + Thin + "12")]
    [InlineData(Minus + " 12")]
    [InlineData("--5")]
    [InlineData("-" + Minus + "5")]
    [InlineData("-")]
    [InlineData(Minus)]
    [InlineData(Euro)]
    [InlineData(Euro + "12")]
    [InlineData(Euro + " 12,50")]
    [InlineData("12 34")]
    [InlineData("12 34,50")]
    [InlineData("1 2345")]
    [InlineData("1 23")]
    [InlineData("1  234")]
    [InlineData("12 345 67")]
    [InlineData("1234 567")]
    [InlineData("(12)")]
    [InlineData("1 234 ,50")]
    [InlineData("12, 50")]
    [InlineData("12 ,50")]
    [InlineData("12,50 5")]
    [InlineData("12,50 " + Euro + " " + Euro)]
    [InlineData("12 " + Euro + " ,50")]
    [InlineData("007")]
    [InlineData("00,50")]
    [InlineData("0 123")]
    [InlineData("0 123,45")]
    public void Parse_refuse_les_formats_invalides(string text)
    {
        AssertError(text, MoneyParseError.InvalidFormat);
    }

    public static IEnumerable<object[]> ExoticInvalidInputs()
    {
        yield return new object[] { "1" + Chr(0x0009) + "234" };
        yield return new object[] { "12,50" + Chr(0x000A) };
        yield return new object[] { "12,50" + Chr(0x000D) + Chr(0x000A) };
        yield return new object[] { "1" + Chr(0x2009) + "234" };
        yield return new object[] { Chr(0x200B) + "12" };
        yield return new object[] { Chr(0xFEFF) + "12" };
        yield return new object[] { Chr(0x3000) + "12" };
        yield return new object[] { Chr(0x0085) + "12" };
        yield return new object[] { Chr(0x0662) + Chr(0x0661) };
        yield return new object[] { "1" + Chr(0x0662) };
        yield return new object[] { Chr(0x06F1) + Chr(0x06F2) };
        yield return new object[] { Chr(0x0967) };
        yield return new object[] { Chr(0xFF11) + Chr(0xFF12) };
        yield return new object[] { "12" + Chr(0x00B2) };
        yield return new object[] { Chr(0x00BD) };
        yield return new object[] { Chr(0x0000) };
        yield return new object[] { "12" + Chr(0x0000) };
        yield return new object[] { Chr(0xD800) };
        yield return new object[] { "12" + Chr(0xD800) };
        yield return new object[] { Chr(0xDC00) + "12" };
        yield return new object[] { "12" + char.ConvertFromUtf32(0x1F600) };
    }

    [Theory]
    [MemberData(nameof(ExoticInvalidInputs))]
    public void Parse_refuse_les_caracteres_exotiques_sans_lever_d_exception(string text)
    {
        AssertError(text, MoneyParseError.InvalidFormat);
    }

    [Theory]
    [InlineData("1,234.50")]
    [InlineData("1.234,50")]
    [InlineData("1,234,50")]
    [InlineData("1.234.567")]
    [InlineData("12..5")]
    [InlineData("1,2.3")]
    [InlineData("1,,5")]
    public void Parse_refuse_deux_separateurs_ou_plus(string text)
    {
        AssertError(text, MoneyParseError.AmbiguousSeparator);
    }

    [Theory]
    [InlineData("12,345")]
    [InlineData("1.234")]
    [InlineData("1,234")]
    [InlineData("0,001")]
    [InlineData("12.505")]
    [InlineData("1 234,567")]
    [InlineData("12,500")]
    public void Parse_refuse_plus_de_deux_decimales_sans_arrondir(string text)
    {
        AssertError(text, MoneyParseError.TooManyDecimals);
    }

    [Theory]
    [InlineData("92233720368547758,08")]
    [InlineData("-92233720368547758,09")]
    [InlineData(Minus + "92233720368547759,00")]
    [InlineData("92233720368547759")]
    [InlineData("99999999999999999")]
    [InlineData("100000000000000000")]
    [InlineData("999999999999999999,99 " + Euro)]
    [InlineData("92" + Thin + "233" + Thin + "720" + Thin + "368" + Thin + "547" + Thin + "758,08" + Nbsp + Euro)]
    [InlineData(Minus + "92" + Thin + "233" + Thin + "720" + Thin + "368" + Thin + "547" + Thin + "758,09" + Nbsp + Euro)]
    public void Parse_signale_les_montants_hors_capacite(string text)
    {
        AssertError(text, MoneyParseError.OutOfRange);
    }

    [Fact]
    public void Une_saisie_de_30_chiffres_est_hors_capacite()
    {
        AssertError(new string('9', 30), MoneyParseError.OutOfRange);
    }

    [Fact]
    public void Une_saisie_de_100_chiffres_avec_decimales_et_symbole_est_hors_capacite()
    {
        AssertError(new string('9', 100) + ",99 " + Euro, MoneyParseError.OutOfRange);
        AssertError("-" + new string('9', 100) + ",99", MoneyParseError.OutOfRange);
    }

    [Fact]
    public void Une_saisie_d_un_million_de_chiffres_est_hors_capacite_sans_exception()
    {
        AssertError(new string('9', 1_000_000), MoneyParseError.OutOfRange);
    }

    [Fact]
    public void Un_million_de_chiffres_suivis_d_une_lettre_donnent_InvalidFormat()
    {
        AssertError(new string('9', 1_000_000) + "x", MoneyParseError.InvalidFormat);
    }

    [Fact]
    public void Un_million_d_espaces_donne_Empty()
    {
        AssertError(new string(' ', 1_000_000), MoneyParseError.Empty);
    }

    [Fact]
    public void Un_grand_nombre_de_groupes_de_milliers_est_hors_capacite_sans_exception()
    {
        var text = "1" + string.Concat(Enumerable.Repeat(Thin + "000", 100_000));

        AssertError(text, MoneyParseError.OutOfRange);
    }

    [Fact]
    public void Un_million_de_separateurs_donne_AmbiguousSeparator()
    {
        AssertError(new string(',', 1_000_000), MoneyParseError.AmbiguousSeparator);
    }

    [Fact]
    public void Un_caractere_interdit_l_emporte_sur_les_separateurs_ambigus()
    {
        AssertError("1,234.5x", MoneyParseError.InvalidFormat);
    }

    [Fact]
    public void Deux_separateurs_l_emportent_sur_les_decimales_en_trop()
    {
        AssertError("1,234.567", MoneyParseError.AmbiguousSeparator);
    }

    [Fact]
    public void Les_decimales_en_trop_l_emportent_sur_le_depassement_de_capacite()
    {
        AssertError("99999999999999999999,999", MoneyParseError.TooManyDecimals);
    }

    [Fact]
    public void La_structure_incorrecte_l_emporte_sur_le_depassement_de_capacite()
    {
        AssertError("99999999999999999999 12", MoneyParseError.InvalidFormat);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(-1L)]
    [InlineData(5L)]
    [InlineData(99L)]
    [InlineData(100L)]
    [InlineData(1250L)]
    [InlineData(123450L)]
    [InlineData(-123450L)]
    [InlineData(123456789L)]
    [InlineData(100000000000L)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    [InlineData(long.MinValue + 1)]
    public void Analyser_le_texte_du_formateur_redonne_le_montant(long cents)
    {
        var text = MoneyFormatter.Format(Money.FromCents(cents));

        AssertSuccess(text, cents);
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

            AssertSuccess(Minus + "1" + Thin + "234,50" + Nbsp + Euro, -123450L);
            AssertSuccess("1,5", 150L);
            AssertSuccess("1.5", 150L);
            AssertSuccess("1 234 567", 123456700L);
            AssertError("1.234", MoneyParseError.TooManyDecimals);
            AssertError("1,234.50", MoneyParseError.AmbiguousSeparator);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
    }

    [Fact]
    public void Un_resultat_reussi_donne_le_montant_et_aucune_erreur()
    {
        var result = MoneyParser.Parse("12,50");

        Assert.True(result.IsSuccess);
        Assert.Null(result.Error);
        Assert.Equal(Money.FromCents(1250), result.Value);
    }

    [Fact]
    public void Un_resultat_en_echec_donne_l_erreur_et_refuse_la_lecture_de_Value()
    {
        var result = MoneyParser.Parse("abc");

        Assert.False(result.IsSuccess);
        Assert.Equal(MoneyParseError.InvalidFormat, result.Error);
        Assert.Throws<InvalidOperationException>(() => result.Value);
    }

    [Fact]
    public void MoneyParseResult_est_scellee_immuable_et_sans_constructeur_public()
    {
        var type = typeof(MoneyParseResult);

        Assert.True(type.IsSealed);
        Assert.Empty(type.GetConstructors(BindingFlags.Instance | BindingFlags.Public));

        var properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.Equal(new[] { "Error", "IsSuccess", "Value" }, properties.Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray());
        Assert.All(properties, property => Assert.False(property.CanWrite, property.Name));

        var publicMethods = type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
        Assert.All(publicMethods, method => Assert.True(method.IsSpecialName, method.Name));

        var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
        Assert.All(fields, field => Assert.True(field.IsInitOnly, field.Name));
    }

    [Fact]
    public void MoneyParseError_contient_exactement_les_cinq_erreurs_prevues()
    {
        var expected = new[] { "Empty", "InvalidFormat", "AmbiguousSeparator", "TooManyDecimals", "OutOfRange" };

        Assert.Equal(expected, Enum.GetNames<MoneyParseError>());
    }

    [Fact]
    public void MoneyParser_n_expose_qu_une_methode_publique_Parse()
    {
        var type = typeof(MoneyParser);
        var publicMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        var method = Assert.Single(publicMethods);
        Assert.Equal("Parse", method.Name);
        Assert.Equal(typeof(MoneyParseResult), method.ReturnType);
        Assert.Equal(new[] { typeof(string) }, method.GetParameters().Select(parameter => parameter.ParameterType).ToArray());

        Assert.True(type.IsAbstract && type.IsSealed, "Le type doit être une classe statique.");
        Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(type.GetProperties(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly));
        Assert.Empty(type.GetNestedTypes(BindingFlags.Public));
    }

    private static void AssertSuccess(string text, long expectedCents)
    {
        var result = MoneyParser.Parse(text);

        Assert.True(result.IsSuccess, $"Saisie refusée : {result.Error}");
        Assert.Null(result.Error);
        Assert.Equal(Money.FromCents(expectedCents), result.Value);
    }

    private static void AssertError(string? text, MoneyParseError expected)
    {
        var result = MoneyParser.Parse(text);

        Assert.False(result.IsSuccess);
        Assert.Equal(expected, result.Error);
    }

    private static string Chr(int code) => ((char)code).ToString();
}
