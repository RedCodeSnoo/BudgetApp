using BudgetApp.Desktop.Controls;
using BudgetApp.Desktop.ViewModels;

namespace BudgetApp.Tests;

// Saisie des dates (demande de l'utilisateur du 2026-11-28) : on tape les chiffres, les « / » se placent tout seuls.
public class DateMaskTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("2", "2")]
    [InlineData("25", "25")]
    [InlineData("251", "25/1")]
    [InlineData("2511", "25/11")]
    [InlineData("25112", "25/11/2")]
    [InlineData("25112026", "25/11/2026")]
    [InlineData("251120269", "25/11/2026")]
    [InlineData("25/11/2026", "25/11/2026")]
    [InlineData("25/", "25/")]
    [InlineData("1/3/2026", "01/03/2026")]
    [InlineData("1.3.26", "01/03/26")]
    [InlineData("1-12-2026", "01/12/2026")]
    [InlineData("ab2c5", "25")]
    [InlineData("/12", "12")]
    public void Les_chiffres_tapes_deviennent_une_date(string typed, string expected) => Assert.Equal(expected, DateMask.Format(typed));

    [Theory]
    [InlineData("25/11/2026")]
    [InlineData("01/03/")]
    [InlineData("29/02/2028")]
    public void Une_date_deja_mise_en_forme_ne_change_plus(string text) => Assert.Equal(text, DateMask.Format(DateMask.Format(text)));

    [Fact]
    public void Une_date_complete_tapee_en_chiffres_est_lue()
    {
        Assert.True(FrenchDate.TryParse(DateMask.Format("29022028"), out var date));
        Assert.Equal(new DateOnly(2028, 2, 29), date);
        Assert.False(FrenchDate.TryParse(DateMask.Format("2511"), out _));
    }
}
