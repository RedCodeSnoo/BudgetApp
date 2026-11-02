using System.Reflection;
using BudgetApp.Core.Periods;

namespace BudgetApp.Tests;

// Protège DatePeriod : période de dates, début et fin inclus, validée à la création.
// La valeur par défaut est la période d'un seul jour, le 1er janvier de l'an 1.
public class DatePeriodTests
{
    [Fact]
    public void Une_periode_conserve_son_debut_et_sa_fin()
    {
        var period = new DatePeriod(D(2026, 11, 2), D(2026, 11, 8));

        Assert.Equal(D(2026, 11, 2), period.Start);
        Assert.Equal(D(2026, 11, 8), period.End);
    }

    [Fact]
    public void Une_periode_d_un_seul_jour_est_valide()
    {
        var period = new DatePeriod(D(2026, 11, 2), D(2026, 11, 2));

        Assert.Equal(1, period.DayCount);
        Assert.True(period.Contains(D(2026, 11, 2)));
    }

    [Fact]
    public void Une_fin_avant_le_debut_est_refusee()
    {
        var exception = Assert.Throws<ArgumentException>(() => new DatePeriod(D(2026, 11, 8), D(2026, 11, 7)));

        Assert.Equal("end", exception.ParamName);
    }

    [Theory]
    [InlineData(2026, 11, 1, false)]
    [InlineData(2026, 11, 2, true)]
    [InlineData(2026, 11, 5, true)]
    [InlineData(2026, 11, 8, true)]
    [InlineData(2026, 11, 9, false)]
    public void Contains_inclut_le_debut_et_la_fin(int year, int month, int day, bool expected)
    {
        var period = new DatePeriod(D(2026, 11, 2), D(2026, 11, 8));

        Assert.Equal(expected, period.Contains(D(year, month, day)));
    }

    [Theory]
    [InlineData(2026, 11, 2, 2026, 11, 8, 7)]
    [InlineData(2024, 2, 1, 2024, 2, 29, 29)]
    [InlineData(2026, 11, 2, 2026, 11, 2, 1)]
    [InlineData(2025, 12, 29, 2026, 1, 4, 7)]
    [InlineData(1, 1, 1, 9999, 12, 31, 3652059)]
    public void DayCount_compte_le_debut_et_la_fin(int startYear, int startMonth, int startDay, int endYear, int endMonth, int endDay, int expected)
    {
        var period = new DatePeriod(D(startYear, startMonth, startDay), D(endYear, endMonth, endDay));

        Assert.Equal(expected, period.DayCount);
    }

    [Fact]
    public void Deux_periodes_de_memes_dates_sont_egales()
    {
        var a = new DatePeriod(D(2026, 11, 2), D(2026, 11, 8));
        var b = new DatePeriod(D(2026, 11, 2), D(2026, 11, 8));

        Assert.True(a == b);
        Assert.False(a != b);
        Assert.True(a.Equals(b));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Deux_periodes_de_dates_differentes_ne_sont_pas_egales()
    {
        var reference = new DatePeriod(D(2026, 11, 2), D(2026, 11, 8));
        var otherStart = new DatePeriod(D(2026, 11, 3), D(2026, 11, 8));
        var otherEnd = new DatePeriod(D(2026, 11, 2), D(2026, 11, 9));

        Assert.False(reference == otherStart);
        Assert.True(reference != otherEnd);
        Assert.False(reference.Equals(otherStart));
    }

    [Fact]
    public void Equals_avec_un_autre_type_ou_null_renvoie_faux()
    {
        var period = new DatePeriod(D(2026, 11, 2), D(2026, 11, 8));

        Assert.False(period.Equals(null));
        Assert.False(period.Equals("2026-11-02"));
    }

    [Fact]
    public void La_valeur_par_defaut_est_le_premier_jour_representable()
    {
        var period = default(DatePeriod);

        Assert.Equal(D(1, 1, 1), period.Start);
        Assert.Equal(D(1, 1, 1), period.End);
        Assert.Equal(1, period.DayCount);
        Assert.True(period.Contains(D(1, 1, 1)));
        Assert.False(period.Contains(D(1, 1, 2)));
        Assert.Equal(new DatePeriod(D(1, 1, 1), D(1, 1, 1)), period);
    }

    [Fact]
    public void Un_tableau_de_periodes_est_initialise_au_premier_jour_representable()
    {
        var periods = new DatePeriod[2];

        Assert.All(periods, period => Assert.Equal(new DatePeriod(DateOnly.MinValue, DateOnly.MinValue), period));
    }

    [Fact]
    public void Tous_les_champs_de_DatePeriod_sont_en_lecture_seule()
    {
        var fields = typeof(DatePeriod).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.NotEmpty(fields);
        Assert.All(fields, field => Assert.True(field.IsInitOnly, field.Name));
    }

    private static DateOnly D(int year, int month, int day) => new(year, month, day);
}
