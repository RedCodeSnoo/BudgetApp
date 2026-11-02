using BudgetApp.Core.Periods;

namespace BudgetApp.Tests;

// Protège les périodes du calendrier : semaine du lundi au dimanche et mois civil (§11.1), cas limites du §20.
// Les jours de la semaine des dates choisies ont été contrôlés avec un outil indépendant du code testé.
public class CalendarPeriodsTests
{
    [Theory]
    // Semaine du lundi 2 au dimanche 8 novembre 2026, depuis chacun de ses sept jours.
    [InlineData(2026, 11, 2, 2026, 11, 2, 2026, 11, 8)]
    [InlineData(2026, 11, 3, 2026, 11, 2, 2026, 11, 8)]
    [InlineData(2026, 11, 4, 2026, 11, 2, 2026, 11, 8)]
    [InlineData(2026, 11, 5, 2026, 11, 2, 2026, 11, 8)]
    [InlineData(2026, 11, 6, 2026, 11, 2, 2026, 11, 8)]
    [InlineData(2026, 11, 7, 2026, 11, 2, 2026, 11, 8)]
    [InlineData(2026, 11, 8, 2026, 11, 2, 2026, 11, 8)]
    // Un lundi et un dimanche restent dans leur propre semaine.
    [InlineData(2023, 12, 25, 2023, 12, 25, 2023, 12, 31)]
    [InlineData(2023, 12, 31, 2023, 12, 25, 2023, 12, 31)]
    // Semaine à cheval sur deux mois.
    [InlineData(2026, 10, 26, 2026, 10, 26, 2026, 11, 1)]
    [InlineData(2026, 10, 30, 2026, 10, 26, 2026, 11, 1)]
    [InlineData(2026, 11, 1, 2026, 10, 26, 2026, 11, 1)]
    // Semaine contenant un 29 février.
    [InlineData(2024, 2, 29, 2024, 2, 26, 2024, 3, 3)]
    [InlineData(2024, 3, 3, 2024, 2, 26, 2024, 3, 3)]
    [InlineData(2028, 2, 28, 2028, 2, 28, 2028, 3, 5)]
    [InlineData(2028, 2, 29, 2028, 2, 28, 2028, 3, 5)]
    [InlineData(2028, 3, 5, 2028, 2, 28, 2028, 3, 5)]
    // Semaine à cheval sur deux années.
    [InlineData(2025, 12, 29, 2025, 12, 29, 2026, 1, 4)]
    [InlineData(2025, 12, 31, 2025, 12, 29, 2026, 1, 4)]
    [InlineData(2026, 1, 1, 2025, 12, 29, 2026, 1, 4)]
    [InlineData(2026, 1, 4, 2025, 12, 29, 2026, 1, 4)]
    public void WeekContaining_va_du_lundi_au_dimanche(
        int year, int month, int day,
        int startYear, int startMonth, int startDay,
        int endYear, int endMonth, int endDay)
    {
        var week = CalendarPeriods.WeekContaining(D(year, month, day));

        Assert.Equal(D(startYear, startMonth, startDay), week.Start);
        Assert.Equal(D(endYear, endMonth, endDay), week.End);
        Assert.Equal(7, week.DayCount);
    }

    [Fact]
    public void Le_premier_jour_representable_est_un_lundi()
    {
        Assert.Equal(DayOfWeek.Monday, DateOnly.MinValue.DayOfWeek);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(1, 1, 2)]
    [InlineData(1, 1, 3)]
    [InlineData(1, 1, 4)]
    [InlineData(1, 1, 5)]
    [InlineData(1, 1, 6)]
    [InlineData(1, 1, 7)]
    public void La_borne_basse_est_valide_la_semaine_du_1er_au_7_janvier_de_l_an_1(int year, int month, int day)
    {
        var week = CalendarPeriods.WeekContaining(D(year, month, day));

        Assert.Equal(DateOnly.MinValue, week.Start);
        Assert.Equal(D(1, 1, 7), week.End);
    }

    [Fact]
    public void Le_dernier_jour_representable_est_un_vendredi()
    {
        Assert.Equal(DayOfWeek.Friday, DateOnly.MaxValue.DayOfWeek);
    }

    [Theory]
    [InlineData(9999, 12, 20)]
    [InlineData(9999, 12, 23)]
    [InlineData(9999, 12, 26)]
    public void La_derniere_semaine_complete_representable_va_du_20_au_26_decembre_9999(int year, int month, int day)
    {
        var week = CalendarPeriods.WeekContaining(D(year, month, day));

        Assert.Equal(D(9999, 12, 20), week.Start);
        Assert.Equal(D(9999, 12, 26), week.End);
    }

    [Theory]
    [InlineData(9999, 12, 27)]
    [InlineData(9999, 12, 28)]
    [InlineData(9999, 12, 29)]
    [InlineData(9999, 12, 30)]
    [InlineData(9999, 12, 31)]
    public void La_borne_haute_leve_ArgumentOutOfRangeException_quand_la_semaine_complete_depasse_les_dates_representables(int year, int month, int day)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => CalendarPeriods.WeekContaining(D(year, month, day)));

        Assert.Equal("date", exception.ParamName);
    }

    [Fact]
    public void La_date_maximale_representable_leve_ArgumentOutOfRangeException()
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => CalendarPeriods.WeekContaining(DateOnly.MaxValue));

        Assert.Equal("date", exception.ParamName);
    }

    [Theory]
    [InlineData(2026, 1, 15, 2026, 1, 1, 2026, 1, 31)]
    [InlineData(2026, 4, 10, 2026, 4, 1, 2026, 4, 30)]
    [InlineData(2024, 2, 10, 2024, 2, 1, 2024, 2, 29)]
    [InlineData(2024, 2, 29, 2024, 2, 1, 2024, 2, 29)]
    [InlineData(2025, 2, 28, 2025, 2, 1, 2025, 2, 28)]
    [InlineData(2025, 2, 1, 2025, 2, 1, 2025, 2, 28)]
    [InlineData(2000, 2, 15, 2000, 2, 1, 2000, 2, 29)]
    [InlineData(1900, 2, 15, 1900, 2, 1, 1900, 2, 28)]
    [InlineData(2100, 2, 15, 2100, 2, 1, 2100, 2, 28)]
    [InlineData(2025, 12, 31, 2025, 12, 1, 2025, 12, 31)]
    [InlineData(2026, 1, 1, 2026, 1, 1, 2026, 1, 31)]
    [InlineData(1, 1, 1, 1, 1, 1, 1, 1, 31)]
    [InlineData(9999, 12, 31, 9999, 12, 1, 9999, 12, 31)]
    public void MonthContaining_va_du_premier_au_dernier_jour_du_mois(
        int year, int month, int day,
        int startYear, int startMonth, int startDay,
        int endYear, int endMonth, int endDay)
    {
        var monthPeriod = CalendarPeriods.MonthContaining(D(year, month, day));

        Assert.Equal(D(startYear, startMonth, startDay), monthPeriod.Start);
        Assert.Equal(D(endYear, endMonth, endDay), monthPeriod.End);
    }

    private static DateOnly D(int year, int month, int day) => new(year, month, day);
}
