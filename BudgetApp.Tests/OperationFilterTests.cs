using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les filtres de la page des opérations (§15) : critères combinables (ET), bornes incluses, montants comparés en valeur absolue,
// virements retrouvés par leurs deux comptes, recherche sans casse ni accents, ordre d'origine conservé.
public class OperationFilterTests
{
    private static readonly IReadOnlyDictionary<long, string> Accounts = new Dictionary<long, string>
    {
        [1] = "Compte courant",
        [2] = "Livret Épargne",
        [3] = "Espèces",
    };

    private static readonly IReadOnlyDictionary<long, string> Categories = new Dictionary<long, string>
    {
        [10] = "Courses",
        [11] = "Salaire",
    };

    private static IEnumerable<long> Ids(OperationFilter filter, params Operation[] operations) =>
        filter.Apply(operations, Accounts, Categories).Select(operation => operation.Id);

    private static Operation Op(long id, string description = "Opération", long amountCents = 1000, DateOnly? date = null, long? categoryId = null, OperationType type = OperationType.Expense, long? accountId = 1) =>
        Operation(id, type, amountCents, date, accountId, null, DeletedAccountMark.None, categoryId) with { Description = description };

    [Fact]
    public void Le_filtre_vide_retient_tout_dans_l_ordre_recu()
    {
        var operations = new[] { Op(3), Op(1), Op(2) };

        Assert.Equal([3L, 1, 2], Ids(OperationFilter.None, operations));
        Assert.False(OperationFilter.None.IsActive);
    }

    [Theory]
    [InlineData(OperationType.Expense, new long[] { 1 })]
    [InlineData(OperationType.Income, new long[] { 2 })]
    [InlineData(OperationType.Transfer, new long[] { 3 })]
    [InlineData(OperationType.Adjustment, new long[] { 4 })]
    public void Le_filtre_par_type_ne_retient_que_ce_type(OperationType type, long[] expected)
    {
        var operations = new[]
        {
            Op(1),
            Op(2, type: OperationType.Income),
            Transfer(3, 1, 2),
            Op(4, type: OperationType.Adjustment, amountCents: -500),
        };

        Assert.Equal(expected, Ids(new OperationFilter(Type: type), operations));
    }

    [Fact]
    public void Un_virement_est_retrouve_par_son_compte_source_comme_par_son_compte_destinataire()
    {
        var operations = new[] { Transfer(1, 1, 2), Op(2, accountId: 3), Op(3, accountId: 2) };

        Assert.Equal([1L], Ids(new OperationFilter(AccountId: 1), operations));
        Assert.Equal([1L, 3], Ids(new OperationFilter(AccountId: 2), operations));
        Assert.Equal([2L], Ids(new OperationFilter(AccountId: 3), operations));
    }

    [Fact]
    public void Un_virement_dont_un_compte_est_supprime_reste_retrouve_par_le_compte_restant()
    {
        var received = Operation(1, OperationType.Transfer, accountId: null, destinationAccountId: 2, mark: DeletedAccountMark.SourceDeleted);
        var sent = Operation(2, OperationType.Transfer, accountId: 1, destinationAccountId: null, mark: DeletedAccountMark.DestinationDeleted);

        Assert.Equal([1L], Ids(new OperationFilter(AccountId: 2), received, sent));
        Assert.Equal([2L], Ids(new OperationFilter(AccountId: 1), received, sent));
    }

    [Fact]
    public void Le_filtre_par_categorie_et_le_filtre_sans_categorie_sont_distincts()
    {
        var operations = new[] { Op(1, categoryId: 10), Op(2, categoryId: 11), Op(3), Transfer(4, 1, 2) };

        Assert.Equal([1L], Ids(new OperationFilter(CategoryId: 10), operations));
        Assert.Equal([3L, 4], Ids(new OperationFilter(WithoutCategory: true), operations));
    }

    [Fact]
    public void Demander_une_categorie_et_sans_categorie_ensemble_est_refuse()
    {
        var filter = new OperationFilter(CategoryId: 10, WithoutCategory: true);

        Assert.Throws<ArgumentException>(() => filter.Apply([Op(1)], Accounts, Categories));
    }

