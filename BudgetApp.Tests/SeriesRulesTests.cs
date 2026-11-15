using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les règles des séries (§8.5) : validation, échéances dues (rattrapage, reprise, états, compte archivé), prochaines occurrences.
public class SeriesRulesTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static SeriesInput SInput(
        OperationType type = OperationType.Expense,
        string? description = "Loyer",
        long amountCents = 80000,
        long account = 1,
        long? destination = null,
        long? category = null,
        DateOnly? start = null,
        DateOnly? end = null,
        Recurrence? recurrence = null) =>
        new(type, description, Money.FromCents(amountCents), account, destination, category, null, start ?? D(2026, 11, 1), end, recurrence ?? Recurrence.Monthly);

    private static Series S(
        DateOnly? start = null,
        DateOnly? end = null,
        Recurrence? recurrence = null,
        SeriesState state = SeriesState.Active,
        DateOnly? resume = null,
        long account = 1,
        long? destination = null) =>
        new(1, destination is null ? OperationType.Expense : OperationType.Transfer, "Loyer", Money.FromCents(80000), account, destination, null, null,
            start ?? D(2026, 8, 31), end, recurrence ?? Recurrence.Monthly, state, false, resume, D(2026, 8, 1), D(2026, 8, 1));

    [Fact]
    public void Une_serie_valide_est_acceptee_avec_sa_description_nettoyee()
    {
        var result = SeriesRules.Validate(SInput(description: "  Loyer  ", category: 10), Context());

        Assert.True(result.IsValid);
        Assert.Equal("Loyer", result.Valid!.Description);
    }

    [Fact]
    public void Un_ajustement_ne_peut_pas_etre_une_serie()
    {
        var result = SeriesRules.Validate(SInput(type: OperationType.Adjustment), Context());

        Assert.Contains(SeriesError.TypeNotAllowed, result.SeriesErrors);
        Assert.Null(result.Valid);
    }

    [Fact]
    public void La_date_de_fin_peut_egaler_la_date_de_debut_mais_pas_la_preceder()
    {
        Assert.True(SeriesRules.Validate(SInput(start: D(2026, 11, 1), end: D(2026, 11, 1)), Context()).IsValid);
        Assert.Contains(SeriesError.EndBeforeStart, SeriesRules.Validate(SInput(start: D(2026, 11, 1), end: D(2026, 10, 31)), Context()).SeriesErrors);
    }

    [Fact]
    public void Une_periodicite_invalide_est_refusee()
    {
        Assert.Contains(SeriesError.RecurrenceInvalid, SeriesRules.Validate(SInput(recurrence: new Recurrence(RecurrenceUnit.Week, 0)), Context()).SeriesErrors);
    }

    [Fact]
    public void Les_regles_d_une_operation_s_appliquent_a_la_serie()
    {
        Assert.Contains(OperationError.AmountNotPositive, SeriesRules.Validate(SInput(amountCents: 0), Context()).OperationErrors);
        Assert.Contains(OperationError.AccountArchived, SeriesRules.Validate(SInput(account: 3), Context()).OperationErrors);
        Assert.Contains(OperationError.CategoryKindMismatch, SeriesRules.Validate(SInput(category: 11), Context()).OperationErrors);
        Assert.True(SeriesRules.Validate(SInput(type: OperationType.Transfer, destination: 2), Context()).IsValid);
        Assert.False(SeriesRules.Validate(SInput(type: OperationType.Transfer, destination: 1), Context()).IsValid);
    }

    [Fact]
    public void Les_echeances_passees_sont_rattrapees_avec_leurs_dates_d_origine()
    {
        var due = SeriesRules.DueDates(S(start: D(2026, 8, 31)), D(2026, 11, 4), new HashSet<DateOnly>(), false);

        Assert.Equal([D(2026, 8, 31), D(2026, 9, 30), D(2026, 10, 31)], due);
    }

    [Fact]
    public void L_echeance_du_jour_est_due()
    {
        Assert.Equal([D(2026, 11, 4)], SeriesRules.DueDates(S(start: D(2026, 11, 4)), D(2026, 11, 4), new HashSet<DateOnly>(), false));
        Assert.Empty(SeriesRules.DueDates(S(start: D(2026, 11, 5)), D(2026, 11, 4), new HashSet<DateOnly>(), false));
    }

    [Fact]
    public void Une_occurrence_deja_generee_ou_supprimee_ne_l_est_jamais_de_nouveau()
    {
        var due = SeriesRules.DueDates(S(start: D(2026, 8, 31)), D(2026, 11, 4), new HashSet<DateOnly> { D(2026, 9, 30) }, false);

        Assert.Equal([D(2026, 8, 31), D(2026, 10, 31)], due);
    }

    [Theory]
    [InlineData(SeriesState.Suspended)]
    [InlineData(SeriesState.Stopped)]
    public void Une_serie_suspendue_ou_arretee_ne_genere_rien(SeriesState state)
    {
        Assert.Empty(SeriesRules.DueDates(S(state: state), D(2026, 11, 4), new HashSet<DateOnly>(), false));
        Assert.Empty(SeriesRules.Upcoming(S(state: state), D(2026, 11, 4), D(2027, 1, 1), false));
        Assert.Null(SeriesRules.Next(S(state: state), D(2026, 11, 4), false));
    }

    [Fact]
    public void Une_serie_dont_un_compte_est_archive_ne_genere_rien()
    {
        Assert.Empty(SeriesRules.DueDates(S(), D(2026, 11, 4), new HashSet<DateOnly>(), true));
        Assert.Empty(SeriesRules.Upcoming(S(), D(2026, 11, 4), D(2027, 1, 1), true));
        Assert.Null(SeriesRules.Next(S(), D(2026, 11, 4), true));
    }

    [Fact]
    public void Apres_une_reprise_les_echeances_manquees_sont_ignorees()
    {
        var due = SeriesRules.DueDates(S(start: D(2026, 8, 31), resume: D(2026, 10, 15)), D(2026, 11, 4), new HashSet<DateOnly>(), false);

        Assert.Equal([D(2026, 10, 31)], due);
    }

    [Fact]
    public void La_date_de_fin_arrete_le_rattrapage()
    {
        var due = SeriesRules.DueDates(S(start: D(2026, 8, 31), end: D(2026, 9, 30)), D(2026, 11, 4), new HashSet<DateOnly>(), false);

        Assert.Equal([D(2026, 8, 31), D(2026, 9, 30)], due);
        Assert.Null(SeriesRules.Next(S(start: D(2026, 8, 31), end: D(2026, 9, 30)), D(2026, 11, 4), false));
    }

    [Fact]
    public void Les_prochaines_occurrences_commencent_demain()
    {
        var upcoming = SeriesRules.Upcoming(S(start: D(2026, 1, 4), recurrence: Recurrence.Monthly), D(2026, 11, 4), D(2027, 1, 4), false);

        Assert.Equal([D(2026, 12, 4), D(2027, 1, 4)], upcoming);
        Assert.Equal(D(2026, 12, 4), SeriesRules.Next(S(start: D(2026, 1, 4)), D(2026, 11, 4), false));
        Assert.Empty(SeriesRules.Upcoming(S(), D(2026, 11, 4), D(2026, 11, 4), false));
    }

    [Fact]
    public void Les_prochaines_occurrences_respectent_une_reprise_future()
    {
        Assert.Equal(D(2027, 1, 4), SeriesRules.Next(S(start: D(2026, 1, 4), resume: D(2026, 12, 20)), D(2026, 11, 4), false));
        Assert.Equal([D(2027, 1, 4)], SeriesRules.Upcoming(S(start: D(2026, 1, 4), resume: D(2026, 12, 20)), D(2026, 11, 4), D(2027, 1, 31), false));
    }

    [Fact]
    public void Un_virement_est_concerne_par_l_archivage_de_l_un_ou_l_autre_compte()
    {
        var states = new Dictionary<long, AccountState> { [1] = AccountState.Active, [2] = AccountState.Archived, [4] = AccountState.Active };

        Assert.True(SeriesRules.TouchesArchivedAccount(S(account: 1, destination: 2), states));
        Assert.True(SeriesRules.TouchesArchivedAccount(S(account: 2, destination: 1), states));
        Assert.False(SeriesRules.TouchesArchivedAccount(S(account: 1, destination: 4), states));
        Assert.False(SeriesRules.TouchesArchivedAccount(S(account: 1), states));
    }

    [Fact]
    public void Le_nombre_d_occurrences_retroactives_est_annonce()
    {
        Assert.Equal(3, SeriesRules.RetroactiveCount(SInput(start: D(2026, 8, 31)), D(2026, 11, 4)));
        Assert.Equal(1, SeriesRules.RetroactiveCount(SInput(start: D(2026, 11, 4)), D(2026, 11, 4)));
        Assert.Equal(0, SeriesRules.RetroactiveCount(SInput(start: D(2026, 11, 5)), D(2026, 11, 4)));
        Assert.Equal(0, SeriesRules.RetroactiveCount(SInput(start: D(2026, 8, 31), recurrence: new Recurrence(RecurrenceUnit.Day, 0)), D(2026, 11, 4)));
    }
}
