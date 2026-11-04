using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la validation d'une saisie d'opération (§8.1 à §8.4, points 22, 25, 32 et 37 du §28) : description obligatoire de 100 caractères,
// montant (strictement positif sauf ajustement), comptes existants et non archivés, virement entre deux comptes différents, catégorie
// seulement pour une dépense ou un revenu et de même type, solde constaté et date d'un ajustement (jamais après aujourd'hui).
public class OperationValidatorTests
{
    private static OperationValidationResult Validate(OperationInput input) => OperationValidator.Validate(input, Context());

    private static void AssertOnly(OperationInput input, OperationError expected)
    {
        var result = Validate(input);

        Assert.False(result.IsValid);
        Assert.Null(result.Valid);
        Assert.Equal(new[] { expected }, result.Errors);
    }

    // ---- Saisies valides

    [Fact]
    public void Une_depense_minimale_est_valide_et_sa_description_est_normalisee()
    {
        var result = Validate(Input(description: "  Courses du samedi  "));

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Equal("Courses du samedi", result.Valid!.Description);
        Assert.Null(result.Valid.Note);
    }

    [Fact]
    public void Chaque_type_d_operation_a_une_saisie_valide()
    {
        Assert.True(Validate(Input(OperationType.Expense)).IsValid);
        Assert.True(Validate(Input(OperationType.Income)).IsValid);
        Assert.True(Validate(TransferInput()).IsValid);
        Assert.True(Validate(AdjustmentInput()).IsValid);
    }

    [Fact]
    public void Une_saisie_valide_conserve_tous_ses_champs()
    {
        var input = Input(OperationType.Income, "Salaire", 250000, new DateOnly(2026, 10, 31), 2, null, 11, "Virement de l'employeur");

        var valid = Validate(input).Valid!;

        Assert.Equal(OperationType.Income, valid.Type);
        Assert.Equal(new DateOnly(2026, 10, 31), valid.Date);
        Assert.Equal(250000, valid.Amount.Cents);
        Assert.Equal(2, valid.AccountId);
        Assert.Equal(11, valid.CategoryId);
        Assert.Equal("Virement de l'employeur", valid.Note);
    }

    // ---- Description

    [Theory]
    [InlineData(null, OperationError.DescriptionEmpty)]
    [InlineData("", OperationError.DescriptionEmpty)]
    [InlineData("   ", OperationError.DescriptionEmpty)]
    [InlineData("Courses\tbio", OperationError.DescriptionHasControlCharacter)]
    [InlineData("Courses\nbio", OperationError.DescriptionHasControlCharacter)]
    public void Une_description_invalide_est_refusee(string? description, OperationError expected)
    {
        AssertOnly(Input(description: description), expected);
    }

    [Fact]
    public void Une_description_avec_un_demi_caractere_unicode_isole_est_refusee()
    {
        AssertOnly(Input(description: new string(new[] { 'A', (char)0xD800 })), OperationError.DescriptionInvalidText);
    }

    [Fact]
    public void Une_description_de_100_caracteres_est_acceptee_et_une_de_101_est_refusee()
    {
        Assert.True(Validate(Input(description: new string('a', 100))).IsValid);
        AssertOnly(Input(description: new string('a', 101)), OperationError.DescriptionTooLong);
    }

    [Fact]
    public void La_description_est_comptee_en_caracteres_visibles()
    {
        var emojis = string.Concat(Enumerable.Repeat("\U0001F468‍\U0001F469‍\U0001F467", 100));

        Assert.True(Validate(Input(description: emojis)).IsValid);
    }

    // ---- Note

    [Fact]
    public void Une_note_est_normalisee_et_une_note_vide_devient_absente()
    {
        Assert.Equal("Ticket de caisse", Validate(Input(note: "  Ticket de caisse \r\n")).Valid!.Note);
        Assert.Null(Validate(Input(note: "   ")).Valid!.Note);
    }

    [Fact]
    public void Une_note_invalide_est_refusee()
    {
        AssertOnly(Input(note: "a\tb"), OperationError.NoteHasForbiddenCharacter);
        AssertOnly(Input(note: new string('a', 501)), OperationError.NoteTooLong);
        AssertOnly(Input(note: new string(new[] { 'A', (char)0xDC00 })), OperationError.NoteInvalidText);
    }