    [Fact]
    public void Les_bornes_de_dates_sont_incluses()
    {
        var operations = new[]
        {
            Op(1, date: new DateOnly(2026, 10, 31)),
            Op(2, date: new DateOnly(2026, 11, 1)),
            Op(3, date: new DateOnly(2026, 11, 30)),
            Op(4, date: new DateOnly(2026, 12, 1)),
        };

        var filter = new OperationFilter(From: new DateOnly(2026, 11, 1), To: new DateOnly(2026, 11, 30));

        Assert.Equal([2L, 3], Ids(filter, operations));
    }

    [Fact]
    public void Une_seule_borne_de_date_suffit_et_une_periode_inversee_ne_retient_rien()
    {
        var operations = new[] { Op(1, date: new DateOnly(2024, 2, 29)), Op(2, date: new DateOnly(2026, 1, 1)) };

        Assert.Equal([2L], Ids(new OperationFilter(From: new DateOnly(2025, 1, 1)), operations));
        Assert.Equal([1L], Ids(new OperationFilter(To: new DateOnly(2024, 2, 29)), operations));
        Assert.Empty(Ids(new OperationFilter(From: new DateOnly(2026, 12, 31), To: new DateOnly(2026, 1, 1)), operations));
    }

    [Fact]
    public void Les_bornes_de_montant_sont_incluses_et_comparees_en_valeur_absolue()
    {
        var operations = new[]
        {
            Op(1, amountCents: 999),
            Op(2, amountCents: 1000),
            Op(3, amountCents: 2500),
            Op(4, amountCents: 2501),
            Op(5, type: OperationType.Adjustment, amountCents: -1250),
        };

        var filter = new OperationFilter(MinAmount: Money.FromCents(1000), MaxAmount: Money.FromCents(2500));

        Assert.Equal([2L, 3, 5], Ids(filter, operations));
    }

    [Fact]
    public void Un_maximum_inferieur_au_minimum_ne_retient_rien()
    {
        var filter = new OperationFilter(MinAmount: Money.FromCents(2000), MaxAmount: Money.FromCents(1000));

        Assert.Empty(Ids(filter, Op(1, amountCents: 1500)));
    }

    [Fact]
    public void Les_montants_extremes_sont_comparables_sans_debordement()
    {
        var extreme = Op(1, type: OperationType.Adjustment, amountCents: long.MinValue);

        Assert.Equal([1L], Ids(new OperationFilter(MinAmount: Money.FromCents(long.MaxValue)), extreme));
        Assert.Empty(Ids(new OperationFilter(MaxAmount: Money.FromCents(long.MaxValue)), extreme));
    }

    [Fact]
    public void La_recherche_ignore_la_casse_et_les_accents()
    {
        var operations = new[] { Op(1, "Café du matin"), Op(2, "Loyer") };

        Assert.Equal([1L], Ids(new OperationFilter(Text: "CAFE"), operations));
        Assert.Equal([1L], Ids(new OperationFilter(Text: "café"), operations));
    }

    [Fact]
    public void La_recherche_exige_tous_les_mots_dans_n_importe_quel_ordre()
    {
        var operations = new[] { Op(1, "Courses de la semaine"), Op(2, "Courses du mois") };

        Assert.Equal([1L], Ids(new OperationFilter(Text: "semaine courses"), operations));
        Assert.Empty(Ids(new OperationFilter(Text: "semaine mois"), operations));
    }

    [Fact]
    public void La_recherche_porte_sur_la_note_le_motif_la_categorie_et_les_comptes()
    {
        var withNote = Op(1, "A") with { Note = "Rendez-vous chez le médecin" };
        var withReason = Op(2, "B", type: OperationType.Adjustment, amountCents: -100) with { Reason = "Oubli de ticket" };
        var withCategory = Op(3, "C", categoryId: 10);
        var onAccount = Op(4, "D", accountId: 3);
        var transfer = Transfer(5, 1, 2) with { Description = "E" };

        var all = new[] { withNote, withReason, withCategory, onAccount, transfer };

        Assert.Equal([1L], Ids(new OperationFilter(Text: "medecin"), all));
        Assert.Equal([2L], Ids(new OperationFilter(Text: "ticket"), all));
        Assert.Equal([3L], Ids(new OperationFilter(Text: "courses"), all));
        Assert.Equal([4L], Ids(new OperationFilter(Text: "especes"), all));
        Assert.Equal([5L], Ids(new OperationFilter(Text: "epargne"), all));
    }

