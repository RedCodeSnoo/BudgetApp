using BudgetApp.Core.Periods;

namespace BudgetApp.Tests;

// Protège MonthDays : nombre de jours d'un mois et règle validée du jour absent d'un mois,
// qui tombe le dernier jour de ce mois (§8.5.2, décision 6). Les valeurs attendues sont écrites en dur.
public class MonthDaysTests
{
    [Theory]
    [InlineData(2025, 1, 31)]
    [InlineData(2025, 2, 28)]
    [InlineData(2025, 3, 31)]
    [InlineData(2025, 4, 30)]
    [InlineData(2025, 5, 31)]
    [InlineData(2025, 6, 30)]
    [InlineData(2025, 7, 31)]
    [InlineData(2025, 8, 31)]
    [InlineData(2025, 9, 30)]
    [InlineData(2025, 10, 31)]
    [InlineData(2025, 11, 30)]
    [InlineData(2025, 12, 31)]
    [InlineData(2024, 2, 29)]
    [InlineData(2000, 2, 29)]
    [InlineData(1900, 2, 28)]
    [InlineData(2100, 2, 28)]
    [InlineData(2400, 2, 29)]
    [InlineData(1, 2, 28)]
    [InlineData(9999, 2, 28)]
    public void LastDay_renvoie_le_nombre_de_jours_du_mois(int year, int month, int expected)
    {
        Assert.Equal(expected, MonthDays.LastDay(year, month));
    }

    [Theory]
    // Février : les jours 29, 30 et 31 sont ramenés au dernier jour selon l'année.
    [InlineData(2025, 2, 31, 2025, 2, 28)]
    [InlineData(2025, 2, 30, 2025, 2, 28)]
    [InlineData(2025, 2, 29, 2025, 2, 28)]
    [InlineData(2024, 2, 31, 2024, 2, 29)]
    [InlineData(2024, 2, 30, 2024, 2, 29)]
    [InlineData(2024, 2, 29, 2024, 2, 29)]
    // Mois de 30 jours.
    [InlineData(2025, 4, 31, 2025, 4, 30)]
    [InlineData(2025, 6, 31, 2025, 6, 30)]
    [InlineData(2025, 11, 31, 2025, 11, 30)]
    // Mois de 31 jours : le jour 31 existe.
    [InlineData(2025, 1, 31, 2025, 1, 31)]
    [InlineData(2025, 3, 31, 2025, 3, 31)]
    [InlineData(2025, 12, 31, 2025, 12, 31)]
    // Jours présents : inchangés.
    [InlineData(2025, 11, 30, 2025, 11, 30)]
    [InlineData(2025, 11, 15, 2025, 11, 15)]
    [InlineData(2025, 11, 1, 2025, 11, 1)]
    [InlineData(2025, 2, 28, 2025, 2, 28)]
    // Bornes des dates représentables.
    [InlineData(1, 1, 31, 1, 1, 31)]
    [InlineData(9999, 12, 31, 9999, 12, 31)]
    public void DateOrLastDay_ramene_un_jour_absent_au_dernier_jour_du_mois(
        int year, int month, int day,
        int expectedYear, int expectedMonth, int expectedDay)
    {
        var date = MonthDays.DateOrLastDay(year, month, day);

        Assert.Equal(new DateOnly(expectedYear, expectedMonth, expectedDay), date);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(-1, 1)]
    [InlineData(10000, 1)]
    public void LastDay_refuse_une_annee_hors_limites(int year, int month)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => MonthDays.LastDay(year, month));

        Assert.Equal("year", exception.ParamName);
    }

    [Theory]
    [InlineData(2025, 0)]
    [InlineData(2025, -1)]
    [InlineData(2025, 13)]
    public void LastDay_refuse_un_mois_hors_limites(int year, int month)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => MonthDays.LastDay(year, month));

        Assert.Equal("month", exception.ParamName);
    }

    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(10000, 1, 1)]
    public void DateOrLastDay_refuse_une_annee_hors_limites(int year, int month, int day)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => MonthDays.DateOrLastDay(year, month, day));

        Assert.Equal("year", exception.ParamName);
    }

    [Theory]
    [InlineData(2025, 0, 1)]
    [InlineData(2025, 13, 1)]
    public void DateOrLastDay_refuse_un_mois_hors_limites(int year, int month, int day)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => MonthDays.DateOrLastDay(year, month, day));

        Assert.Equal("month", exception.ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(32)]
    public void DateOrLastDay_refuse_un_jour_hors_limites(int day)
    {
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => MonthDays.DateOrLastDay(2025, 2, day));

        Assert.Equal("day", exception.ParamName);
    }
}
