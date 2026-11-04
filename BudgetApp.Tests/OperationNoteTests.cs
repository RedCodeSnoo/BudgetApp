using BudgetApp.Core.Accounts;
using BudgetApp.Core.Operations;

namespace BudgetApp.Tests;

// Protège la note facultative d'une opération (500 caractères, sauts de ligne autorisés, autres caractères de contrôle refusés)
// et la variante de NameRules avec longueur maximale utilisée pour la description (100 caractères, point 37 du §28).
public class OperationNoteTests
{
    [Fact]
    public void Une_note_absente_ou_blanche_est_valide_et_devient_nulle()
    {
        Assert.Null(OperationNote.Validate(null).Text);
        Assert.Null(OperationNote.Validate("").Text);
        Assert.Null(OperationNote.Validate("  \r\n \t ").Text);
        Assert.True(OperationNote.Validate("   ").IsValid);
    }

    [Fact]
    public void Une_note_simple_est_conservee_sans_ses_espaces_exterieurs()
    {
        var result = OperationNote.Validate("  Ticket de caisse  ");

        Assert.True(result.IsValid);
        Assert.Equal("Ticket de caisse", result.Text);
    }

    [Fact]
    public void Les_sauts_de_ligne_sont_autorises_et_ramenes_a_un_seul_saut_de_ligne()
    {
        var result = OperationNote.Validate("Ligne 1\r\nLigne 2\rLigne 3\nLigne 4");

        Assert.Equal("Ligne 1\nLigne 2\nLigne 3\nLigne 4", result.Text);
    }

    [Fact]
    public void Les_sauts_de_ligne_exterieurs_sont_supprimes_mais_pas_les_interieurs()
    {
        Assert.Equal("a\n\nb", OperationNote.Validate("\n\n a\n\nb \n").Text);
    }

    [Theory]
    [InlineData('\t')]
    [InlineData('\u0000')]
    [InlineData('\u0007')]
    [InlineData('\u001B')]
    [InlineData('\u007F')]
    [InlineData('\u2028')]
    [InlineData('\u2029')]
    public void Les_autres_caracteres_de_controle_sont_refuses(char forbidden)
    {
        var result = OperationNote.Validate("avant" + forbidden + "après");

        Assert.Equal(NoteError.ForbiddenCharacter, result.Error);
        Assert.Null(result.Text);
    }

    [Fact]
    public void Un_caractere_de_controle_en_bout_de_saisie_est_refuse_et_pas_supprime()
    {
        Assert.Equal(NoteError.ForbiddenCharacter, OperationNote.Validate("note\t").Error);
    }

    [Fact]
    public void Un_demi_caractere_unicode_isole_est_refuse()
    {
        Assert.Equal(NoteError.InvalidText, OperationNote.Validate(new string(new[] { 'A', (char)0xD800 })).Error);
    }

    [Fact]
    public void La_note_est_normalisee_en_NFC()
    {
        Assert.Equal("é", OperationNote.Validate("é").Text);
    }

    [Fact]
    public void Une_note_de_500_caracteres_est_acceptee_et_une_de_501_est_refusee()
    {
        Assert.True(OperationNote.Validate(new string('a', 500)).IsValid);
        Assert.Equal(NoteError.TooLong, OperationNote.Validate(new string('a', 501)).Error);
    }

    [Fact]
    public void La_longueur_est_comptee_en_caracteres_visibles_et_sans_les_espaces_exterieurs()
    {
        var family = string.Concat(Enumerable.Repeat("\U0001F468‍\U0001F469‍\U0001F467", 500));

        Assert.True(OperationNote.Validate(family).IsValid);
        Assert.True(OperationNote.Validate("  " + new string('a', 500) + "  ").IsValid);
    }

    [Fact]
    public void L_ordre_de_priorite_des_refus_est_texte_invalide_puis_caractere_interdit_puis_longueur()
    {
        var invalidAndForbidden = new string(new[] { 'A', (char)0xD800, '\t' });
        var forbiddenAndLong = new string('a', 600) + "\t";

        Assert.Equal(NoteError.InvalidText, OperationNote.Validate(invalidAndForbidden).Error);
        Assert.Equal(NoteError.ForbiddenCharacter, OperationNote.Validate(forbiddenAndLong).Error);
    }

    [Fact]
    public void Le_resultat_ne_depend_pas_de_la_culture_de_la_machine()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            var results = new List<string?>();
            foreach (var culture in new[] { "fr-FR", "en-US", "tr-TR" })
            {
                Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo(culture);
                results.Add(OperationNote.Validate(" İstanbul\r\nIıİi ").Text);
            }

            Assert.Single(results.Distinct());
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    // ---- NameRules avec longueur maximale

    [Fact]
    public void La_variante_de_NameRules_applique_la_longueur_demandee()
    {
        Assert.True(NameRules.Validate(new string('a', 100), 100).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(new string('a', 101), 100).Error);
        Assert.Equal(NameError.TooLong, NameRules.Validate(new string('a', 11), 10).Error);
    }

    [Fact]
    public void La_variante_de_NameRules_garde_les_autres_regles()
    {
        Assert.Equal("Courses", NameRules.Validate("  Courses  ", 100).Name);
        Assert.Equal(NameError.Empty, NameRules.Validate("   ", 100).Error);
        Assert.Equal(NameError.ControlCharacter, NameRules.Validate("a\tb", 100).Error);
    }

    [Fact]
    public void La_validation_sans_longueur_reste_limitee_a_50_caracteres()
    {
        Assert.True(NameRules.Validate(new string('a', 50)).IsValid);
        Assert.Equal(NameError.TooLong, NameRules.Validate(new string('a', 51)).Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Une_longueur_maximale_non_positive_est_refusee(int maxLength)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NameRules.Validate("a", maxLength));
    }
}