    [Fact]
    public void Un_compte_ou_une_categorie_inconnus_n_apportent_aucun_mot_et_ne_font_pas_echouer()
    {
        var unknown = Op(1, "Divers", categoryId: 99, accountId: 98);

        Assert.Equal([1L], Ids(new OperationFilter(Text: "divers"), unknown));
        Assert.Empty(Ids(new OperationFilter(Text: "courses"), unknown));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Un_texte_vide_ne_filtre_rien(string? text)
    {
        var filter = new OperationFilter(Text: text);

        Assert.False(filter.IsActive);
        Assert.Equal([1L], Ids(filter, Op(1)));
    }

    [Fact]
    public void Les_criteres_se_combinent_par_et()
    {
        var operations = new[]
        {
            Op(1, "Frais", 5000, new DateOnly(2026, 11, 3), categoryId: 10),
            Op(2, "Frais", 5000, new DateOnly(2026, 10, 3), categoryId: 10),
            Op(3, "Frais", 500, new DateOnly(2026, 11, 3), categoryId: 10),
            Op(4, "Frais", 5000, new DateOnly(2026, 11, 3), categoryId: 11),
            Op(5, "Loyer", 5000, new DateOnly(2026, 11, 3), categoryId: 10),
        };

        var filter = new OperationFilter(
            Type: OperationType.Expense,
            AccountId: 1,
            CategoryId: 10,
            From: new DateOnly(2026, 11, 1),
            MinAmount: Money.FromCents(1000),
            Text: "frais");

        Assert.True(filter.IsActive);
        Assert.Equal([1L], Ids(filter, operations));
    }

    [Fact]
    public void Une_periode_inversee_est_signalee_comme_vide_et_une_periode_valide_ou_incomplete_non()
    {
        var jan = new DateOnly(2026, 1, 1);
        var dec = new DateOnly(2026, 12, 31);

        Assert.True(new OperationFilter(From: dec, To: jan).HasEmptyDateRange);
        Assert.False(new OperationFilter(From: jan, To: dec).HasEmptyDateRange);
        Assert.False(new OperationFilter(From: jan, To: jan).HasEmptyDateRange);
        Assert.False(new OperationFilter(From: dec).HasEmptyDateRange);
        Assert.False(new OperationFilter(To: jan).HasEmptyDateRange);
        Assert.False(OperationFilter.None.HasEmptyDateRange);
    }

    [Fact]
    public void Une_plage_de_montants_inversee_est_signalee_comme_vide_en_valeur_absolue()
    {
        Assert.True(new OperationFilter(MinAmount: Money.FromCents(2000), MaxAmount: Money.FromCents(1000)).HasEmptyAmountRange);
        Assert.False(new OperationFilter(MinAmount: Money.FromCents(1000), MaxAmount: Money.FromCents(2000)).HasEmptyAmountRange);
        Assert.False(new OperationFilter(MinAmount: Money.FromCents(1000), MaxAmount: Money.FromCents(1000)).HasEmptyAmountRange);
        Assert.False(new OperationFilter(MinAmount: Money.FromCents(1000)).HasEmptyAmountRange);
        Assert.False(new OperationFilter(MaxAmount: Money.FromCents(1000)).HasEmptyAmountRange);
        // Comparées en valeur absolue : −5,00 € (5,00 €) est inférieur à 10,00 €.
        Assert.True(new OperationFilter(MinAmount: Money.FromCents(1000), MaxAmount: Money.FromCents(-500)).HasEmptyAmountRange);
        Assert.True(new OperationFilter(MinAmount: Money.FromCents(-1000), MaxAmount: Money.FromCents(500)).HasEmptyAmountRange);
        Assert.False(new OperationFilter(MinAmount: Money.FromCents(-500), MaxAmount: Money.FromCents(1000)).HasEmptyAmountRange);
        Assert.True(new OperationFilter(MinAmount: Money.FromCents(long.MinValue), MaxAmount: Money.FromCents(long.MaxValue)).HasEmptyAmountRange);
        Assert.False(OperationFilter.None.HasEmptyAmountRange);
    }

    [Fact]
    public void Un_argument_nul_leve_une_exception()
    {
        Assert.Throws<ArgumentNullException>(() => OperationFilter.None.Apply(null!, Accounts, Categories));
        Assert.Throws<ArgumentNullException>(() => OperationFilter.None.Apply([], null!, Categories));
        Assert.Throws<ArgumentNullException>(() => OperationFilter.None.Apply([], Accounts, null!));
    }
}