    // ---- Montant

    [Theory]
    [InlineData(OperationType.Expense, 0L)]
    [InlineData(OperationType.Expense, -1L)]
    [InlineData(OperationType.Income, 0L)]
    [InlineData(OperationType.Income, -500L)]
    public void Le_montant_d_une_depense_ou_d_un_revenu_doit_etre_strictement_positif(OperationType type, long cents)
    {
        AssertOnly(Input(type, amountCents: cents), OperationError.AmountNotPositive);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void Le_montant_d_un_virement_doit_etre_strictement_positif(long cents)
    {
        AssertOnly(TransferInput(amountCents: cents), OperationError.AmountNotPositive);
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(long.MaxValue)]
    public void Les_montants_positifs_extremes_sont_acceptes(long cents)
    {
        Assert.True(Validate(Input(amountCents: cents)).IsValid);
    }

    [Theory]
    [InlineData(-5000L)]
    [InlineData(5000L)]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    public void Un_ajustement_peut_etre_positif_ou_negatif(long cents)
    {
        Assert.True(Validate(AdjustmentInput(amountCents: cents)).IsValid);
    }

    [Fact]
    public void Un_ajustement_de_montant_nul_est_refuse()
    {
        AssertOnly(AdjustmentInput(amountCents: 0), OperationError.AdjustmentAmountZero);
    }

    // ---- Comptes

    [Fact]
    public void Un_compte_inexistant_est_refuse()
    {
        AssertOnly(Input(accountId: 99), OperationError.AccountMissing);
    }

    [Fact]
    public void Un_compte_archive_refuse_toute_nouvelle_operation()
    {
        AssertOnly(Input(accountId: 3), OperationError.AccountArchived);
        AssertOnly(Input(OperationType.Income, accountId: 3), OperationError.AccountArchived);
        AssertOnly(Input(OperationType.Adjustment, "Ajustement", -5000, null, 3, null, null, null, 115000), OperationError.AccountArchived);
    }

    [Fact]
    public void Un_virement_exige_un_compte_destinataire()
    {
        AssertOnly(TransferInput(destination: null), OperationError.DestinationRequired);
    }

    [Fact]
    public void Un_virement_relie_deux_comptes_differents()
    {
        AssertOnly(TransferInput(source: 1, destination: 1), OperationError.SameAccount);
    }

    [Fact]
    public void Un_compte_destinataire_inexistant_ou_archive_est_refuse()
    {
        AssertOnly(TransferInput(destination: 99), OperationError.DestinationMissing);
        AssertOnly(TransferInput(destination: 3), OperationError.DestinationArchived);
        AssertOnly(TransferInput(source: 3, destination: 2), OperationError.AccountArchived);
    }

    [Fact]
    public void Un_compte_destinataire_est_refuse_hors_virement()
    {
        AssertOnly(Input(destinationAccountId: 2), OperationError.DestinationNotAllowed);
        AssertOnly(Input(OperationType.Income, destinationAccountId: 2), OperationError.DestinationNotAllowed);
    }

    // ---- Catégorie

    [Fact]
    public void Une_categorie_de_meme_type_est_acceptee_et_la_categorie_est_facultative()
    {
        Assert.True(Validate(Input(OperationType.Expense, categoryId: 10)).IsValid);
        Assert.True(Validate(Input(OperationType.Income, categoryId: 11)).IsValid);
        Assert.True(Validate(Input(OperationType.Expense, categoryId: null)).IsValid);
    }

    [Fact]
    public void Une_depense_n_accepte_pas_une_categorie_de_revenu_et_inversement()
    {
        AssertOnly(Input(OperationType.Expense, categoryId: 11), OperationError.CategoryKindMismatch);
        AssertOnly(Input(OperationType.Income, categoryId: 10), OperationError.CategoryKindMismatch);
    }

    [Fact]
    public void Une_categorie_inexistante_est_refusee()
    {
        AssertOnly(Input(categoryId: 99), OperationError.CategoryMissing);
    }

    [Fact]
    public void Ni_un_virement_ni_un_ajustement_n_ont_de_categorie()
    {
        AssertOnly(Input(OperationType.Transfer, destinationAccountId: 2, categoryId: 10), OperationError.CategoryNotAllowed);
        AssertOnly(Input(OperationType.Adjustment, "Ajustement", -5000, null, 1, null, 10, null, 115000), OperationError.CategoryNotAllowed);
    }

    // ---- Ajustement : solde constaté, date, motif

    [Fact]
    public void Un_ajustement_exige_un_solde_constate()
    {
        AssertOnly(Input(OperationType.Adjustment, "Ajustement", -5000), OperationError.ObservedBalanceRequired);
    }

    [Fact]
    public void Un_solde_constate_est_refuse_hors_ajustement()
    {
        AssertOnly(Input(observedCents: 1000), OperationError.ObservedBalanceNotAllowed);
    }

    [Fact]
    public void La_date_d_un_ajustement_ne_peut_pas_etre_apres_aujourd_hui()
    {
        AssertOnly(AdjustmentInput(date: Today.AddDays(1)), OperationError.AdjustmentDateInFuture);
        Assert.True(Validate(AdjustmentInput(date: Today)).IsValid);
        Assert.True(Validate(AdjustmentInput(date: Today.AddDays(-400))).IsValid);
    }

    [Fact]
    public void Une_depense_un_revenu_ou_un_virement_peuvent_etre_dates_dans_le_futur()
    {
        Assert.True(Validate(Input(date: Today.AddDays(30))).IsValid);
        Assert.True(Validate(Input(OperationType.Income, date: Today.AddYears(1))).IsValid);
        Assert.True(Validate(Input(OperationType.Transfer, "Virement", 1000, Today.AddDays(1), 1, 2)).IsValid);
    }

    [Fact]
    public void Le_motif_d_un_ajustement_est_facultatif_et_normalise()
    {
        Assert.Null(Validate(AdjustmentInput(reason: "  ")).Valid!.Reason);
        Assert.Equal("Oubli de ticket", Validate(AdjustmentInput(reason: "  Oubli de ticket ")).Valid!.Reason);
    }

    [Fact]
    public void Un_motif_invalide_est_refuse()
    {
        AssertOnly(AdjustmentInput(reason: "a\tb"), OperationError.ReasonHasControlCharacter);
        AssertOnly(AdjustmentInput(reason: new string('a', 101)), OperationError.ReasonTooLong);
        AssertOnly(AdjustmentInput(reason: new string(new[] { 'A', (char)0xD800 })), OperationError.ReasonInvalidText);
    }

    [Fact]
    public void Un_motif_est_refuse_hors_ajustement_mais_un_motif_vide_est_ignore()
    {
        AssertOnly(Input(reason: "Oubli"), OperationError.ReasonNotAllowed);
        Assert.True(Validate(Input(reason: "  ")).IsValid);
    }

    // ---- Type et erreurs multiples

    [Fact]
    public void Un_type_inconnu_est_refuse_sans_autre_controle_de_type()
    {
        var result = Validate(Input((OperationType)99, accountId: 99, destinationAccountId: 5, categoryId: 99, observedCents: 1));

        Assert.Equal(new[] { OperationError.TypeInvalid }, result.Errors);
    }

    [Fact]
    public void Toutes_les_erreurs_sont_rapportees_dans_un_ordre_stable()
    {
        var input = Input(OperationType.Transfer, description: "", amountCents: 0, accountId: 3, destinationAccountId: 3, categoryId: 10, note: "a\tb", observedCents: 5);

        var result = Validate(input);

        Assert.Equal(
            new[]
            {
                OperationError.DescriptionEmpty,
                OperationError.NoteHasForbiddenCharacter,
                OperationError.AmountNotPositive,
                OperationError.AccountArchived,
                OperationError.SameAccount,
                OperationError.CategoryNotAllowed,
                OperationError.ObservedBalanceNotAllowed,
            },
            result.Errors);
    }

    [Fact]
    public void Une_saisie_ou_un_contexte_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => OperationValidator.Validate(null!, Context()));
        Assert.Throws<ArgumentNullException>(() => OperationValidator.Validate(Input(), null!));
    }
}
