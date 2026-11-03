using BudgetApp.Core.Accounts;
using BudgetApp.Infrastructure.Accounts;

namespace BudgetApp.Tests;

// Protège les types de comptes enregistrés (§7.3, versions 2.6 et 2.7) : création, renommage répercuté, suppression refusée
// tant qu'un compte, actif ou archivé, l'utilise, noms soumis aux règles communes. Base temporaire migrée uniquement.
public class AccountRepositoryTypesTests
{
    [Fact]
    public void La_bibliotheque_est_vide_au_depart()
    {
        using var db = new AccountsDatabase();

        Assert.Empty(db.Repository.GetTypes());
    }

    [Fact]
    public void CreateType_enregistre_le_type_avec_un_nom_normalise()
    {
        using var db = new AccountsDatabase();

        var result = db.Repository.CreateType("  Épargne  ");

        Assert.True(result.IsSaved);
        Assert.Equal("Épargne", result.Type!.Name);
        Assert.True(result.Type.Id > 0);
        Assert.Equal(result.Type, Assert.Single(db.Repository.GetTypes()));
    }

    [Theory]
    [InlineData(null, NameError.Empty)]
    [InlineData("", NameError.Empty)]
    [InlineData("   ", NameError.Empty)]
    [InlineData("Livret\tA", NameError.ControlCharacter)]
    [InlineData("Livret\nA", NameError.ControlCharacter)]
    public void CreateType_refuse_un_nom_invalide_sans_rien_ecrire(string? name, NameError expected)
    {
        using var db = new AccountsDatabase();

        var result = db.Repository.CreateType(name);

        Assert.Equal(TypeSaveStatus.InvalidName, result.Status);
        Assert.Equal(expected, result.NameError);
        Assert.Null(result.Type);
        Assert.Empty(db.Repository.GetTypes());
    }

    [Fact]
    public void CreateType_refuse_un_nom_de_51_caracteres_et_accepte_50()
    {
        using var db = new AccountsDatabase();

        Assert.Equal(NameError.TooLong, db.Repository.CreateType(new string('a', 51)).NameError);
        Assert.True(db.Repository.CreateType(new string('a', 50)).IsSaved);
    }

    [Theory]
    [InlineData("Livret A", "livret a")]
    [InlineData("Livret A", "LIVRET A")]
    [InlineData("Livret A", "  Livret A  ")]
    [InlineData("Épargne", "ÉPARGNE")]
    public void CreateType_refuse_un_nom_deja_pris_sans_tenir_compte_de_la_casse(string first, string second)
    {
        using var db = new AccountsDatabase();
        Assert.True(db.Repository.CreateType(first).IsSaved);

        var result = db.Repository.CreateType(second);

        Assert.Equal(TypeSaveStatus.DuplicateName, result.Status);
        Assert.Single(db.Repository.GetTypes());
    }

    [Fact]
    public void Les_accents_sont_significatifs_Epargne_et_Epargne_accentue_sont_deux_types()
    {
        using var db = new AccountsDatabase();

        Assert.True(db.Repository.CreateType("Epargne").IsSaved);
        Assert.True(db.Repository.CreateType("Épargne").IsSaved);
        Assert.Equal(2, db.Repository.GetTypes().Count);
    }

    [Fact]
    public void GetTypes_trie_par_cle_sans_accents_ni_casse_puis_depart_sans_accent_d_abord()
    {
        using var db = new AccountsDatabase();
        foreach (var name in new[] { "zèbre", "Abeille", "Épargne", "Epargne", "école", "Éclair" })
            db.NewType(name);

        var names = db.Repository.GetTypes().Select(type => type.Name).ToList();

        Assert.Equal(new[] { "Abeille", "Éclair", "école", "Epargne", "Épargne", "zèbre" }, names);
    }

    // ---- Renommage

    [Fact]
    public void RenameType_change_le_nom_et_les_comptes_gardent_leur_type()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("Courant");
        var account = db.NewAccount("Compte 1", type.Id);

        var result = db.Repository.RenameType(type.Id, "  Compte courant ");

