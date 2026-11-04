using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Categories;

/// <summary>
/// Lecture et écriture des catégories dans la base SQLite (cahier des charges §9, point 25 du §28).
/// Chaque écriture s'exécute dans une transaction qui prend le verrou d'écriture dès le début : les vérifications
/// (nom déjà pris dans le type…) et l'écriture qui suit ne peuvent pas être séparées par une autre modification.
/// Les règles de saisie viennent de <c>Core</c> ; les refus attendus sont des valeurs de retour, seules les pannes
/// (disque, verrou) lèvent des exceptions. Le nom est enregistré normalisé, avec sa clé d'unicité, unique dans un même type.
/// Supprimer une catégorie supprime sa ligne ; la colonne de catégorie des opérations est créée avec <c>ON DELETE SET NULL</c> :
/// les opérations qui l'utilisaient deviennent « sans catégorie », sans être supprimées ni modifiées dans leurs autres champs.
/// </summary>
public sealed class CategoryRepository
{
    private readonly SqliteDatabase _database;

    public CategoryRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>Toutes les catégories, dans l'ordre d'affichage : dépenses puis revenus, actives puis inactives, clé de tri, identifiant.</summary>
    public IReadOnlyList<Category> GetCategories()
    {
        using var connection = _database.OpenConnection();
        return CategoryRows.ReadCategories(connection, null).OrderBy(category => category, CategoryOrdering.Instance).ToList();
    }

    public Category? GetCategory(long id)
    {
        using var connection = _database.OpenConnection();
        return CategoryRows.ReadCategories(connection, null, "WHERE id = $id", ("$id", id)).FirstOrDefault();
    }

    /// <summary>Crée une catégorie active.</summary>
    public CategorySaveResult CreateCategory(CategoryInput input)
    {
        var validation = CategoryValidator.Validate(input);
        if (!validation.IsValid)
            return CategorySaveResult.Invalid(validation.Errors);
        var valid = validation.Valid!;

        return _database.InTransaction((connection, transaction) =>
        {
            if (NameKeyTaken(connection, transaction, valid.Kind, valid.Name!, excludingId: null))
                return CategorySaveResult.Failed(CategorySaveStatus.DuplicateName);

            connection.Run(
                transaction,
                """
                INSERT INTO categories (name, name_key, kind, is_inactive, color_key, icon_key)
                VALUES ($name, $key, $kind, 0, $color, $icon);
                """,
                ("$name", valid.Name),
                ("$key", NameRules.ComparisonKey(valid.Name!)),
                ("$kind", (long)valid.Kind),
                ("$color", valid.ColorKey),
                ("$icon", valid.IconKey));

            return CategorySaveResult.Saved(new Category(
                connection.LastInsertedId(transaction),
                valid.Name!,
                valid.Kind,
                CategoryState.Active,
                valid.ColorKey,
                valid.IconKey));
        });
    }

    /// <summary>
    /// Modifie le nom, le type, la couleur et l'icône d'une catégorie, active ou inactive ; son état ne change pas.
    /// Le type peut changer tant qu'aucune opération n'utilise la catégorie (<see cref="CategoryKindRule"/>) : la vérification est faite
    /// dans cette même transaction, et le changement est refusé (<see cref="CategorySaveStatus.KindLocked"/>) dès qu'une opération l'utilise.
    /// </summary>
    public CategorySaveResult UpdateCategory(long id, CategoryInput input)
    {
        var validation = CategoryValidator.Validate(input);
        if (!validation.IsValid)
            return CategorySaveResult.Invalid(validation.Errors);
        var valid = validation.Valid!;

        return _database.InTransaction((connection, transaction) =>
        {
            var current = CategoryRows.ReadCategories(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return CategorySaveResult.Failed(CategorySaveStatus.NotFound);

            if (valid.Kind != current.Kind && !CategoryKindRule.CanChange(OperationRows.CategoryIsUsed(connection, transaction, id)))
                return CategorySaveResult.Failed(CategorySaveStatus.KindLocked);

            if (NameKeyTaken(connection, transaction, valid.Kind, valid.Name!, excludingId: id))
                return CategorySaveResult.Failed(CategorySaveStatus.DuplicateName);

            connection.Run(
                transaction,
                """
                UPDATE categories
                SET name = $name, name_key = $key, kind = $kind, color_key = $color, icon_key = $icon
                WHERE id = $id;
                """,
                ("$name", valid.Name),
                ("$key", NameRules.ComparisonKey(valid.Name!)),
                ("$kind", (long)valid.Kind),
                ("$color", valid.ColorKey),
                ("$icon", valid.IconKey),
                ("$id", id));

            return CategorySaveResult.Saved(current with
            {
                Name = valid.Name!,
                Kind = valid.Kind,
                ColorKey = valid.ColorKey,
                IconKey = valid.IconKey,
            });
        });
    }

    /// <summary>Désactive une catégorie : elle n'est plus proposée par défaut, ses anciennes opérations sont conservées.</summary>
    public CategoryChange Deactivate(long id) => SetInactive(id, inactive: true);

    /// <summary>Réactive une catégorie inactive.</summary>
    public CategoryChange Reactivate(long id) => SetInactive(id, inactive: false);

    /// <summary>
    /// Supprime définitivement une catégorie, active ou inactive. Renvoie <c>false</c> si elle n'existe pas.
    /// Les opérations qui l'utilisaient deviennent « sans catégorie » (<c>ON DELETE SET NULL</c>, décision du 2026-11-04).
    /// </summary>
    public bool DeleteCategory(long id)
    {
        return _database.InTransaction((connection, transaction) =>
            connection.Run(transaction, "DELETE FROM categories WHERE id = $id;", ("$id", id)) > 0);
    }

    // ------------------------------------------------------------------ Aides

    private CategoryChange SetInactive(long id, bool inactive)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var current = CategoryRows.ReadCategories(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return CategoryChange.NotFound;

            if ((current.State == CategoryState.Inactive) == inactive)
                return CategoryChange.Unchanged;

            connection.Run(
                transaction,
                "UPDATE categories SET is_inactive = $inactive WHERE id = $id;",
                ("$inactive", inactive ? 1 : 0),
                ("$id", id));
            return CategoryChange.Changed;
        });
    }

    // L'unicité s'apprécie dans un même type : « Autre » peut exister en dépense et en revenu.
    private static bool NameKeyTaken(SqliteConnection connection, SqliteTransaction transaction, CategoryKind kind, string name, long? excludingId) =>
        connection.Exists(
            transaction,
            "SELECT 1 FROM categories WHERE kind = $kind AND name_key = $key AND id <> $id;",
            ("$kind", (long)kind),
            ("$key", NameRules.ComparisonKey(name)),
            ("$id", excludingId ?? -1L));
}
