namespace BudgetApp.Core.Operations;

/// <summary>
/// Ordre d'affichage des opérations : la date la plus récente d'abord, puis la plus récemment créée (identifiant le plus grand) d'abord,
/// pour un ordre toujours stable. L'ordre n'a aucun effet sur les soldes (plusieurs ajustements le même jour, point 32(d) du §28).
/// </summary>
public sealed class OperationOrdering : IComparer<Operation>
{
    public static OperationOrdering Instance { get; } = new();

    public int Compare(Operation? x, Operation? y)
    {
        if (ReferenceEquals(x, y))
            return 0;
        if (x is null)
            return -1;
        if (y is null)
            return 1;

        var byDate = y.Date.CompareTo(x.Date);
        return byDate != 0 ? byDate : y.Id.CompareTo(x.Id);
    }
}
