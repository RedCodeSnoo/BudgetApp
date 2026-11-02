using System.Reflection;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège le type Money : montant signé en centimes, valeur par défaut égale à zéro,
// et aucun dépassement de capacité silencieux. Les résultats attendus sont écrits en dur.
public class MoneyTests
{
    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(-1L)]
    [InlineData(1250L)]
    [InlineData(10000L)]
    [InlineData(-2500L)]
    [InlineData(long.MaxValue)]
    [InlineData(long.MinValue)]
    public void FromCents_conserve_la_valeur_en_centimes(long cents)
    {
        var money = Money.FromCents(cents);

        Assert.Equal(cents, money.Cents);
    }

    [Fact]
    public void Zero_vaut_zero_centime()
    {
        Assert.Equal(0L, Money.Zero.Cents);
    }

    [Fact]
    public void La_valeur_par_defaut_est_egale_a_zero()
    {
        var money = default(Money);

        Assert.Equal(0L, money.Cents);
        Assert.Equal(Money.Zero, money);
        Assert.True(money == Money.Zero);
    }

    [Fact]
    public void Un_tableau_de_Money_est_initialise_a_zero()
    {
        var amounts = new Money[3];

        Assert.All(amounts, amount => Assert.Equal(Money.Zero, amount));
    }

    [Fact]
    public void Une_propriete_Money_non_initialisee_vaut_zero()
    {
        var holder = new Holder();

        Assert.Equal(Money.Zero, holder.Value);
        Assert.Equal(0L, holder.Value.Cents);
    }

    [Fact]
    public void Un_montant_negatif_est_autorise()
    {
        var money = Money.FromCents(-1);

        Assert.Equal(-1L, money.Cents);
        Assert.Equal(-1, money.Sign);
    }

    [Theory]
    [InlineData(0L, 0)]
    [InlineData(1L, 1)]
    [InlineData(-1L, -1)]
    [InlineData(long.MaxValue, 1)]
    [InlineData(long.MinValue, -1)]
    public void Sign_renvoie_le_signe_du_montant(long cents, int expected)
    {
        Assert.Equal(expected, Money.FromCents(cents).Sign);
    }

    [Theory]
    [InlineData(1250L, 10000L, 11250L)]
    [InlineData(1000L, -2500L, -1500L)]
    [InlineData(-300L, -200L, -500L)]
    [InlineData(0L, 0L, 0L)]
    [InlineData(long.MaxValue, 0L, long.MaxValue)]
    [InlineData(long.MaxValue, -1L, 9223372036854775806L)]
    [InlineData(long.MinValue, 0L, long.MinValue)]
    [InlineData(long.MinValue, 1L, -9223372036854775807L)]
    [InlineData(long.MaxValue, long.MinValue, -1L)]
    public void Addition_renvoie_la_somme_exacte(long left, long right, long expected)
    {
        var result = Money.FromCents(left) + Money.FromCents(right);

        Assert.Equal(Money.FromCents(expected), result);
    }

    [Theory]
    [InlineData(10000L, 1250L, 8750L)]
    [InlineData(1250L, 10000L, -8750L)]
    [InlineData(0L, 1250L, -1250L)]
    [InlineData(-500L, -500L, 0L)]
    [InlineData(long.MaxValue, long.MaxValue, 0L)]
    [InlineData(long.MinValue, long.MinValue, 0L)]
    [InlineData(0L, -9223372036854775807L, long.MaxValue)]
    [InlineData(-1L, long.MaxValue, long.MinValue)]
    [InlineData(long.MaxValue, 0L, long.MaxValue)]
    [InlineData(long.MinValue, 0L, long.MinValue)]
    [InlineData(0L, long.MaxValue, -9223372036854775807L)]
    public void Soustraction_renvoie_la_difference_exacte(long left, long right, long expected)
    {
        var result = Money.FromCents(left) - Money.FromCents(right);

        Assert.Equal(Money.FromCents(expected), result);
    }

    [Theory]
    [InlineData(long.MaxValue, 1L)]
    [InlineData(1L, long.MaxValue)]
    [InlineData(long.MinValue, -1L)]
    [InlineData(-1L, long.MinValue)]
    [InlineData(long.MaxValue, long.MaxValue)]
    [InlineData(long.MinValue, long.MinValue)]
    public void Addition_qui_depasse_la_capacite_leve_OverflowException(long left, long right)
    {
        var a = Money.FromCents(left);
        var b = Money.FromCents(right);

        Assert.Throws<OverflowException>(() => { _ = a + b; });
    }

    [Theory]
    [InlineData(long.MaxValue, -1L)]
    [InlineData(long.MinValue, 1L)]
    [InlineData(0L, long.MinValue)]
    [InlineData(1L, long.MinValue)]
    [InlineData(-2L, long.MaxValue)]
    public void Soustraction_qui_depasse_la_capacite_leve_OverflowException(long left, long right)
    {
        var a = Money.FromCents(left);
        var b = Money.FromCents(right);

        Assert.Throws<OverflowException>(() => { _ = a - b; });
    }

    [Theory]
    [InlineData(1250L, -1250L)]
    [InlineData(-1250L, 1250L)]
    [InlineData(0L, 0L)]
    [InlineData(long.MaxValue, -9223372036854775807L)]
    [InlineData(-9223372036854775807L, long.MaxValue)]
    public void Negation_renvoie_l_oppose_exact(long cents, long expected)
    {
        var money = Money.FromCents(cents);

        Assert.Equal(Money.FromCents(expected), -money);
        Assert.Equal(Money.FromCents(expected), money.Negate());
    }

    [Fact]
    public void L_operateur_unaire_moins_sur_le_plus_petit_montant_leve_OverflowException()
    {
        var money = Money.FromCents(long.MinValue);

        Assert.Throws<OverflowException>(() => { _ = -money; });
    }

    [Fact]
    public void Negate_sur_le_plus_petit_montant_leve_OverflowException()
    {
        var money = Money.FromCents(long.MinValue);

        Assert.Throws<OverflowException>(() => money.Negate());
    }

    [Fact]
    public void Le_controle_du_depassement_ne_depend_pas_du_contexte_de_l_appelant()
    {
        var max = Money.FromCents(long.MaxValue);
        var min = Money.FromCents(long.MinValue);
        var one = Money.FromCents(1);

        Assert.Throws<OverflowException>(() => unchecked(max + one));
        Assert.Throws<OverflowException>(() => unchecked(min - one));
        Assert.Throws<OverflowException>(() => unchecked(-min));
    }

    [Fact]
    public void Un_depassement_ne_modifie_pas_les_operandes()
    {
        var max = Money.FromCents(long.MaxValue);
        var one = Money.FromCents(1);

        Assert.Throws<OverflowException>(() => { _ = max + one; });

        Assert.Equal(long.MaxValue, max.Cents);
        Assert.Equal(1L, one.Cents);
    }

    [Fact]
    public void La_somme_de_soldes_inclut_les_soldes_negatifs()
    {
        var total = Money.FromCents(100000) + Money.FromCents(-25000) + Money.FromCents(5000);
        var negativeTotal = Money.FromCents(2000) + Money.FromCents(-5000);

        Assert.Equal(Money.FromCents(80000), total);
        Assert.Equal(Money.FromCents(-3000), negativeTotal);
    }

    [Fact]
    public void Un_virement_de_200_euros_conserve_la_somme_des_soldes()
    {
        var source = Money.FromCents(50000);
        var destination = Money.FromCents(10000);
        var transfer = Money.FromCents(20000);

        var newSource = source - transfer;
        var newDestination = destination + transfer;

        Assert.Equal(Money.FromCents(30000), newSource);
        Assert.Equal(Money.FromCents(30000), newDestination);
        Assert.Equal(Money.FromCents(60000), source + destination);
        Assert.Equal(Money.FromCents(60000), newSource + newDestination);
    }

    [Fact]
    public void Deux_montants_de_meme_valeur_sont_egaux()
    {
        var a = Money.FromCents(1250);
        var b = Money.FromCents(1250);

        Assert.True(a == b);
        Assert.False(a != b);
        Assert.True(a.Equals(b));
        Assert.True(a.Equals((object)b));
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
    }

    [Fact]
    public void Deux_montants_de_valeurs_differentes_ne_sont_pas_egaux()
    {
        var a = Money.FromCents(1250);
        var b = Money.FromCents(1251);

        Assert.False(a == b);
        Assert.True(a != b);
        Assert.False(a.Equals(b));
    }

    [Fact]
    public void Equals_avec_un_autre_type_ou_null_renvoie_faux()
    {
        var money = Money.FromCents(1250);

        Assert.False(money.Equals(null));
        Assert.False(money.Equals("1250"));
        Assert.False(money.Equals(1250L));
    }

    [Fact]
    public void Le_hachage_de_la_valeur_par_defaut_est_celui_de_Zero()
    {
        Assert.Equal(Money.Zero.GetHashCode(), default(Money).GetHashCode());
    }

    [Fact]
    public void Les_montants_se_trient_dans_l_ordre_croissant()
    {
        var amounts = new List<Money>
        {
            Money.FromCents(500),
            Money.FromCents(long.MaxValue),
            Money.FromCents(0),
            Money.FromCents(long.MinValue),
            Money.FromCents(-100),
        };

        amounts.Sort();

        Assert.Equal(
            new[]
            {
                Money.FromCents(long.MinValue),
                Money.FromCents(-100),
                Money.FromCents(0),
                Money.FromCents(500),
                Money.FromCents(long.MaxValue),
            },
            amounts);
    }

    [Fact]
    public void CompareTo_entre_les_bornes_ne_depasse_pas_la_capacite()
    {
        var min = Money.FromCents(long.MinValue);
        var max = Money.FromCents(long.MaxValue);

        Assert.True(min.CompareTo(max) < 0);
        Assert.True(max.CompareTo(min) > 0);
        Assert.Equal(0, max.CompareTo(max));
    }

    [Fact]
    public void Les_operateurs_de_comparaison_suivent_l_ordre_des_montants()
    {
        var small = Money.FromCents(-100);
        var large = Money.FromCents(500);

        Assert.True(small < large);
        Assert.True(small <= large);
        Assert.True(large > small);
        Assert.True(large >= small);
        Assert.True(small <= Money.FromCents(-100));
        Assert.True(small >= Money.FromCents(-100));
        Assert.False(small > large);
        Assert.False(large < small);
    }

    [Fact]
    public void Money_n_expose_aucun_constructeur_public()
    {
        var constructors = typeof(Money).GetConstructors(BindingFlags.Instance | BindingFlags.Public);

        Assert.Empty(constructors);
    }

    [Fact]
    public void Tous_les_champs_de_Money_sont_en_lecture_seule()
    {
        var fields = typeof(Money).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        Assert.NotEmpty(fields);
        Assert.All(fields, field => Assert.True(field.IsInitOnly, field.Name));
    }

    [Fact]
    public void Money_ne_redefinit_pas_ToString()
    {
        var toString = typeof(Money).GetMethod(nameof(ToString), Type.EmptyTypes);

        Assert.NotNull(toString);
        Assert.Equal(typeof(ValueType), toString.DeclaringType);
    }

    private sealed class Holder
    {
        public Money Value { get; set; }
    }
}
