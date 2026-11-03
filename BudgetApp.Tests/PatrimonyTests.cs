using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;

namespace BudgetApp.Tests;

// Protège le patrimoine total (§7, version 2.6) : somme des soldes des comptes ACTIFS uniquement, négatifs compris,
// archivés exclus, dépassement de capacité signalé par une erreur explicite (point 22).
public class PatrimonyTests
{
    private static (AccountState, Money) Active(long cents) => (AccountState.Active, Money.FromCents(cents));

    private static (AccountState, Money) Archived(long cents) => (AccountState.Archived, Money.FromCents(cents));

    [Fact]
    public void Sans_compte_le_patrimoine_est_nul()
    {
        Assert.Equal(Money.Zero, Patrimony.Total(Array.Empty<(AccountState, Money)>()));
    }

    [Fact]
    public void Le_patrimoine_est_la_somme_des_soldes_des_comptes_actifs()
    {
        var total = Patrimony.Total(new[] { Active(100_000), Active(25_050), Active(1) });

        Assert.Equal(125_051, total.Cents);
    }

    [Fact]
    public void Les_soldes_negatifs_sont_comptes()
    {
        var total = Patrimony.Total(new[] { Active(100_000), Active(-30_000), Active(-1) });

        Assert.Equal(69_999, total.Cents);
    }

    [Fact]
    public void Un_patrimoine_peut_etre_negatif()
    {
        Assert.Equal(-5_000, Patrimony.Total(new[] { Active(-5_000) }).Cents);
        Assert.Equal(-1, Patrimony.Total(new[] { Active(10), Active(-11) }).Cents);
    }

    [Fact]
    public void Les_comptes_archives_sont_exclus()
    {
        var total = Patrimony.Total(new[] { Active(100_000), Archived(999_999), Archived(-50_000) });

        Assert.Equal(100_000, total.Cents);
    }

    [Fact]
    public void Avec_seulement_des_comptes_archives_le_patrimoine_est_nul()
    {
        Assert.Equal(Money.Zero, Patrimony.Total(new[] { Archived(12_345), Archived(-6_789) }));
    }

    [Fact]
    public void Archiver_un_compte_retire_son_solde_du_patrimoine_et_le_reactiver_l_y_remet()
    {
        var before = Patrimony.Total(new[] { Active(100_000), Active(40_000) });
        var afterArchiving = Patrimony.Total(new[] { Active(100_000), Archived(40_000) });
        var afterReactivation = Patrimony.Total(new[] { Active(100_000), Active(40_000) });

        Assert.Equal(140_000, before.Cents);
        Assert.Equal(100_000, afterArchiving.Cents);
        Assert.Equal(before, afterReactivation);
    }

    [Fact]
    public void Le_resultat_ne_depend_pas_de_l_ordre_meme_si_une_somme_intermediaire_deborde()
    {
        // long.MaxValue + 1 dépasserait la capacité en cours de route, mais le total final (long.MaxValue) est représentable.
        var total = Patrimony.Total(new[] { Active(long.MaxValue), Active(1), Active(-1) });
        var reversed = Patrimony.Total(new[] { Active(-1), Active(1), Active(long.MaxValue) });

        Assert.Equal(long.MaxValue, total.Cents);
        Assert.Equal(total, reversed);
    }

    [Fact]
    public void Les_valeurs_extremes_sont_acceptees_quand_le_total_est_representable()
    {
        Assert.Equal(long.MinValue, Patrimony.Total(new[] { Active(long.MinValue), Active(0) }).Cents);
        Assert.Equal(-1, Patrimony.Total(new[] { Active(long.MinValue), Active(long.MaxValue) }).Cents);
    }

    [Fact]
    public void Un_total_trop_grand_est_signale_par_une_erreur_explicite()
    {
        Assert.Throws<OverflowException>(() => Patrimony.Total(new[] { Active(long.MaxValue), Active(1) }));
        Assert.Throws<OverflowException>(() => Patrimony.Total(new[] { Active(long.MaxValue), Active(long.MaxValue) }));
    }

    [Fact]
    public void Un_total_trop_petit_est_signale_par_une_erreur_explicite()
    {
        Assert.Throws<OverflowException>(() => Patrimony.Total(new[] { Active(long.MinValue), Active(-1) }));
    }

    [Fact]
    public void Les_soldes_des_comptes_archives_ne_peuvent_pas_provoquer_de_depassement()
    {
        var total = Patrimony.Total(new[] { Active(5), Archived(long.MaxValue), Archived(long.MaxValue) });

        Assert.Equal(5, total.Cents);
    }

    [Fact]
    public void Une_liste_absente_est_refusee()
    {
        Assert.Throws<ArgumentNullException>(() => Patrimony.Total(null!));
    }
}
