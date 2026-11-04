using BudgetApp.Core.Accounts;

namespace BudgetApp.Core.Categories;

/// <summary>
/// Ordre d'affichage des catégories : dépenses avant revenus, actives avant inactives, puis ordre alphabétique selon la clé de tri
/// des noms (celle des comptes), puis forme sans accent avant forme accentuée, puis identifiant pour un ordre toujours stable.
/// </summary>
public sealed class CategoryOrdering : IComparer<Category>
{
    public static CategoryOrdering Instance { get; } = new();

    public int Compare(Category? x, Category? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return -1;
        if (y is null)
            return 1;

        var byKind = x.Kind.CompareTo(y.Kind);
        if (byKind != 0)
            return byKind;

        var byState = x.State.CompareTo(y.State);
        if (byState != 0)
            return byState;

        var byName = NameRules.CompareForSort(x.Name, y.Name);
        return byName != 0 ? byName : x.Id.CompareTo(y.Id);
    }
}