        Assert.True(result.IsSaved);
        Assert.Equal("Compte courant", result.Type!.Name);
        Assert.Equal("Compte courant", Assert.Single(db.Repository.GetTypes()).Name);
        Assert.Equal(type.Id, db.Repository.GetAccount(account.Id)!.TypeId);
    }

    [Fact]
    public void RenameType_libere_l_ancien_nom_et_reserve_le_nouveau()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("Courant");

        db.Repository.RenameType(type.Id, "Compte courant");

        Assert.Equal(TypeSaveStatus.DuplicateName, db.Repository.CreateType("COMPTE COURANT").Status);
        Assert.True(db.Repository.CreateType("courant").IsSaved);
    }

    [Fact]
    public void RenameType_accepte_de_changer_seulement_la_casse_du_meme_type()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("epargne");

        var result = db.Repository.RenameType(type.Id, "Epargne");
        var upper = db.Repository.RenameType(type.Id, "EPARGNE");

        Assert.True(result.IsSaved);
        Assert.True(upper.IsSaved);
        Assert.Equal("EPARGNE", Assert.Single(db.Repository.GetTypes()).Name);
    }

    [Fact]
    public void RenameType_refuse_le_nom_d_un_autre_type()
    {
        using var db = new AccountsDatabase();
        var first = db.NewType("Courant");
        db.NewType("Livret A");

        var result = db.Repository.RenameType(first.Id, "LIVRET a");

        Assert.Equal(TypeSaveStatus.DuplicateName, result.Status);
        Assert.Contains(db.Repository.GetTypes(), type => type.Name == "Courant");
    }

    [Fact]
    public void RenameType_refuse_un_nom_invalide_ou_un_type_absent()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("Courant");

        Assert.Equal(TypeSaveStatus.InvalidName, db.Repository.RenameType(type.Id, " ").Status);
        Assert.Equal(TypeSaveStatus.NotFound, db.Repository.RenameType(9999, "Autre").Status);
        Assert.Equal("Courant", Assert.Single(db.Repository.GetTypes()).Name);
    }

    // ---- Suppression

    [Fact]
    public void DeleteType_supprime_un_type_inutilise()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("Courant");

        var result = db.Repository.DeleteType(type.Id);

        Assert.True(result.IsDeleted);
        Assert.Empty(db.Repository.GetTypes());
    }

    [Fact]
    public void DeleteType_signale_un_type_absent()
    {
        using var db = new AccountsDatabase();

        Assert.Equal(TypeDeleteStatus.NotFound, db.Repository.DeleteType(1).Status);
    }

    [Fact]
    public void DeleteType_refuse_un_type_utilise_et_presente_les_comptes_concernes()
    {
        using var db = new AccountsDatabase();
        var used = db.NewType("Courant");
        var other = db.NewType("Livret");
        var first = db.NewAccount("Zeta", used.Id);
        var second = db.NewAccount("Alpha", used.Id);
        db.NewAccount("Autre", other.Id);

        var result = db.Repository.DeleteType(used.Id);

        Assert.Equal(TypeDeleteStatus.InUse, result.Status);
        Assert.Equal(new[] { second.Id, first.Id }, result.BlockingAccounts.Select(a => a.Id).ToArray());
        Assert.Equal(2, db.Repository.GetTypes().Count);
    }

    [Fact]
    public void DeleteType_refuse_un_type_utilise_seulement_par_un_compte_archive()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("Courant");
        var account = db.NewAccount("Ancien", type.Id);
        db.Repository.Archive(account.Id);

        var result = db.Repository.DeleteType(type.Id);

        Assert.Equal(TypeDeleteStatus.InUse, result.Status);
        var blocking = Assert.Single(result.BlockingAccounts);
        Assert.Equal(AccountState.Archived, blocking.State);
        Assert.Single(db.Repository.GetTypes());
    }

    [Fact]
    public void Un_type_redevient_supprimable_apres_suppression_du_compte_ou_changement_de_type()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("Courant");
        var other = db.NewType("Livret");
        var deleted = db.NewAccount("A supprimer", type.Id);
        var moved = db.NewAccount("A deplacer", type.Id);

        Assert.Equal(TypeDeleteStatus.InUse, db.Repository.DeleteType(type.Id).Status);

        db.Repository.DeleteAccount(deleted.Id);
        Assert.Equal(TypeDeleteStatus.InUse, db.Repository.DeleteType(type.Id).Status);

        var update = db.Repository.UpdateAccount(moved.Id, AccountsDatabase.Input("A deplacer"), other.Id);
        Assert.True(update.IsSaved);

        Assert.True(db.Repository.DeleteType(type.Id).IsDeleted);
    }

    [Fact]
    public void Un_identifiant_de_type_supprime_n_est_pas_reutilise()
    {
        using var db = new AccountsDatabase();
        var first = db.NewType("A");
        db.Repository.DeleteType(first.Id);

        var second = db.NewType("B");

        Assert.True(second.Id > first.Id);
    }
}
