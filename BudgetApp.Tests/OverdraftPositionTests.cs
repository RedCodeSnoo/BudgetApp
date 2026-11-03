using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège la position du solde par rapport à la limite de découvert (§7.2) : utilisé, restant, dépassement strict.
// Exemple du cahier des charges : limite de 200 € ; −200 € est dans la limite, −200,01 € la dépasse.
public class OverdraftPositionTests
{
    private static OverdraftPosition Of(long balanceCents, long limitCents) =>
        OverdraftPosition.Of(Money.FromCents(balanceCents), Money.FromCents(limitCents));

    [Theory]
    // solde, limite, utilisé, restant, dépassement
    [InlineData(0L, 20000L, 0L, 20000L, 0L)]
    [InlineData(100000L, 20000L, 0L, 20000L, 0L)]
    [InlineData(-4230L, 20000L, 4230L, 15770L, 0L)]
    [InlineData(-19999L, 20000L, 19999L, 1L, 0L)]
    [InlineData(-20000L, 20000L, 20000L, 0L, 0L)]       // exactement à la limite : autorisé, rien de restant, aucun dépassement
    [InlineData(-20001L, 20000L, 20001L, 0L, 1L)]       // −200,01 € : dépassement d'un centime
    [InlineData(-62000L, 50000L, 62000L, 0L, 12000L)]
    public void La_position_est_calculee_en_centimes_exacts(long balance, long limit, long used, long remaining, long exceeded)
    {
        var position = Of(balance, limit);

        Assert.Equal(used, position.Used.Cents);
        Assert.Equal(remaining, position.Remaining.Cents);
        Assert.Equal(exceeded, position.Exceeded.Cents);
    }

    [Theory]
    [InlineData(0L, 0L, 0L, 0L)]
    [InlineData(5000L, 0L, 0L, 0L)]
    [InlineData(-1L, 0L, 1L, 1L)]                        // limite à zéro : tout solde négatif la dépasse
    [InlineData(-5000L, 0L, 5000L, 5000L)]
    public void Avec_une_limite_a_zero_tout_decouvert_est_un_depassement(long balance, long limit, long used, long exceeded)
    {
        var position = Of(balance, limit);

        Assert.Equal(used, position.Used.Cents);
        Assert.Equal(0, position.Remaining.Cents);
        Assert.Equal(exceeded, position.Exceeded.Cents);
    }

    [Fact]
    public void Au_plus_un_des_deux_montants_restant_et_depassement_est_non_nul()
    {
        foreach (var balance in new long[] { 0, -1, -19999, -20000, -20001, -999999 })
        {
            var position = Of(balance, 20000);

            Assert.True(position.Remaining.Cents == 0 || position.Exceeded.Cents == 0, $"solde {balance}");
        }
    }

    [Fact]
    public void Les_valeurs_extremes_sont_calculees_sans_depassement_de_capacite()
    {
        var atLimit = Of(-long.MaxValue, long.MaxValue);
        var overByOne = Of(-long.MaxValue, long.MaxValue - 1);
        var bigPositive = Of(long.MaxValue, long.MaxValue);

        Assert.Equal(long.MaxValue, atLimit.Used.Cents);
        Assert.Equal(0, atLimit.Remaining.Cents);
        Assert.Equal(0, atLimit.Exceeded.Cents);
        Assert.Equal(1, overByOne.Exceeded.Cents);
        Assert.Equal(long.MaxValue, bigPositive.Remaining.Cents);
    }

    [Fact]
    public void Le_plus_petit_solde_possible_est_signale_par_une_erreur_explicite()
    {
        Assert.Throws<OverflowException>(() => Of(long.MinValue, 100));
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(long.MinValue)]
    public void Une_limite_negative_est_refusee(long limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Of(-100, limit));
    }

    [Fact]
    public void La_position_est_coherente_avec_l_alerte_de_depassement()
    {
        foreach (var balance in new long[] { 0, -1, -20000, -20001, -62000 })
        {
            var exceeded = Of(balance, 20000).Exceeded.Cents > 0;
            var alert = AccountAlerts.Evaluate(Money.FromCents(balance), Money.FromCents(20000));

            Assert.Equal(exceeded, alert == AccountAlert.OverdraftExceeded);
        }
    }
}
