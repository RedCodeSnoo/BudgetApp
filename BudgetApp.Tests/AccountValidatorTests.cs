using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège la validation d'une saisie de compte : nom, couleur obligatoire, icône facultative, limite de découvert positive ou nulle.
// Le solde initial peut être positif, nul ou négatif. Le type et l'unicité du nom sont vérifiés à l'enregistrement (phase 5.2).
public class AccountValidatorTests
{
    private static AccountInput Input(
        string? name = "Compte courant",
        long balanceCents = 0,
        string? color = "blue",
        string? icon = null,
        long? limitCents = null)
    {
        return new AccountInput(
            name,
            Money.FromCents(balanceCents),
            color,
            icon,
            limitCents is { } limit ? Money.FromCents(limit) : null);
    }

    [Fact]
    public void Une_saisie_minimale_est_valide_et_son_nom_est_normalise()
    {
        var result = AccountValidator.Validate(Input(name: "  Compte courant  "));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.NotNull(result.Valid);
        Assert.Equal("Compte courant", result.Valid!.Name);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(12345L)]
    [InlineData(-12345L)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void Le_solde_initial_positif_nul_ou_negatif_est_accepte(long cents)
    {
        var result = AccountValidator.Validate(Input(balanceCents: cents));

        Assert.True(result.IsValid);
        Assert.Equal(cents, result.Valid!.InitialBalance.Cents);
    }

    [Fact]
    public void Le_nom_est_normalise_en_NFC()
    {
        var result = AccountValidator.Validate(Input(name: "Épargne"));

        Assert.Equal("Épargne", result.Valid!.Name);
    }

    [Theory]
    [InlineData(null, AccountError.NameEmpty)]
    [InlineData("", AccountError.NameEmpty)]
    [InlineData("   ", AccountError.NameEmpty)]
    [InlineData("Livret\tA", AccountError.NameHasControlCharacter)]
    [InlineData("Livret\nA", AccountError.NameHasControlCharacter)]
    public void Un_nom_invalide_est_refuse(string? name, AccountError expected)
    {
        var result = AccountValidator.Validate(Input(name: name));

        Assert.False(result.IsValid);
        Assert.Null(result.Valid);
        Assert.Equal(new[] { expected }, result.Errors);
    }

    [Fact]
    public void Un_nom_avec_un_demi_caractere_unicode_isole_est_refuse()
    {
        var result = AccountValidator.Validate(Input(name: new string(new[] { 'A', (char)0xD800 })));

        Assert.Equal(new[] { AccountError.NameInvalidText }, result.Errors);
    }

    [Fact]
    public void Un_nom_de_51_caracteres_est_refuse_et_un_nom_de_50_est_accepte()
    {
        Assert.True(AccountValidator.Validate(Input(name: new string('a', 50))).IsValid);
        Assert.Equal(new[] { AccountError.NameTooLong }, AccountValidator.Validate(Input(name: new string('a', 51))).Errors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("mauve")]
    [InlineData("BLUE")]      // les clés sont sensibles à la casse
    [InlineData(" blue")]
    public void Une_couleur_absente_ou_hors_palette_est_refusee(string? color)
    {
        var result = AccountValidator.Validate(Input(color: color));

        Assert.Equal(new[] { AccountError.ColorInvalid }, result.Errors);
    }

    [Fact]
    public void Chaque_couleur_de_la_palette_est_acceptee()
    {
        foreach (var key in AccountColors.Keys)
            Assert.True(AccountValidator.Validate(Input(color: key)).IsValid, key);
    }

    [Fact]
    public void L_icone_est_facultative()
    {
        Assert.True(AccountValidator.Validate(Input(icon: null)).IsValid);
    }

    [Fact]
    public void Chaque_icone_de_la_bibliotheque_est_acceptee()
    {
        foreach (var key in AccountIcons.Keys)
            Assert.True(AccountValidator.Validate(Input(icon: key)).IsValid, key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("inconnue")]
    [InlineData("WALLET")]
    public void Une_icone_renseignee_hors_bibliotheque_est_refusee(string icon)
    {
        var result = AccountValidator.Validate(Input(icon: icon));

        Assert.Equal(new[] { AccountError.IconInvalid }, result.Errors);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(20000L)]
    [InlineData(long.MaxValue)]
    public void Une_limite_de_decouvert_positive_ou_nulle_est_acceptee(long cents)
    {
        var result = AccountValidator.Validate(Input(limitCents: cents));

        Assert.True(result.IsValid);
        Assert.Equal(cents, result.Valid!.OverdraftLimit!.Value.Cents);
    }

    [Fact]
    public void L_absence_de_limite_est_acceptee()
    {
        var result = AccountValidator.Validate(Input(limitCents: null));

        Assert.True(result.IsValid);
        Assert.Null(result.Valid!.OverdraftLimit);
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(-20000L)]
    [InlineData(long.MinValue)]
    public void Une_limite_de_decouvert_negative_est_refusee(long cents)
    {
        var result = AccountValidator.Validate(Input(limitCents: cents));

        Assert.Equal(new[] { AccountError.OverdraftLimitNegative }, result.Errors);
    }

    [Fact]
    public void Toutes_les_erreurs_sont_signalees_ensemble()
    {
        var result = AccountValidator.Validate(Input(name: " ", color: "mauve", icon: "inconnue", limitCents: -1));

        Assert.Equal(
            new[] { AccountError.NameEmpty, AccountError.ColorInvalid, AccountError.IconInvalid, AccountError.OverdraftLimitNegative },
            result.Errors);
        Assert.Null(result.Valid);
    }

    [Fact]
    public void Une_saisie_absente_est_refusee()
    {
        Assert.Throws<ArgumentNullException>(() => AccountValidator.Validate(null!));
    }
}
