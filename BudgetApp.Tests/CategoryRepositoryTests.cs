using BudgetApp.Core.Categories;
using BudgetApp.Infrastructure.Categories;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Protège le dépôt des catégories sur une base temporaire migrée avec le catalogue de production : création, unicité du nom
// dans un même type, modification, désactivation, réactivation, suppression, ordre, accès simultanés et atomicité.
// La vérification « aucune opération n'utilise la catégorie » (type non modifiable) viendra avec les opérations, en phase 7.
public class CategoryRepositoryTests
{
    // ---- Création

    [Fact]
    public void Une_creation_minimale_est_enregistree_active_sans_couleur_ni_icone()
    {
        using var db = new CategoriesDatabase();

        var result = db.Repository.CreateCategory(CategoriesDatabase.Input("  Courses  "));

        Assert.True(result.IsSaved);
        Assert.Equal(CategorySaveStatus.Saved, result.Status);
        var category = result.Category!;
        Assert.True(category.Id > 0);
        Assert.Equal("Courses", category.Name);
        Assert.Equal(CategoryKind.Expense, category.Kind);
        Assert.Equal(CategoryState.Active, category.State);
        Assert.Null(category.ColorKey);
        Assert.Null(category.IconKey);
        Assert.Equal(category, db.Repository.GetCategory(category.Id));
    }

    [Fact]
    public void La_couleur_l_icone_et_le_type_sont_enregistres()
    {
        using var db = new CategoriesDatabase();

        var result = db.Repository.CreateCategory(CategoriesDatabase.Input("Salaire", CategoryKind.Income, "green", "salary"));

        var stored = db.Repository.GetCategory(result.Category!.Id)!;
        Assert.Equal(CategoryKind.Income, stored.Kind);
        Assert.Equal("green", stored.ColorKey);
        Assert.Equal("salary", stored.IconKey);
    }

    [Fact]
    public void Une_saisie_invalide_est_refusee_sans_rien_ecrire()
    {
        using var db = new CategoriesDatabase();

        var result = db.Repository.CreateCategory(CategoriesDatabase.Input(name: "", color: "mauve"));

        Assert.Equal(CategorySaveStatus.Invalid, result.Status);
        Assert.Null(result.Category);
        Assert.Equal(new[] { CategoryError.NameEmpty, CategoryError.ColorInvalid }, result.Errors);
        Assert.Empty(db.Repository.GetCategories());
    }

    [Fact]
    public void Les_identifiants_sont_distincts_et_croissants()
    {
        using var db = new CategoriesDatabase();

        var a = db.NewCategory("A");
        var b = db.NewCategory("B");

        Assert.True(b.Id > a.Id);
    }

    // ---- Unicité du nom dans un type

    [Theory]
    [InlineData("Courses")]
    [InlineData("courses")]
    [InlineData("COURSES")]
    [InlineData("  Courses ")]
    public void Un_nom_deja_pris_dans_le_meme_type_est_refuse_casse_ignoree(string name)
    {
        using var db = new CategoriesDatabase();
        db.NewCategory("Courses");

        var result = db.Repository.CreateCategory(CategoriesDatabase.Input(name));

        Assert.Equal(CategorySaveStatus.DuplicateName, result.Status);
        Assert.Single(db.Repository.GetCategories());
    }

    [Fact]
    public void Le_meme_nom_est_accepte_dans_l_autre_type()
    {
        using var db = new CategoriesDatabase();
        db.NewCategory("Autre", CategoryKind.Expense);

        var result = db.Repository.CreateCategory(CategoriesDatabase.Input("Autre", CategoryKind.Income));

        Assert.True(result.IsSaved);
        Assert.Equal(2, db.Repository.GetCategories().Count);
    }

    [Fact]
    public void Les_accents_sont_significatifs()
    {
        using var db = new CategoriesDatabase();
        db.NewCategory("Epargne");

        Assert.True(db.Repository.CreateCategory(CategoriesDatabase.Input("Épargne")).IsSaved);
    }

    [Fact]
    public void Deux_ecritures_unicode_d_un_meme_nom_visuel_sont_un_seul_nom()
    {
        using var db = new CategoriesDatabase();
        db.NewCategory("Éducation");

        var decomposed = "Éducation";
        var result = db.Repository.CreateCategory(CategoriesDatabase.Input(decomposed));

        Assert.Equal(CategorySaveStatus.DuplicateName, result.Status);
    }

    [Fact]
    public void Une_categorie_inactive_garde_son_nom_reserve()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");
        Assert.Equal(CategoryChange.Changed, db.Repository.Deactivate(category.Id));

        var result = db.Repository.CreateCategory(CategoriesDatabase.Input("Courses"));

