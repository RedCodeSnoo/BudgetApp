using System.Collections.Generic;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Operations;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Couleur (clé de la palette) et icône d'une catégorie ou d'une opération, pour les pastilles et les graphiques.</summary>
public sealed record CategoryLook(string ColorKey, string IconKind);

/// <summary>
/// Apparence des catégories partout dans l'application : la couleur et l'icône choisies pour la catégorie, sinon une pastille grise « étiquette ».
/// Un virement a l'icône des flèches, un ajustement celle de la balance. Dans un graphique, une catégorie sans couleur reçoit une couleur de la
/// palette selon son rang, pour que deux parts voisines restent distinctes (la légende écrit toujours le nom).
/// </summary>
public static class CategoryLooks
{
    public const string UncategorizedName = "Sans catégorie";

    private static readonly string[] ChartPalette = ["purple", "blue", "teal", "green", "yellow", "orange", "pink", "red", "brown", "gray"];

    public static CategoryLook For(Category? category) => new(category?.ColorKey ?? "gray", category?.IconKey ?? "tag");

    public static CategoryLook For(long? categoryId, IReadOnlyDictionary<long, Category> categories) =>
        For(categoryId is { } id && categories.TryGetValue(id, out var category) ? category : null);

    public static CategoryLook ForOperation(Operation operation, IReadOnlyDictionary<long, Category> categories, SplitPart? part = null) =>
        operation.Type switch
        {
            OperationType.Transfer => new CategoryLook("blue", "arrows-exchange"),
            OperationType.Adjustment => new CategoryLook("gray", "scale"),
            _ => For(part is null ? operation.CategoryId : part.CategoryId, categories),
        };

    /// <summary>Couleur d'une catégorie dans un graphique : la sienne, ou une couleur de la palette selon son rang.</summary>
    public static string ChartColor(long? categoryId, IReadOnlyDictionary<long, Category> categories, int rank) =>
        categoryId is { } id && categories.TryGetValue(id, out var category) && category.ColorKey is { } color
            ? color
            : ChartPalette[rank % ChartPalette.Length];

    public static string Name(long? categoryId, IReadOnlyDictionary<long, Category> categories) =>
        categoryId is { } id && categories.TryGetValue(id, out var category) ? category.Name : UncategorizedName;
}
