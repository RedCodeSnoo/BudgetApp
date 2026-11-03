using BudgetApp.Core.Accounts;

namespace BudgetApp.Tests;

// Protège la règle de suppression d'un type de compte (§7.3, version 2.7) : un type utilisé par un compte, actif OU archivé,
// ne peut pas être supprimé ; l'application présente alors les comptes concernés.
public class AccountTypeUsageTests
{
    [Fact]
    public void Un_type_sans_compte_peut_etre_supprime()
    {
        var accounts = new[] { AccountTestData.Account(1, "A", typeId: 2) };

        Assert.True(AccountTypeUsage.CanDelete(1, accounts));
        Assert.Empty(AccountTypeUsage.GetBlockingAccounts(1, accounts));
    }

    [Fact]
    public void Un_type_sans_aucun_compte_existant_peut_etre_supprime()
    {
        Assert.True(AccountTypeUsage.CanDelete(1, Array.Empty<Account>()));
    }

    [Fact]
    public void Un_type_utilise_par_un_compte_actif_ne_peut_pas_etre_supprime()
    {
        var accounts = new[] { AccountTestData.Account(1, "A", typeId: 1), AccountTestData.Account(2, "B", typeId: 2) };

        var blocking = AccountTypeUsage.GetBlockingAccounts(1, accounts);

        Assert.False(AccountTypeUsage.CanDelete(1, accounts));
        Assert.Equal(new long[] { 1 }, blocking.Select(a => a.Id).ToArray());
    }

    [Fact]
    public void Un_type_utilise_seulement_par_un_compte_archive_ne_peut_pas_etre_supprime()
    {
        var accounts = new[] { AccountTestData.Account(1, "A", typeId: 1, state: AccountState.Archived) };

        Assert.False(AccountTypeUsage.CanDelete(1, accounts));
        Assert.Single(AccountTypeUsage.GetBlockingAccounts(1, accounts));
    }

    [Fact]
    public void Tous_les_comptes_concernes_sont_presentes_actifs_et_archives()
    {
        var accounts = new[]
        {
            AccountTestData.Account(1, "Actif", typeId: 5),
            AccountTestData.Account(2, "Archivé", typeId: 5, state: AccountState.Archived),
            AccountTestData.Account(3, "Autre", typeId: 6),
        };

        var blocking = AccountTypeUsage.GetBlockingAccounts(5, accounts);

        Assert.Equal(new long[] { 1, 2 }, blocking.Select(a => a.Id).ToArray());
    }

    [Fact]
    public void Un_type_redevient_supprimable_quand_plus_aucun_compte_ne_l_utilise()
    {
        var before = new[] { AccountTestData.Account(1, "A", typeId: 1) };
        var afterChangingType = new[] { AccountTestData.Account(1, "A", typeId: 2) };

        Assert.False(AccountTypeUsage.CanDelete(1, before));
        Assert.True(AccountTypeUsage.CanDelete(1, afterChangingType));
    }

    [Fact]
    public void Une_liste_de_comptes_absente_est_refusee()
    {
        Assert.Throws<ArgumentNullException>(() => AccountTypeUsage.CanDelete(1, null!));
        Assert.Throws<ArgumentNullException>(() => AccountTypeUsage.GetBlockingAccounts(1, null!));
    }
}
