using System.Globalization;
using BudgetApp.Core.Accounts;

namespace BudgetApp.Tests;

// Protège les règles communes aux noms de comptes et de types (cahier des charges §7, version 2.7) :
// obligatoire, NFC, espaces extérieurs supprimés, 50 caractères visibles (graphèmes), caractères de contrôle refusés,
// unicité sans distinction de casse mais accents significatifs, clé de tri indépendante de la culture.
// Les valeurs attendues sont écrites en dur ; les caractères particuliers sont écrits avec des séquences d'échappement.
public class NameRulesTests
{
    private const string FamilyEmoji = "\U0001F468‍\U0001F469‍\U0001F467"; // un seul caractère visible, 8 unités UTF-16
    private const string FlagEmoji = "\U0001F1EB\U0001F1F7"; // un seul caractère visible, 4 unités UTF-16
    private const string LetterWithAcute = "x́"; // un seul caractère visible sans forme précomposée, 2 unités UTF-16

    [Fact]
    public void La_longueur_maximale_est_de_50()
    {
        Assert.Equal(50, NameRules.MaxLength);
    }

    // ---- Validation : nom obligatoire

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("     ")]
    [InlineData(" ")]          // espace insécable
    [InlineData("　")]          // espace idéographique
    [InlineData("   　 ")]
    public void Validate_refuse_un_nom_absent_ou_vide_apres_suppression_des_espaces(string? input)
    {
        var result = NameRules.Validate(input);

        Assert.Equal(NameError.Empty, result.Error);
        Assert.False(result.IsValid);
        Assert.Equal(string.Empty, result.Name);
    }

    // ---- Validation : espaces extérieurs supprimés, espaces intérieurs conservés

    [Theory]
    [InlineData("Livret A", "Livret A")]
    [InlineData("  Livret A", "Livret A")]
    [InlineData("Livret A   ", "Livret A")]
    [InlineData("   Livret A   ", "Livret A")]
    [InlineData(" Livret A ", "Livret A")]
    [InlineData("Livret   A", "Livret   A")]
    [InlineData("  Livret   A  ", "Livret   A")]
    [InlineData("A", "A")]
    public void Validate_supprime_les_espaces_exterieurs_et_conserve_les_espaces_interieurs(string input, string expected)
    {
        var result = NameRules.Validate(input);

        Assert.True(result.IsValid);
        Assert.Equal(NameError.None, result.Error);
        Assert.Equal(expected, result.Name);
    }

    // ---- Validation : normalisation NFC

    [Fact]
    public void Validate_normalise_en_NFC_une_lettre_accentuee_decomposee()
    {
        var result = NameRules.Validate("Épargne");

        Assert.True(result.IsValid);
        Assert.Equal("Épargne", result.Name);
        Assert.Equal(7, result.Name.Length);
    }

    [Fact]
    public void Validate_laisse_inchange_un_nom_deja_en_NFC()
    {
        var result = NameRules.Validate("Épargne");

        Assert.Equal("Épargne", result.Name);
    }

    // ---- Validation : caractères de contrôle refusés (y compris aux extrémités)

    [Theory]
    [InlineData("Livret\tA")]
    [InlineData("Livret\nA")]
    [InlineData("Livret\rA")]
    [InlineData("Livret\r\nA")]
    [InlineData("\tLivret")]
    [InlineData("Livret\n")]
    [InlineData("Livret\t")]
    public void Validate_refuse_les_tabulations_et_les_sauts_de_ligne(string input)
    {
        var result = NameRules.Validate(input);

        Assert.Equal(NameError.ControlCharacter, result.Error);
        Assert.Equal(string.Empty, result.Name);
    }

    [Fact]
    public void Validate_refuse_les_autres_caracteres_de_controle_et_separateurs_de_ligne()
    {
        // Construits ici avec leur code : certains caracteres ne s'affichent pas et ne doivent pas figurer dans le source.
        var forbidden = new[] { 0x0000, 0x0001, 0x000B, 0x000C, 0x001F, 0x007F, 0x0085, 0x009F, 0x2028, 0x2029 };

        foreach (var code in forbidden)
        {
            var result = NameRules.Validate("Livret" + (char)code + "A");

            Assert.True(result.Error == NameError.ControlCharacter, $"Le caractere U+{code:X4} devrait etre refuse.");
        }
    }

    [Fact]
    public void Un_saut_de_ligne_seul_est_un_caractere_de_controle_et_non_un_nom_vide()
    {
        Assert.Equal(NameError.ControlCharacter, NameRules.Validate("\n").Error);
        Assert.Equal(NameError.ControlCharacter, NameRules.Validate("  \t  ").Error);
    }

    [Fact]
    public void Validate_accepte_les_caracteres_de_mise_en_forme_des_emojis()
    {
        var result = NameRules.Validate("Famille " + FamilyEmoji);

        Assert.True(result.IsValid);
    }

    // ---- Validation : texte Unicode invalide

    [Fact]
    public void Validate_refuse_un_texte_unicode_invalide()
    {
        // Demi-caracteres isoles (substituts sans leur paire), construits ici pour ne pas figurer dans les donnees de theorie.
        var loneHigh = new string(new[] { 'A', (char)0xD800 });
        var loneLow = new string(new[] { (char)0xDC00, 'B' });

        foreach (var input in new[] { loneHigh, loneLow })
        {
            var result = NameRules.Validate(input);

            Assert.Equal(NameError.InvalidText, result.Error);
            Assert.Equal(string.Empty, result.Name);
        }
    }

    // ---- Validation : 50 caractères visibles (graphèmes)

    [Fact]
    public void Validate_accepte_50_caracteres_et_refuse_51()
    {
        Assert.True(NameRules.Validate(new string('a', 50)).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(new string('a', 51)).Error);
    }

    [Fact]
    public void Validate_compte_les_lettres_accentuees_decomposees_comme_un_seul_caractere()
    {
        var fifty = string.Concat(Enumerable.Repeat("é", 50));
        var fiftyOne = string.Concat(Enumerable.Repeat("é", 51));

        Assert.True(NameRules.Validate(fifty).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(fiftyOne).Error);
    }

    [Fact]
    public void Validate_compte_une_lettre_avec_accent_sans_forme_precomposee_comme_un_seul_caractere()
    {
        var fifty = string.Concat(Enumerable.Repeat(LetterWithAcute, 50));
        var fiftyOne = string.Concat(Enumerable.Repeat(LetterWithAcute, 51));

        Assert.Equal(100, fifty.Length);
        Assert.True(NameRules.Validate(fifty).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(fiftyOne).Error);
    }

    [Fact]
    public void Validate_compte_un_emoji_compose_comme_un_seul_caractere()
    {
        var fifty = string.Concat(Enumerable.Repeat(FamilyEmoji, 50));
        var fiftyOne = string.Concat(Enumerable.Repeat(FamilyEmoji, 51));

        Assert.Equal(400, fifty.Length);
        Assert.True(NameRules.Validate(fifty).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(fiftyOne).Error);
    }

    [Fact]
    public void Validate_compte_un_drapeau_comme_un_seul_caractere()
    {
        Assert.True(NameRules.Validate(string.Concat(Enumerable.Repeat(FlagEmoji, 50))).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(string.Concat(Enumerable.Repeat(FlagEmoji, 51))).Error);
    }

    [Fact]
    public void Les_espaces_exterieurs_ne_comptent_pas_dans_la_longueur()
    {
        var input = "   " + new string('a', 50) + "   ";

        var result = NameRules.Validate(input);

        Assert.True(result.IsValid);
        Assert.Equal(50, result.Name.Length);
    }

    [Fact]
    public void Les_espaces_interieurs_comptent_dans_la_longueur()
    {
        var fifty = new string('a', 25) + " " + new string('b', 24);
        var fiftyOne = new string('a', 25) + " " + new string('b', 25);

        Assert.True(NameRules.Validate(fifty).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(fiftyOne).Error);
    }

    // ---- Priorité des refus

    [Fact]
    public void Un_caractere_de_controle_l_emporte_sur_la_longueur()
    {
        var input = new string('a', 60) + "\n";

        Assert.Equal(NameError.ControlCharacter, NameRules.Validate(input).Error);
    }

    // ---- Unicité : casse ignorée, accents significatifs, NFC

    [Theory]
    [InlineData("Livret A", "livret a")]
    [InlineData("Livret A", "LIVRET A")]
    [InlineData("Épargne", "épargne")]               // É et é
    [InlineData("Épargne", "ÉPARGNE")]
    [InlineData("Épargne", "Épargne")]              // même nom visuel, deux séquences Unicode
    [InlineData("épargne", "ÉPARGNE")]
    [InlineData("Café", "café")]
    public void AreSameName_ignore_la_casse_et_les_differences_de_representation_unicode(string left, string right)
    {
        Assert.True(NameRules.AreSameName(left, right));
        Assert.Equal(NameRules.ComparisonKey(left), NameRules.ComparisonKey(right));
    }

    [Theory]
    [InlineData("Epargne", "Épargne")]                    // les accents sont significatifs
    [InlineData("épargne", "epargne")]
    [InlineData("Café", "Cafe")]
    [InlineData("Livret A", "Livret B")]
    [InlineData("Livret A", "Livret  A")]                      // les espaces intérieurs sont significatifs
    [InlineData("Livret A", "LivretA")]
    public void AreSameName_distingue_les_accents_et_les_espaces_interieurs(string left, string right)
    {
        Assert.False(NameRules.AreSameName(left, right));
        Assert.NotEqual(NameRules.ComparisonKey(left), NameRules.ComparisonKey(right));
    }

    [Fact]
    public void ComparisonKey_refuse_un_nom_absent()
    {
        Assert.Throws<ArgumentNullException>(() => NameRules.ComparisonKey(null!));
        Assert.Throws<ArgumentNullException>(() => NameRules.SortKey(null!));
        Assert.Throws<ArgumentNullException>(() => NameRules.HasAccents(null!));
    }

    // ---- Clé de tri

    [Theory]
    [InlineData("Livret A", "LIVRET A")]
    [InlineData("livret a", "LIVRET A")]
    [InlineData("Epargne", "EPARGNE")]
    [InlineData("Épargne", "EPARGNE")]
    [InlineData("Épargne", "EPARGNE")]                   // forme décomposée
    [InlineData("ça va", "CA VA")]                        // ç
    [InlineData("Mañana", "MANANA")]                      // ñ
    [InlineData("über", "UBER")]                          // ü
    [InlineData("ÀÉÎÔÛ", "AEIOU")]
    [InlineData("1er compte", "1ER COMPTE")]
    public void SortKey_retire_les_accents_et_ignore_la_casse(string name, string expected)
    {
        Assert.Equal(expected, NameRules.SortKey(name));
    }

    [Fact]
    public void SortKey_ne_decompose_pas_les_lettres_sans_decomposition_unicode()
    {
        // « ø » et « œ » n'ont pas de décomposition en lettre de base plus marque : ils restent des lettres à part entière.
        Assert.Equal("ØRSTED", NameRules.SortKey("ørsted"));
        Assert.Equal("ŒUF", NameRules.SortKey("œuf"));
    }

    [Theory]
    [InlineData("Epargne", false)]
    [InlineData("Livret A", false)]
    [InlineData("Épargne", true)]
    [InlineData("Épargne", true)]
    [InlineData("Café", true)]
    [InlineData("", false)]
    public void HasAccents_detecte_une_marque_diacritique(string name, bool expected)
    {
        Assert.Equal(expected, NameRules.HasAccents(name));
    }

    // ---- Comparaison pour le tri

    [Fact]
    public void CompareForSort_place_la_forme_sans_accent_avant_la_forme_accentuee()
    {
        Assert.True(NameRules.CompareForSort("Epargne", "Épargne") < 0);
        Assert.True(NameRules.CompareForSort("Épargne", "Epargne") > 0);
        Assert.True(NameRules.CompareForSort("epargne", "Épargne") < 0);
        Assert.True(NameRules.CompareForSort("épargne", "Epargne") > 0);
    }

    [Fact]
    public void CompareForSort_renvoie_zero_pour_deux_noms_indiscernables_au_tri()
    {
        Assert.Equal(0, NameRules.CompareForSort("Livret A", "livret a"));
        Assert.Equal(0, NameRules.CompareForSort("Épargne", "éPARGNE"));
        Assert.Equal(0, NameRules.CompareForSort("Épargne", "Épargne"));
    }

    [Theory]
    [InlineData("Abeille", "Banque")]
    [InlineData("Éclair", "école")]                  // ECLAIR avant ECOLE
    [InlineData("école", "Zebre")]
    [InlineData("Zèbre", "Zebra", false)]                 // ZEBRE après ZEBRA
    [InlineData("1", "A")]                                     // chiffre avant lettre (comparaison ordinale)
    [InlineData("A B", "AB")]                                  // espace avant lettre
    [InlineData("Livret", "Livret A")]                         // préfixe avant le nom plus long
    public void CompareForSort_suit_l_ordre_alphabetique_de_la_cle(string left, string right, bool leftFirst = true)
    {
        var result = NameRules.CompareForSort(left, right);

        if (leftFirst)
            Assert.True(result < 0, $"« {left} » devrait précéder « {right} ».");
        else
            Assert.True(result > 0, $"« {left} » devrait suivre « {right} ».");
    }

    // ---- Indépendance vis-à-vis de la culture de la machine

    [Theory]
    [InlineData("en-US")]
    [InlineData("fr-FR")]
    [InlineData("tr-TR")]   // en turc, « i » et « I » ne sont pas associés par défaut : l'invariance est indispensable
    [InlineData("de-DE")]
    public void Les_resultats_ne_dependent_pas_de_la_culture_de_la_machine(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);

            Assert.Equal("LIVRET I", NameRules.SortKey("livret i"));
            Assert.Equal("LIVRET I", NameRules.SortKey("Livret I"));
            Assert.True(NameRules.AreSameName("livret i", "LIVRET I"));
            Assert.False(NameRules.AreSameName("Epargne", "Épargne"));
            Assert.True(NameRules.CompareForSort("Epargne", "Épargne") < 0);
            Assert.True(NameRules.CompareForSort("Abeille", "Banque") < 0);
            Assert.True(NameRules.Validate("Épargne").IsValid);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
