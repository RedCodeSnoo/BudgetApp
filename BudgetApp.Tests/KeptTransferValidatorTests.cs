using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la validation de la modification d'un virement conservé (version 2.10) : date, montant, description et note, avec les mêmes règles
// et les mêmes erreurs qu'une saisie ordinaire ; aucune règle sur les comptes.
public class KeptTransferValidatorTests
{
    private static KeptTransferInput Input(string? description = "Remboursement", long amountCents = 5000, string? note = null, DateOnly? date = null) =>
        new(date ?? Today, description, Money.FromCents(amountCents), note);

    [Fact]
    public void Une_saisie_valide_est_acceptee_avec_ses_textes_normalises()
    {
        var result = KeptTransferValidator.Validate(Input("  Remboursement ami  ", 5000, "  une note  "));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal("Remboursement ami", result.Valid!.Description);
        Assert.Equal("une note", result.Valid.Note);
        Assert.Equal(Money.FromCents(5000), result.Valid.Amount);
        Assert.Equal(Today, result.Valid.Date);
    }

    [Fact]
    public void Une_note_vide_ou_d_espaces_devient_absente()
    {
        Assert.Null(KeptTransferValidator.Validate(Input(note: "   ")).Valid!.Note);
        Assert.Null(KeptTransferValidator.Validate(Input(note: null)).Valid!.Note);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Une_description_vide_est_refusee(string? description)
    {
        var result = KeptTransferValidator.Validate(Input(description));

        Assert.Equal([OperationError.DescriptionEmpty], result.Errors);
        Assert.Null(result.Valid);
    }

    [Fact]
    public void Une_description_de_100_caracteres_est_acceptee_et_de_101_refusee()
    {
        Assert.True(KeptTransferValidator.Validate(Input(new string('a', OperationLimits.DescriptionMaxLength))).IsValid);
        Assert.Equal(
            [OperationError.DescriptionTooLong],
            KeptTransferValidator.Validate(Input(new string('a', OperationLimits.DescriptionMaxLength + 1))).Errors);
    }

    [Fact]
    public void Une_description_avec_saut_de_ligne_est_refusee()
    {
        Assert.Equal([OperationError.DescriptionHasControlCharacter], KeptTransferValidator.Validate(Input("a\nb")).Errors);
    }

    [Fact]
    public void Une_note_trop_longue_est_refusee()
    {
        var result = KeptTransferValidator.Validate(Input(note: new string('n', OperationLimits.NoteMaxLength + 1)));

        Assert.Equal([OperationError.NoteTooLong], result.Errors);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(long.MinValue)]
    public void Un_montant_nul_ou_negatif_est_refuse(long cents)
    {
        Assert.Equal([OperationError.AmountNotPositive], KeptTransferValidator.Validate(Input(amountCents: cents)).Errors);
    }

    [Fact]
    public void Le_montant_maximal_est_accepte()
    {
        Assert.True(KeptTransferValidator.Validate(Input(amountCents: long.MaxValue)).IsValid);
    }

    [Fact]
    public void Une_date_future_est_acceptee()
    {
        Assert.True(KeptTransferValidator.Validate(Input(date: Today.AddYears(1))).IsValid);
    }

    [Fact]
    public void Toutes_les_erreurs_sont_rapportees_dans_l_ordre_description_note_montant()
    {
        var result = KeptTransferValidator.Validate(Input("", 0, new string('n', OperationLimits.NoteMaxLength + 1)));

        Assert.Equal([OperationError.DescriptionEmpty, OperationError.NoteTooLong, OperationError.AmountNotPositive], result.Errors);
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => KeptTransferValidator.Validate(null!));
    }
}