        Assert.Equal(CategorySaveStatus.DuplicateName, result.Status);
    }

    // ---- Modification

    [Fact]
    public void Une_modification_change_le_nom_la_couleur_et_l_icone_sans_changer_l_etat()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");
        db.Repository.Deactivate(category.Id);

        var result = db.Repository.UpdateCategory(category.Id, CategoriesDatabase.Input("Alimentation", CategoryKind.Expense, "orange", "groceries"));

        Assert.True(result.IsSaved);
        var stored = db.Repository.GetCategory(category.Id)!;
        Assert.Equal("Alimentation", stored.Name);
        Assert.Equal("orange", stored.ColorKey);
        Assert.Equal("groceries", stored.IconKey);
        Assert.Equal(CategoryState.Inactive, stored.State);
        Assert.Equal(stored, result.Category);
    }

    [Fact]
    public void Une_modification_peut_retirer_la_couleur_et_l_icone()
    {
        using var db = new CategoriesDatabase();
        var category = db.Repository.CreateCategory(CategoriesDatabase.Input("Courses", color: "red", icon: "groceries")).Category!;

        db.Repository.UpdateCategory(category.Id, CategoriesDatabase.Input("Courses"));

        var stored = db.Repository.GetCategory(category.Id)!;
        Assert.Null(stored.ColorKey);
        Assert.Null(stored.IconKey);
    }

    [Fact]
    public void Modifier_une_categorie_inexistante_est_signale()
    {
        using var db = new CategoriesDatabase();

        var result = db.Repository.UpdateCategory(999, CategoriesDatabase.Input("Courses"));

        Assert.Equal(CategorySaveStatus.NotFound, result.Status);
        Assert.Empty(db.Repository.GetCategories());
    }

    [Fact]
    public void Une_modification_invalide_ne_change_rien()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");

        var result = db.Repository.UpdateCategory(category.Id, CategoriesDatabase.Input(name: new string('a', 51)));

        Assert.Equal(CategorySaveStatus.Invalid, result.Status);
        Assert.Equal(category, db.Repository.GetCategory(category.Id));
    }

    [Fact]
    public void Renommer_vers_le_nom_d_une_autre_categorie_du_meme_type_est_refuse()
    {
        using var db = new CategoriesDatabase();
        db.NewCategory("Courses");
        var other = db.NewCategory("Loyer");

        var result = db.Repository.UpdateCategory(other.Id, CategoriesDatabase.Input("courses"));

        Assert.Equal(CategorySaveStatus.DuplicateName, result.Status);
        Assert.Equal("Loyer", db.Repository.GetCategory(other.Id)!.Name);
    }

    [Fact]
    public void Changer_seulement_la_casse_de_son_propre_nom_est_accepte()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");

        var result = db.Repository.UpdateCategory(category.Id, CategoriesDatabase.Input("COURSES"));

        Assert.True(result.IsSaved);
        Assert.Equal("COURSES", db.Repository.GetCategory(category.Id)!.Name);
    }

    [Fact]
    public void Apres_un_renommage_l_ancien_nom_est_libre_et_le_nouveau_est_pris()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");
        db.Repository.UpdateCategory(category.Id, CategoriesDatabase.Input("Alimentation"));

        Assert.True(db.Repository.CreateCategory(CategoriesDatabase.Input("Courses")).IsSaved);
        Assert.Equal(CategorySaveStatus.DuplicateName, db.Repository.CreateCategory(CategoriesDatabase.Input("alimentation")).Status);
    }

    [Fact]
    public void Changer_le_type_deplace_la_categorie_et_conserve_son_identifiant()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Remboursement", CategoryKind.Expense);

        var result = db.Repository.UpdateCategory(category.Id, CategoriesDatabase.Input("Remboursement", CategoryKind.Income));

        Assert.True(result.IsSaved);
        var stored = db.Repository.GetCategory(category.Id)!;
        Assert.Equal(CategoryKind.Income, stored.Kind);
        Assert.Equal(category.Id, stored.Id);
    }

    [Fact]
    public void Changer_le_type_est_refuse_si_le_nom_existe_deja_dans_le_nouveau_type()
    {
        using var db = new CategoriesDatabase();
        db.NewCategory("Autre", CategoryKind.Income);
        var category = db.NewCategory("Autre", CategoryKind.Expense);

        var result = db.Repository.UpdateCategory(category.Id, CategoriesDatabase.Input("Autre", CategoryKind.Income));

        Assert.Equal(CategorySaveStatus.DuplicateName, result.Status);
        Assert.Equal(CategoryKind.Expense, db.Repository.GetCategory(category.Id)!.Kind);
    }

    // ---- Désactivation et réactivation

    [Fact]
    public void Desactiver_puis_reactiver_change_l_etat_et_le_signale()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");

        Assert.Equal(CategoryChange.Changed, db.Repository.Deactivate(category.Id));
        Assert.Equal(CategoryState.Inactive, db.Repository.GetCategory(category.Id)!.State);
        Assert.Equal(CategoryChange.Changed, db.Repository.Reactivate(category.Id));
        Assert.Equal(CategoryState.Active, db.Repository.GetCategory(category.Id)!.State);
    }

    [Fact]
    public void Desactiver_une_categorie_inactive_ou_reactiver_une_active_ne_change_rien()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");

        Assert.Equal(CategoryChange.Unchanged, db.Repository.Reactivate(category.Id));
        db.Repository.Deactivate(category.Id);
        Assert.Equal(CategoryChange.Unchanged, db.Repository.Deactivate(category.Id));
    }

    [Fact]
    public void Desactiver_ou_reactiver_une_categorie_inexistante_est_signale()
    {
        using var db = new CategoriesDatabase();

        Assert.Equal(CategoryChange.NotFound, db.Repository.Deactivate(999));
        Assert.Equal(CategoryChange.NotFound, db.Repository.Reactivate(999));
    }

    [Fact]
    public void Desactiver_ne_touche_pas_aux_autres_categories()
    {
        using var db = new CategoriesDatabase();
        var a = db.NewCategory("A");
        var b = db.NewCategory("B");

        db.Repository.Deactivate(a.Id);

        Assert.Equal(CategoryState.Active, db.Repository.GetCategory(b.Id)!.State);
    }

    // ---- Suppression

    [Fact]
    public void Supprimer_retire_la_categorie_et_libere_son_nom()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");

        Assert.True(db.Repository.DeleteCategory(category.Id));

        Assert.Null(db.Repository.GetCategory(category.Id));
        Assert.True(db.Repository.CreateCategory(CategoriesDatabase.Input("Courses")).IsSaved);
    }

    [Fact]
    public void Supprimer_une_categorie_inactive_est_possible_et_ne_touche_pas_aux_autres()
    {
        using var db = new CategoriesDatabase();
        var a = db.NewCategory("A");
        var b = db.NewCategory("B");
        db.Repository.Deactivate(a.Id);

        Assert.True(db.Repository.DeleteCategory(a.Id));

        Assert.Equal(new[] { b }, db.Repository.GetCategories());
    }

    [Fact]
    public void Supprimer_une_categorie_inexistante_renvoie_faux()
    {
        using var db = new CategoriesDatabase();

        Assert.False(db.Repository.DeleteCategory(999));
    }

    [Fact]
    public void Un_identifiant_supprime_n_est_jamais_reutilise()
    {
        using var db = new CategoriesDatabase();
        var first = db.NewCategory("A");
        db.Repository.DeleteCategory(first.Id);

        var second = db.NewCategory("B");

        Assert.True(second.Id > first.Id);
    }

    // ---- Lecture et ordre

    [Fact]
    public void Les_categories_sont_lues_dans_l_ordre_type_etat_nom()
    {
        using var db = new CategoriesDatabase();
        var salaire = db.NewCategory("Salaire", CategoryKind.Income);
        db.NewCategory("Zèbre");
        var ancienne = db.NewCategory("Ancienne");
        db.NewCategory("Banque");
        var prime = db.NewCategory("Prime", CategoryKind.Income);
        db.Repository.Deactivate(ancienne.Id);
        db.Repository.Deactivate(prime.Id);

        var names = db.Repository.GetCategories().Select(c => c.Name).ToList();

        Assert.Equal(new[] { "Banque", "Zèbre", "Ancienne", "Salaire", "Prime" }, names);
        Assert.Equal(salaire, db.Repository.GetCategories()[3]);
    }

    [Fact]
    public void Une_base_sans_categorie_donne_une_liste_vide_et_un_acces_par_identifiant_nul()
    {
        using var db = new CategoriesDatabase();

        Assert.Empty(db.Repository.GetCategories());
        Assert.Null(db.Repository.GetCategory(1));
    }

    [Fact]
    public void Un_autre_depot_sur_la_meme_base_voit_les_categories_enregistrees()
    {
        using var db = new CategoriesDatabase();
        var category = db.NewCategory("Courses");

        var other = new CategoryRepository(db.Database);

        Assert.Equal(category, Assert.Single(other.GetCategories()));
    }

    // ---- Accès simultanés et atomicité

    [Fact]
    public async Task Des_creations_simultanees_du_meme_nom_n_en_enregistrent_qu_une()
    {
        using var db = new CategoriesDatabase();

        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => db.Repository.CreateCategory(CategoriesDatabase.Input("Courses")))));

        Assert.Equal(1, results.Count(result => result.IsSaved));
        Assert.Equal(7, results.Count(result => result.Status == CategorySaveStatus.DuplicateName));
        Assert.Single(db.Repository.GetCategories());
    }

    [Fact]
    public void Une_panne_en_cours_d_ecriture_n_enregistre_rien()
    {
        using var db = new CategoriesDatabase();
        db.NewCategory("Courses");
        using (var connection = db.Database.OpenConnection())
        {
            connection.Execute(
                "CREATE TRIGGER panne BEFORE INSERT ON categories WHEN NEW.name = 'PANNE' BEGIN SELECT RAISE(ABORT, 'panne simulée'); END");
        }

        Assert.Throws<SqliteException>(() => db.Repository.CreateCategory(CategoriesDatabase.Input("PANNE")));

        Assert.Equal(new[] { "Courses" }, db.Repository.GetCategories().Select(c => c.Name));
    }

    [Fact]
    public void Un_depot_sans_base_est_refuse()
    {
        Assert.Throws<ArgumentNullException>(() => new CategoryRepository(null!));
    }
}
