using BudgetApp.Core.Recurrences;

namespace BudgetApp.Tests;

// Protège le calendrier des séries (§8.5.2) : pas de dérive, fin de mois, 29 février, périodicités personnalisées, bornes incluses.
public class SeriesScheduleTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static List<DateOnly> All(DateOnly start, DateOnly? end, Recurrence recurrence, DateOnly from, DateOnly to) =>
        SeriesSchedule.Between(start, end, recurrence, from, to).ToList();

    [Fact]
    public void Une_serie_du_31_tombe_le_dernier_jour_des_mois_courts_sans_deriver()
    {
        var dates = All(D(2026, 1, 31), null, Recurrence.Monthly, D(2026, 1, 1), D(2026, 6, 30));

        Assert.Equal([D(2026, 1, 31), D(2026, 2, 28), D(2026, 3, 31), D(2026, 4, 30), D(2026, 5, 31), D(2026, 6, 30)], dates);
    }

    [Fact]
    public void Une_serie_du_30_tombe_le_29_fevrier_une_annee_bissextile()
    {
        var dates = All(D(2028, 1, 30), null, Recurrence.Monthly, D(2028, 1, 1), D(2028, 3, 31));

        Assert.Equal([D(2028, 1, 30), D(2028, 2, 29), D(2028, 3, 30)], dates);
    }

    [Fact]
    public void Une_serie_annuelle_du_29_fevrier_tombe_le_28_fevrier_les_annees_non_bissextiles()
    {
        var dates = All(D(2024, 2, 29), null, Recurrence.Yearly, D(2024, 1, 1), D(2028, 12, 31));

        Assert.Equal([D(2024, 2, 29), D(2025, 2, 28), D(2026, 2, 28), D(2027, 2, 28), D(2028, 2, 29)], dates);
    }

    [Fact]
    public void Une_serie_trimestrielle_change_d_annee()
    {
        var dates = All(D(2026, 11, 15), null, Recurrence.Quarterly, D(2026, 1, 1), D(2027, 9, 1));

        Assert.Equal([D(2026, 11, 15), D(2027, 2, 15), D(2027, 5, 15), D(2027, 8, 15)], dates);
    }

    [Fact]
    public void Une_serie_hebdomadaire_et_une_serie_tous_les_10_jours()
    {
        Assert.Equal([D(2026, 12, 28), D(2027, 1, 4), D(2027, 1, 11)], All(D(2026, 12, 28), null, Recurrence.Weekly, D(2026, 12, 1), D(2027, 1, 12)));
        Assert.Equal([D(2026, 2, 20), D(2026, 3, 2), D(2026, 3, 12)], All(D(2026, 2, 20), null, new Recurrence(RecurrenceUnit.Day, 10), D(2026, 1, 1), D(2026, 3, 12)));
    }

    [Fact]
    public void Toutes_les_deux_semaines_et_tous_les_deux_ans()
    {
        Assert.Equal([D(2026, 1, 5), D(2026, 1, 19), D(2026, 2, 2)], All(D(2026, 1, 5), null, new Recurrence(RecurrenceUnit.Week, 2), D(2026, 1, 1), D(2026, 2, 15)));
        Assert.Equal([D(2026, 3, 1), D(2028, 3, 1)], All(D(2026, 3, 1), null, new Recurrence(RecurrenceUnit.Year, 2), D(2026, 1, 1), D(2029, 12, 31)));
    }

    [Fact]
    public void La_date_de_fin_est_incluse_et_borne_les_occurrences()
    {
        var dates = All(D(2026, 1, 10), D(2026, 3, 10), Recurrence.Monthly, D(2026, 1, 1), D(2026, 12, 31));

        Assert.Equal([D(2026, 1, 10), D(2026, 2, 10), D(2026, 3, 10)], dates);
    }

    [Fact]
    public void Les_bornes_from_et_to_sont_incluses()
    {
        var dates = All(D(2026, 1, 1), null, Recurrence.Daily, D(2026, 1, 5), D(2026, 1, 7));

        Assert.Equal([D(2026, 1, 5), D(2026, 1, 6), D(2026, 1, 7)], dates);
    }

    [Fact]
    public void Rien_avant_la_date_de_debut_ni_si_la_plage_est_vide()
    {
        Assert.Empty(All(D(2026, 5, 1), null, Recurrence.Monthly, D(2026, 1, 1), D(2026, 4, 30)));
        Assert.Empty(All(D(2026, 1, 1), null, Recurrence.Monthly, D(2026, 3, 2), D(2026, 3, 1)));
        Assert.Empty(All(D(2026, 1, 1), D(2026, 2, 1), Recurrence.Monthly, D(2026, 3, 1), D(2026, 12, 31)));
    }

    [Fact]
    public void Une_plage_lointaine_ne_saute_aucune_occurrence_de_fin_de_mois()
    {
        // Le saut direct vers la plage demandée ne doit pas perdre l'occurrence du 28 février.
        var dates = All(D(2000, 1, 31), null, Recurrence.Monthly, D(2026, 2, 1), D(2026, 3, 31));

        Assert.Equal([D(2026, 2, 28), D(2026, 3, 31)], dates);
    }

    [Fact]
    public void Une_serie_quotidienne_ancienne_est_calculee_sans_parcourir_les_annees_passees()
    {
        var dates = All(D(1, 1, 1), null, Recurrence.Daily, D(9999, 12, 30), D(9999, 12, 31));

        Assert.Equal([D(9999, 12, 30), D(9999, 12, 31)], dates);
    }

    [Fact]
    public void Les_dates_au_dela_de_l_an_9999_s_arretent_proprement()
    {
        Assert.Null(SeriesSchedule.DateAt(D(9999, 12, 31), Recurrence.Daily, 1));
        Assert.Null(SeriesSchedule.DateAt(D(9999, 12, 31), Recurrence.Monthly, 1));
        Assert.Equal([D(9999, 12, 1)], All(D(9999, 12, 1), null, Recurrence.Monthly, D(9999, 1, 1), DateOnly.MaxValue));
    }

    [Fact]
    public void L_occurrence_n_est_calculee_depuis_la_date_de_debut()
    {
        Assert.Equal(D(2026, 1, 31), SeriesSchedule.DateAt(D(2026, 1, 31), Recurrence.Monthly, 0));
        Assert.Equal(D(2026, 3, 31), SeriesSchedule.DateAt(D(2026, 1, 31), Recurrence.Monthly, 2));
        Assert.Equal(D(2027, 1, 31), SeriesSchedule.DateAt(D(2026, 1, 31), Recurrence.Monthly, 12));
    }

    [Fact]
    public void Une_periodicite_invalide_est_refusee()
    {
        Assert.False(new Recurrence(RecurrenceUnit.Month, 0).IsValid);
        Assert.False(new Recurrence(RecurrenceUnit.Month, 1001).IsValid);
        Assert.False(new Recurrence((RecurrenceUnit)9, 1).IsValid);
        Assert.True(new Recurrence(RecurrenceUnit.Day, 1000).IsValid);
        Assert.Throws<ArgumentException>(() => SeriesSchedule.DateAt(D(2026, 1, 1), new Recurrence(RecurrenceUnit.Day, 0), 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SeriesSchedule.DateAt(D(2026, 1, 1), Recurrence.Daily, -1));
    }

    [Theory]
    [InlineData(RecurrenceUnit.Day, 1, "Tous les jours")]
    [InlineData(RecurrenceUnit.Day, 3, "Tous les 3 jours")]
    [InlineData(RecurrenceUnit.Week, 1, "Toutes les semaines")]
    [InlineData(RecurrenceUnit.Week, 2, "Toutes les 2 semaines")]
    [InlineData(RecurrenceUnit.Month, 1, "Tous les mois")]
    [InlineData(RecurrenceUnit.Month, 3, "Tous les 3 mois (trimestrielle)")]
    [InlineData(RecurrenceUnit.Month, 6, "Tous les 6 mois")]
    [InlineData(RecurrenceUnit.Year, 1, "Tous les ans")]
    [InlineData(RecurrenceUnit.Year, 2, "Tous les 2 ans")]
    public void La_periodicite_est_decrite_en_francais(RecurrenceUnit unit, int interval, string expected)
    {
        Assert.Equal(expected, SeriesSchedule.Describe(new Recurrence(unit, interval)));
    }
}
