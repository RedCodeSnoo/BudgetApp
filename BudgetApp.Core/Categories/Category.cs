namespace BudgetApp.Core.Categories;

/// <summary>Une catégorie enregistrée. Ses champs sont supposés déjà validés (voir <see cref="CategoryValidator"/>).</summary>
/// <param name="Id">Identifiant numérique 64 bits, généré automatiquement, jamais affiché.</param>
/// <param name="Name">Nom normalisé (voir <see cref="Accounts.NameRules"/>), unique parmi les catégories du même type.</param>
/// <param name="Kind">Dépense ou revenu.</param>
/// <param name="State">Active ou inactive.</param>
/// <param name="ColorKey">Clé de couleur de la palette (<see cref="Accounts.AccountColors"/>), facultative.</param>
/// <param name="IconKey">Clé d'icône (<see cref="CategoryIcons"/>), facultative.</param>
public sealed record Category(
    long Id,
    string Name,
    CategoryKind Kind,
    CategoryState State,
    string? ColorKey,
    string? IconKey);
