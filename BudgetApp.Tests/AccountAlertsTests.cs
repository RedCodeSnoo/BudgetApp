using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège les alertes de solde (§7.2) : solde négatif, et dépassement STRICT de la limite de découvert.
// Une limite de 200 € autorise −200 € ; −200,01 € la dépasse ; avec une limite à zéro, tout solde négatif la dépasse.
public class AccountAlertsTests
{
    private static AccountAlert Evaluate(long balanceCents, long? limitCents) =>
        AccountAlerts.Evaluate(Money.FromCents(balanceCents), limitCents is { } limit ? Money.FromCents(limit) : null);

    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(12345L)]
    [InlineData(long.MaxValue)]
    public void Un_solde_positif_ou_nul_sans_limite_ne_declenche_aucune_alerte(long balance)
    {
        Assert.Equal(AccountAlert.None, Evaluate(balance, null));
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(-20001L)]
    [InlineData(long.MinValue)]
    public void Un_solde_negatif_sans_limite_declenche_l_alerte_de_solde_negatif(long balance)
    {
        Assert.Equal(AccountAlert.NegativeBalance, Evaluate(balance, null));
    }

    [Theory]
    [InlineData(-19999L, AccountAlert.NegativeBalance)]
    [InlineData(-20000L, AccountAlert.NegativeBalance)]     // −200,00 € avec une limite de 200 € : autorisé
    [InlineData(-20001L, AccountAlert.OverdraftExceeded)]   // −200,01 € : la limite est dépassée
    [InlineData(-30000L, AccountAlert.OverdraftExceeded)]
    [InlineData(-1L, AccountAlert.NegativeBalance)]
    [InlineData(0L, AccountAlert.None)]
    [InlineData(50000L, AccountAlert.None)]
    public void Le_depassement_d_une_limite_de_200_euros_est_strict(long balance, AccountAlert expected)
    {
        Assert.Equal(expected, Evaluate(balance, 20000));
    }

    [Theory]
    [InlineData(-1L, AccountAlert.OverdraftExceeded)]       // limite à zéro : tout solde négatif la dépasse
    [InlineData(-100L, AccountAlert.OverdraftExceeded)]
    [InlineData(long.MinValue, AccountAlert.OverdraftExceeded)]
    [InlineData(0L, AccountAlert.None)]
    [InlineData(1L, AccountAlert.None)]
    public void Avec_une_limite_a_zero_tout_solde_negatif_depasse_la_limite(long balance, AccountAlert expected)
    {
        Assert.Equal(expected, Evaluate(balance, 0));
    }

    [Fact]
    public void Les_valeurs_extremes_ne_provoquent_aucun_depassement_de_capacite()
    {
        // −(2^63 − 1) avec une limite de 2^63 − 1 : exactement à la limite, donc autorisé.
        Assert.Equal(AccountAlert.NegativeBalance, Evaluate(-long.MaxValue, long.MaxValue));

        // −2^63 avec une limite de 2^63 − 1 : un centime de plus que la limite.
        Assert.Equal(AccountAlert.OverdraftExceeded, Evaluate(long.MinValue, long.MaxValue));

        Assert.Equal(AccountAlert.None, Evaluate(long.MaxValue, long.MaxValue));
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void Une_limite_negative_est_refusee(long limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Evaluate(-5000, limit));
        Assert.Throws<ArgumentOutOfRangeException>(() => Evaluate(5000, limit));
    }

    [Fact]
    public void L_alerte_de_depassement_est_distincte_de_l_alerte_de_solde_negatif()
    {
        Assert.NotEqual(AccountAlert.NegativeBalance, AccountAlert.OverdraftExceeded);
        Assert.NotEqual(AccountAlert.None, AccountAlert.NegativeBalance);
    }
}
