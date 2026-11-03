namespace BudgetApp.Core.Accounts;

/// <summary>Ordre d'affichage des types de comptes : même clé de tri et même départage que les comptes, puis identifiant.</summary>
public sealed class AccountTypeOrdering : IComparer<AccountType>
{
    public static AccountTypeOrdering Instance { get; } = new();

    public int Compare(AccountType? x, AccountType? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return -1;
        if (y is null)
            return 1;

        var byName = NameRules.CompareForSort(x.Name, y.Name);
        return byName != 0 ? byName : x.Id.CompareTo(y.Id);
    }
}
