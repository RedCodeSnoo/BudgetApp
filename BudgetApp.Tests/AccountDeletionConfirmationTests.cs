using BudgetApp.Core.Accounts;

namespace BudgetApp.Tests;

// Protège la confirmation renforcée de suppression d'un compte (§7.4, version 2.7) : le texte saisi doit correspondre au nom,
// sans tenir compte de la casse mais en tenant compte des accents, après normalisation NFC et suppression des espaces extérieurs de la saisie.
public class AccountDeletionConfirmationTests
{
    [Theory]
    [InlineData("Livret A", "Livret A")]
    [InlineData("Livret A", "livret a")]
    [InlineData("Livret A", "LIVRET A")]
    [InlineData("Livret A", "  Livret A  ")]
    [InlineData("Livret A", " Livret A ")]
    [InlineData("Épargne", "épargne")]
    [InlineData("Épargne", "ÉPARGNE")]
    [InlineData("Épargne", "Épargne")]     // même nom visuel, saisi avec une lettre et un accent séparés
    [InlineData("Livret   A", "livret   a")]          // espaces intérieurs identiques
    public void Matches_accepte_la_saisie_du_nom_sans_tenir_compte_de_la_casse(string accountName, string typed)
    {
        Assert.True(AccountDeletionConfirmation.Matches(accountName, typed));
    }

    [Theory]
    [InlineData("Épargne", "Epargne")]           // les accents sont significatifs
    [InlineData("Epargne", "Épargne")]
    [InlineData("Livret A", "Livret")]                // saisie partielle
    [InlineData("Livret A", "Livret A2")]
    [InlineData("Livret A", "LivretA")]
    [InlineData("Livret A", "Livret  A")]             // espaces intérieurs différents
    [InlineData("Livret A", "Livret B")]
    public void Matches_refuse_une_saisie_differente(string accountName, string typed)
    {
        Assert.False(AccountDeletionConfirmation.Matches(accountName, typed));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(" 　")]
    public void Matches_refuse_une_saisie_vide(string? typed)
    {
        Assert.False(AccountDeletionConfirmation.Matches("Livret A", typed));
    }

    [Fact]
    public void Matches_ne_supprime_pas_les_sauts_de_ligne_de_la_saisie()
    {
        Assert.False(AccountDeletionConfirmation.Matches("Livret A", "Livret A\n"));
        Assert.False(AccountDeletionConfirmation.Matches("Livret A", "\tLivret A"));
    }

    [Fact]
    public void Matches_refuse_un_texte_unicode_invalide_sans_lever_d_exception()
    {
        var invalid = new string(new[] { 'L', (char)0xD800 });

        Assert.False(AccountDeletionConfirmation.Matches("L", invalid));
    }

    [Fact]
    public void Matches_refuse_un_nom_de_compte_absent()
    {
        Assert.Throws<ArgumentNullException>(() => AccountDeletionConfirmation.Matches(null!, "x"));
    }
}
