using BudgetApp.Core.Accounts;

namespace BudgetApp.Tests;

// Protège l'ordre d'affichage (§7, versions 2.6 et 2.7) :
// comptes actifs avant archivés, puis clé de tri (sans accents ni casse, comparaison ordinale),
// puis forme sans accent avant forme accentuée, puis identifiant. Les types suivent la même clé et le même départage.
public class AccountOrderingTests
{
    private static List<string> SortedNames(params Account[] accounts) =>
        accounts.OrderBy(a => a, AccountOrdering.Instance).Select(a => a.Name).ToList();

    [Fact]
    public void Les_comptes_actifs_precedent_les_comptes_archives()
    {
        var sorted = SortedNames(
            AccountTestData.Account(1, "Abeille", state: AccountState.Archived),
            AccountTestData.Account(2, "Zèbre"),
            AccountTestData.Account(3, "Banque"));

        Assert.Equal(new[] { "Banque", "Zèbre", "Abeille" }, sorted);
    }

    [Fact]
    public void L_ordre_alphabetique_ignore_les_accents_et_la_casse()
    {
        var sorted = SortedNames(
            AccountTestData.Account(1, "zèbre"),
            AccountTestData.Account(2, "Abeille"),
            AccountTestData.Account(3, "école"),
            AccountTestData.Account(4, "Éclair"),
            AccountTestData.Account(5, "Banque"));

        Assert.Equal(new[] { "Abeille", "Banque", "Éclair", "école", "zèbre" }, sorted);
    }

    [Fact]
    public void L_ordre_alphabetique_s_applique_dans_chacun_des_deux_groupes()
    {
        var sorted = SortedNames(
            AccountTestData.Account(1, "Y", state: AccountState.Archived),
            AccountTestData.Account(2, "B"),
            AccountTestData.Account(3, "A", state: AccountState.Archived),
            AccountTestData.Account(4, "C"));

        Assert.Equal(new[] { "B", "C", "A", "Y" }, sorted);
    }

    [Fact]
    public void La_forme_sans_accent_precede_la_forme_accentuee()
    {
        var sorted = SortedNames(
            AccountTestData.Account(1, "Épargne"),
            AccountTestData.Account(2, "Epargne"));

        Assert.Equal(new[] { "Epargne", "Épargne" }, sorted);
    }

    [Fact]
    public void La_forme_sans_accent_precede_la_forme_accentuee_meme_avec_un_identifiant_plus_grand()
    {
        var sorted = SortedNames(
            AccountTestData.Account(1, "Épargne"),
            AccountTestData.Account(99, "Epargne"));

        Assert.Equal(new[] { "Epargne", "Épargne" }, sorted);
    }

    [Fact]
    public void L_identifiant_departage_deux_noms_indiscernables_au_tri()
    {
        var accounts = new[]
        {
            AccountTestData.Account(7, "Livret"),
            AccountTestData.Account(3, "livret"),
            AccountTestData.Account(5, "LIVRET"),
        };

        var ids = accounts.OrderBy(a => a, AccountOrdering.Instance).Select(a => a.Id).ToList();

        Assert.Equal(new long[] { 3, 5, 7 }, ids);
    }

    [Fact]
    public void Un_compte_archive_homonyme_suit_le_compte_actif()
    {
        var accounts = new[]
        {
            AccountTestData.Account(1, "Épargne", state: AccountState.Archived),
            AccountTestData.Account(2, "Épargne"),
        };

        var ids = accounts.OrderBy(a => a, AccountOrdering.Instance).Select(a => a.Id).ToList();

        Assert.Equal(new long[] { 2, 1 }, ids);
    }

    [Fact]
    public void L_ordre_obtenu_ne_depend_pas_de_l_ordre_de_depart()
    {
        var accounts = new[]
        {
            AccountTestData.Account(1, "Épargne"),
            AccountTestData.Account(2, "Epargne"),
            AccountTestData.Account(3, "Banque", state: AccountState.Archived),
            AccountTestData.Account(4, "Courant"),
            AccountTestData.Account(5, "courant"),
            AccountTestData.Account(6, "Abeille", state: AccountState.Archived),
        };

        var expected = accounts.OrderBy(a => a, AccountOrdering.Instance).Select(a => a.Id).ToList();

        // Quelques permutations, dont l'ordre inverse.
        Assert.Equal(expected, accounts.Reverse().OrderBy(a => a, AccountOrdering.Instance).Select(a => a.Id).ToList());
        Assert.Equal(expected, accounts.OrderBy(a => a.Id % 3).ThenBy(a => a.Id).OrderBy(a => a, AccountOrdering.Instance).Select(a => a.Id).ToList());
        Assert.Equal(new long[] { 4, 5, 2, 1, 6, 3 }, expected);
    }

    [Fact]
    public void La_comparaison_est_antisymetrique_et_coherente()
    {
        var a = AccountTestData.Account(1, "Epargne");
        var b = AccountTestData.Account(2, "Épargne");

        Assert.True(AccountOrdering.Instance.Compare(a, b) < 0);
        Assert.True(AccountOrdering.Instance.Compare(b, a) > 0);
        Assert.Equal(0, AccountOrdering.Instance.Compare(a, a));
        Assert.Equal(0, AccountOrdering.Instance.Compare(a, a with { }));
    }

    [Fact]
    public void Les_valeurs_absentes_sont_placees_en_premier()
    {
        var account = AccountTestData.Account(1, "A");

        Assert.True(AccountOrdering.Instance.Compare(null, account) < 0);
        Assert.True(AccountOrdering.Instance.Compare(account, null) > 0);
        Assert.Equal(0, AccountOrdering.Instance.Compare(null, null));
    }

    // ---- Types de comptes

    [Fact]
    public void Les_types_suivent_la_meme_cle_de_tri()
    {
        var types = new[]
        {
            new AccountType(1, "zèbre"),
            new AccountType(2, "Abeille"),
            new AccountType(3, "Éclair"),
            new AccountType(4, "école"),
        };

        var sorted = types.OrderBy(t => t, AccountTypeOrdering.Instance).Select(t => t.Name).ToList();

        Assert.Equal(new[] { "Abeille", "Éclair", "école", "zèbre" }, sorted);
    }

    [Fact]
    public void Les_types_ont_le_meme_departage_que_les_comptes()
    {
        var types = new[]
        {
            new AccountType(10, "Épargne"),
            new AccountType(11, "Epargne"),
            new AccountType(2, "épargne"),
        };

        var ids = types.OrderBy(t => t, AccountTypeOrdering.Instance).Select(t => t.Id).ToList();

        // « Epargne » (sans accent) d'abord ; puis les deux formes accentuées indiscernables au tri, départagées par l'identifiant.
        Assert.Equal(new long[] { 11, 2, 10 }, ids);
    }

    [Fact]
    public void Les_types_absents_sont_places_en_premier()
    {
        var type = new AccountType(1, "A");

        Assert.True(AccountTypeOrdering.Instance.Compare(null, type) < 0);
        Assert.True(AccountTypeOrdering.Instance.Compare(type, null) > 0);
        Assert.Equal(0, AccountTypeOrdering.Instance.Compare(null, null));
    }
}
