namespace BudgetApp.Core.Accounts;

/// <summary>
/// Ordre d'affichage des comptes : actifs avant archivés, puis ordre alphabétique selon la clé de tri (§7),
/// puis forme sans accent avant forme accentuée, puis identifiant pour un ordre toujours stable.
/// </summary>
public sealed class AccountOrdering : IComparer<Account>
{
    public static AccountOrdering Instance { get; } = new();

    public int Compare(Account? x, Account? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return -1;
        if (y is null)
            return 1;

        var byState = x.State.CompareTo(y.State);
        if (byState != 0)
            return byState;

        var byName = NameRules.CompareForSort(x.Name, y.Name);
        return byName != 0 ? byName : x.Id.CompareTo(y.Id);
    }
}
