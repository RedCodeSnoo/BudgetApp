using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Accounts;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Protège les comptes enregistrés (§7 à §7.4, versions 2.6 et 2.7) : création (avec ou sans nouveau type, dans une transaction),
// unicité des noms (archivés compris, accents significatifs), modification, solde initial verrouillé pour un compte archivé,
// archivage, réactivation, suppression, ordre d'affichage. Base temporaire migrée uniquement.
public class AccountRepositoryAccountsTests
{
    private static readonly DateOnly CreatedOn = AccountsDatabase.CreatedOn;

    // ---- Création

    [Fact]
    public void CreateAccount_enregistre_un_compte_actif_avec_toutes_ses_valeurs()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType("Courant");
        var input = AccountsDatabase.Input("  Compte courant ", balanceCents: -12_345, color: "teal", icon: "bank", limitCents: 50_000);

        var result = db.Repository.CreateAccount(input, type.Id, CreatedOn);

        Assert.True(result.IsSaved);
        var account = result.Account!;
        Assert.True(account.Id > 0);
        Assert.Equal("Compte courant", account.Name);
        Assert.Equal(type.Id, account.TypeId);
        Assert.Equal(-12_345, account.InitialBalance.Cents);
        Assert.Equal(CreatedOn, account.CreatedOn);
        Assert.Equal(AccountState.Active, account.State);
        Assert.Equal("teal", account.ColorKey);
        Assert.Equal("bank", account.IconKey);
        Assert.Equal(50_000, account.OverdraftLimit!.Value.Cents);
        Assert.Equal(account, db.Repository.GetAccount(account.Id));
    }

    [Fact]
    public void CreateAccount_enregistre_les_valeurs_facultatives_absentes()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();

        var account = db.Repository.CreateAccount(AccountsDatabase.Input("Sans option"), type.Id, CreatedOn).Account!;
        var reread = db.Repository.GetAccount(account.Id)!;

        Assert.Null(reread.IconKey);
        Assert.Null(reread.OverdraftLimit);
    }

    [Fact]
    public void Une_limite_a_zero_est_conservee_et_differente_de_l_absence_de_limite()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();

        var zero = db.Repository.CreateAccount(AccountsDatabase.Input("Zero", limitCents: 0), type.Id, CreatedOn).Account!;
        var none = db.Repository.CreateAccount(AccountsDatabase.Input("Aucune", limitCents: null), type.Id, CreatedOn).Account!;

        Assert.Equal(Money.Zero, db.Repository.GetAccount(zero.Id)!.OverdraftLimit);
        Assert.Null(db.Repository.GetAccount(none.Id)!.OverdraftLimit);
    }

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(-1L)]
    [InlineData(0L)]
    [InlineData(long.MaxValue)]
    public void Le_solde_initial_fait_l_aller_retour_exact_par_le_depot(long cents)
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();

        var created = db.Repository.CreateAccount(AccountsDatabase.Input("A", balanceCents: cents), type.Id, CreatedOn).Account!;

        Assert.Equal(cents, db.Repository.GetAccount(created.Id)!.InitialBalance.Cents);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(2024, 2, 29)]
    [InlineData(9999, 12, 31)]
    public void La_date_de_creation_fait_l_aller_retour_exact(int year, int month, int day)
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var date = new DateOnly(year, month, day);

        var created = db.Repository.CreateAccount(AccountsDatabase.Input("A"), type.Id, date).Account!;

        Assert.Equal(date, db.Repository.GetAccount(created.Id)!.CreatedOn);
    }

    [Fact]
    public void CreateAccount_refuse_une_saisie_invalide_sans_rien_ecrire()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();

        var result = db.Repository.CreateAccount(AccountsDatabase.Input(" ", color: "mauve", limitCents: -1), type.Id, CreatedOn);

        Assert.Equal(AccountSaveStatus.Invalid, result.Status);
        Assert.Equal(
            new[] { AccountError.NameEmpty, AccountError.ColorInvalid, AccountError.OverdraftLimitNegative },
            result.Errors);
        Assert.Null(result.Account);
        Assert.Empty(db.Repository.GetAccounts());
    }

    [Fact]
    public void CreateAccount_refuse_un_type_inexistant()
    {
        using var db = new AccountsDatabase();

        var result = db.Repository.CreateAccount(AccountsDatabase.Input("A"), 42, CreatedOn);

        Assert.Equal(AccountSaveStatus.TypeNotFound, result.Status);
        Assert.Empty(db.Repository.GetAccounts());
    }

    [Theory]
    [InlineData("Livret A", "livret a")]
    [InlineData("Livret A", "  LIVRET A  ")]
    [InlineData("Épargne", "Épargne")]
    [InlineData("Épargne", "éPARGNE")]
    public void CreateAccount_refuse_un_nom_deja_pris_sans_tenir_compte_de_la_casse(string first, string second)
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        db.NewAccount(first, type.Id);

        var result = db.Repository.CreateAccount(AccountsDatabase.Input(second), type.Id, CreatedOn);

        Assert.Equal(AccountSaveStatus.DuplicateName, result.Status);
        Assert.Single(db.Repository.GetAccounts());
    }

    [Fact]
    public void Les_accents_sont_significatifs_Epargne_et_Epargne_accentue_sont_deux_comptes()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();

        db.NewAccount("Epargne", type.Id);
        db.NewAccount("Épargne", type.Id);

        Assert.Equal(2, db.Repository.GetAccounts().Count);
    }

    [Fact]
    public void Un_compte_archive_garde_son_nom_reserve()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("Ancien", type.Id);
        db.Repository.Archive(account.Id);

        var result = db.Repository.CreateAccount(AccountsDatabase.Input("ANCIEN"), type.Id, CreatedOn);

        Assert.Equal(AccountSaveStatus.DuplicateName, result.Status);
    }

    // ---- Création avec un nouveau type (transaction)

    [Fact]
    public void CreateAccountWithNewType_enregistre_le_type_et_le_compte_ensemble()
    {
        using var db = new AccountsDatabase();

        var result = db.Repository.CreateAccountWithNewType(AccountsDatabase.Input("Mon compte"), "  Nouveau type ", CreatedOn);

        Assert.True(result.IsSaved);
        var type = Assert.Single(db.Repository.GetTypes());
        Assert.Equal("Nouveau type", type.Name);
        Assert.Equal(type.Id, result.Account!.TypeId);
        Assert.Equal(result.Account, db.Repository.GetAccount(result.Account.Id));
    }

    [Fact]
    public void CreateAccountWithNewType_ne_cree_aucun_type_si_la_saisie_du_compte_est_invalide()
    {
        using var db = new AccountsDatabase();

        var result = db.Repository.CreateAccountWithNewType(AccountsDatabase.Input(" "), "Nouveau", CreatedOn);

        Assert.Equal(AccountSaveStatus.Invalid, result.Status);
        Assert.Empty(db.Repository.GetTypes());
        Assert.Empty(db.Repository.GetAccounts());
    }

    [Fact]
    public void CreateAccountWithNewType_refuse_un_nom_de_type_invalide_sans_creer_le_compte()
    {
        using var db = new AccountsDatabase();

        var result = db.Repository.CreateAccountWithNewType(AccountsDatabase.Input("Mon compte"), "Type\tinvalide", CreatedOn);

        Assert.Equal(AccountSaveStatus.NewTypeInvalid, result.Status);
        Assert.Equal(NameError.ControlCharacter, result.NewTypeNameError);
        Assert.Empty(db.Repository.GetTypes());
        Assert.Empty(db.Repository.GetAccounts());
    }

    [Fact]
    public void CreateAccountWithNewType_ne_cree_pas_le_type_si_le_nom_du_compte_est_deja_pris()
    {
        using var db = new AccountsDatabase();
        var existing = db.NewType("Courant");
        db.NewAccount("Mon compte", existing.Id);

        var result = db.Repository.CreateAccountWithNewType(AccountsDatabase.Input("mon compte"), "Nouveau", CreatedOn);

        Assert.Equal(AccountSaveStatus.DuplicateName, result.Status);
        Assert.Equal("Courant", Assert.Single(db.Repository.GetTypes()).Name);
        Assert.Single(db.Repository.GetAccounts());
    }

    [Fact]
    public void CreateAccountWithNewType_ne_cree_pas_le_compte_si_le_nom_du_type_est_deja_pris()
    {
        using var db = new AccountsDatabase();
        db.NewType("Courant");

        var result = db.Repository.CreateAccountWithNewType(AccountsDatabase.Input("Mon compte"), "COURANT", CreatedOn);

        Assert.Equal(AccountSaveStatus.NewTypeDuplicateName, result.Status);
        Assert.Single(db.Repository.GetTypes());
        Assert.Empty(db.Repository.GetAccounts());
    }

    [Fact]
    public void Une_panne_en_cours_de_creation_annule_aussi_le_type()
    {
        using var db = new AccountsDatabase();
        using (var connection = db.Database.OpenConnection())
        {
            // Simule une panne au moment d'écrire le compte, après l'écriture du type.
            connection.Execute(
                "CREATE TRIGGER fail_insert BEFORE INSERT ON accounts WHEN NEW.name = 'Boom' BEGIN SELECT RAISE(ABORT, 'panne simulee'); END;");
        }

        Assert.Throws<SqliteException>(() =>
            db.Repository.CreateAccountWithNewType(AccountsDatabase.Input("Boom"), "Type orphelin", CreatedOn));

        Assert.Empty(db.Repository.GetTypes());
        Assert.Empty(db.Repository.GetAccounts());
    }

    // ---- Lecture et ordre d'affichage

    [Fact]
    public void GetAccounts_place_les_actifs_avant_les_archives_puis_trie_par_cle()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var names = new[] { "zèbre", "Abeille", "Épargne", "Epargne", "école", "Banque", "Éclair" };
        var accounts = names.Select(name => db.NewAccount(name, type.Id)).ToList();
        db.Repository.Archive(accounts[1].Id); // Abeille
        db.Repository.Archive(accounts[5].Id); // Banque

        var sorted = db.Repository.GetAccounts().Select(account => account.Name).ToList();

        Assert.Equal(
            new[] { "Éclair", "école", "Epargne", "Épargne", "zèbre", "Abeille", "Banque" },
            sorted);
    }

    [Fact]
    public void GetAccount_renvoie_null_pour_un_compte_absent()
    {
        using var db = new AccountsDatabase();

        Assert.Null(db.Repository.GetAccount(1));
        Assert.Empty(db.Repository.GetAccounts());
    }

    // ---- Modification

    [Fact]
    public void UpdateAccount_modifie_les_champs_et_conserve_l_etat_et_la_date_de_creation()
    {
        using var db = new AccountsDatabase();
        var courant = db.NewType("Courant");
        var livret = db.NewType("Livret");
        var account = db.NewAccount("Ancien nom", courant.Id, balanceCents: 1_000);

        var input = AccountsDatabase.Input("  Nouveau nom ", balanceCents: -2_000, color: "red", icon: "wallet", limitCents: 0);
        var result = db.Repository.UpdateAccount(account.Id, input, livret.Id);

        Assert.True(result.IsSaved);
        var reread = db.Repository.GetAccount(account.Id)!;
        Assert.Equal(result.Account, reread);
        Assert.Equal("Nouveau nom", reread.Name);
        Assert.Equal(livret.Id, reread.TypeId);
        Assert.Equal(-2_000, reread.InitialBalance.Cents);
        Assert.Equal("red", reread.ColorKey);
        Assert.Equal("wallet", reread.IconKey);
        Assert.Equal(Money.Zero, reread.OverdraftLimit);
        Assert.Equal(AccountState.Active, reread.State);
        Assert.Equal(CreatedOn, reread.CreatedOn);
    }

    [Fact]
    public void UpdateAccount_peut_retirer_l_icone_et_la_limite()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.Repository.CreateAccount(AccountsDatabase.Input("A", icon: "car", limitCents: 100), type.Id, CreatedOn).Account!;

        db.Repository.UpdateAccount(account.Id, AccountsDatabase.Input("A"), type.Id);

        var reread = db.Repository.GetAccount(account.Id)!;
        Assert.Null(reread.IconKey);
        Assert.Null(reread.OverdraftLimit);
    }

    [Fact]
    public void UpdateAccount_libere_l_ancien_nom_et_reserve_le_nouveau()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("Ancien", type.Id);

        db.Repository.UpdateAccount(account.Id, AccountsDatabase.Input("Nouveau"), type.Id);

        Assert.Equal(AccountSaveStatus.DuplicateName, db.Repository.CreateAccount(AccountsDatabase.Input("NOUVEAU"), type.Id, CreatedOn).Status);
        Assert.True(db.Repository.CreateAccount(AccountsDatabase.Input("ancien"), type.Id, CreatedOn).IsSaved);
    }

    [Fact]
    public void UpdateAccount_accepte_de_changer_seulement_la_casse_du_nom()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("livret a", type.Id);

        var result = db.Repository.UpdateAccount(account.Id, AccountsDatabase.Input("LIVRET A"), type.Id);

        Assert.True(result.IsSaved);
        Assert.Equal("LIVRET A", db.Repository.GetAccount(account.Id)!.Name);
    }

    [Fact]
    public void UpdateAccount_refuse_le_nom_d_un_autre_compte_y_compris_archive()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var first = db.NewAccount("Premier", type.Id);
        var second = db.NewAccount("Second", type.Id);
        db.Repository.Archive(second.Id);

        var result = db.Repository.UpdateAccount(first.Id, AccountsDatabase.Input("second"), type.Id);

        Assert.Equal(AccountSaveStatus.DuplicateName, result.Status);
        Assert.Equal("Premier", db.Repository.GetAccount(first.Id)!.Name);
    }

    [Fact]
    public void UpdateAccount_signale_un_compte_ou_un_type_absent_et_une_saisie_invalide()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("A", type.Id);

        Assert.Equal(AccountSaveStatus.AccountNotFound, db.Repository.UpdateAccount(999, AccountsDatabase.Input("B"), type.Id).Status);
        Assert.Equal(AccountSaveStatus.TypeNotFound, db.Repository.UpdateAccount(account.Id, AccountsDatabase.Input("B"), 999).Status);
        Assert.Equal(AccountSaveStatus.Invalid, db.Repository.UpdateAccount(account.Id, AccountsDatabase.Input(""), type.Id).Status);
        Assert.Equal("A", db.Repository.GetAccount(account.Id)!.Name);
    }

    // ---- Solde initial d'un compte archivé

    [Fact]
    public void UpdateAccount_refuse_de_changer_le_solde_initial_d_un_compte_archive()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("Archive", type.Id, balanceCents: 5_000);
        db.Repository.Archive(account.Id);

        var result = db.Repository.UpdateAccount(account.Id, AccountsDatabase.Input("Archive", balanceCents: 6_000), type.Id);

        Assert.Equal(AccountSaveStatus.InitialBalanceLocked, result.Status);
        Assert.Equal(5_000, db.Repository.GetAccount(account.Id)!.InitialBalance.Cents);
    }

    [Fact]
    public void Un_compte_archive_reste_modifiable_sauf_son_solde_initial()
    {
        using var db = new AccountsDatabase();
        var courant = db.NewType("Courant");
        var livret = db.NewType("Livret");
        var account = db.NewAccount("Archive", courant.Id, balanceCents: 5_000);
        db.Repository.Archive(account.Id);

        var input = AccountsDatabase.Input("Renomme", balanceCents: 5_000, color: "green", icon: "safe", limitCents: 700);
        var result = db.Repository.UpdateAccount(account.Id, input, livret.Id);

        Assert.True(result.IsSaved);
        var reread = db.Repository.GetAccount(account.Id)!;
        Assert.Equal("Renomme", reread.Name);
        Assert.Equal(livret.Id, reread.TypeId);
        Assert.Equal("green", reread.ColorKey);
        Assert.Equal("safe", reread.IconKey);
        Assert.Equal(700, reread.OverdraftLimit!.Value.Cents);
        Assert.Equal(AccountState.Archived, reread.State);
    }

    [Fact]
    public void Le_solde_initial_redevient_modifiable_apres_la_reactivation()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("A", type.Id, balanceCents: 100);
        db.Repository.Archive(account.Id);
        db.Repository.Reactivate(account.Id);

        var result = db.Repository.UpdateAccount(account.Id, AccountsDatabase.Input("A", balanceCents: 200), type.Id);

        Assert.True(result.IsSaved);
        Assert.Equal(200, db.Repository.GetAccount(account.Id)!.InitialBalance.Cents);
    }

    // ---- Archivage, réactivation, suppression

    [Fact]
    public void Archive_puis_Reactivate_changent_l_etat_sans_toucher_aux_donnees()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("A", type.Id, balanceCents: -300);

        Assert.Equal(AccountChange.Changed, db.Repository.Archive(account.Id));
        var archived = db.Repository.GetAccount(account.Id)!;
        Assert.Equal(AccountState.Archived, archived.State);
        Assert.Equal(account with { State = AccountState.Archived }, archived);

        Assert.Equal(AccountChange.Changed, db.Repository.Reactivate(account.Id));
        Assert.Equal(account, db.Repository.GetAccount(account.Id));
    }

    [Fact]
    public void Archive_et_Reactivate_signalent_un_etat_inchange_ou_un_compte_absent()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var account = db.NewAccount("A", type.Id);

        Assert.Equal(AccountChange.Unchanged, db.Repository.Reactivate(account.Id));
        db.Repository.Archive(account.Id);
        Assert.Equal(AccountChange.Unchanged, db.Repository.Archive(account.Id));
        Assert.Equal(AccountChange.NotFound, db.Repository.Archive(999));
        Assert.Equal(AccountChange.NotFound, db.Repository.Reactivate(999));
    }

    [Fact]
    public void La_reactivation_est_possible_quel_que_soit_le_solde()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var negative = db.NewAccount("Negatif", type.Id, balanceCents: long.MinValue);
        var positive = db.NewAccount("Positif", type.Id, balanceCents: long.MaxValue);
        db.Repository.Archive(negative.Id);
        db.Repository.Archive(positive.Id);

        Assert.Equal(AccountChange.Changed, db.Repository.Reactivate(negative.Id));
        Assert.Equal(AccountChange.Changed, db.Repository.Reactivate(positive.Id));
    }

    [Fact]
    public void DeleteAccount_supprime_un_compte_actif_ou_archive_sans_toucher_aux_autres()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var active = db.NewAccount("Actif", type.Id);
        var archived = db.NewAccount("Archive", type.Id);
        var kept = db.NewAccount("Garde", type.Id);
        db.Repository.Archive(archived.Id);

        Assert.True(db.Repository.DeleteAccount(active.Id));
        Assert.True(db.Repository.DeleteAccount(archived.Id));

        Assert.Equal(new[] { kept.Id }, db.Repository.GetAccounts().Select(a => a.Id).ToArray());
        Assert.Single(db.Repository.GetTypes());
    }

    [Fact]
    public void DeleteAccount_renvoie_false_pour_un_compte_absent()
    {
        using var db = new AccountsDatabase();

        Assert.False(db.Repository.DeleteAccount(1));
    }

    [Fact]
    public void Un_identifiant_de_compte_supprime_n_est_pas_reutilise_et_son_nom_redevient_libre()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();
        var first = db.NewAccount("Livret", type.Id);
        db.Repository.DeleteAccount(first.Id);

        var second = db.NewAccount("Livret", type.Id);

        Assert.True(second.Id > first.Id);
    }

    // ---- Accès simultanés

    [Fact]
    public async Task Des_creations_simultanees_du_meme_nom_n_en_enregistrent_qu_une()
    {
        using var db = new AccountsDatabase();
        var type = db.NewType();

        var tasks = Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => db.Repository.CreateAccount(AccountsDatabase.Input("Livret A"), type.Id, CreatedOn).Status))
            .ToArray();
        var statuses = await Task.WhenAll(tasks);

        Assert.Equal(1, statuses.Count(status => status == AccountSaveStatus.Saved));
        Assert.Equal(7, statuses.Count(status => status == AccountSaveStatus.DuplicateName));
        Assert.Single(db.Repository.GetAccounts());
    }
}
