using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;

namespace BudgetApp.Tests;

// Fabriques pour les tests des opérations : valeurs par défaut valides, seul ce qui compte pour le test est précisé.
// Comptes du contexte : 1 et 2 actifs, 3 archivé. Catégories : 10 de dépense, 11 de revenu.
internal static class OperationTestData
{
    public static readonly DateOnly Today = new(2026, 11, 4);

    public static Operation Operation(
        long id,
        OperationType type = OperationType.Expense,
        long amountCents = 1000,
        DateOnly? date = null,
        long? accountId = 1,
        long? destinationAccountId = null,
        DeletedAccountMark mark = DeletedAccountMark.None,
        long? categoryId = null)
    {
        return new Operation(
            id,
            type,
            date ?? Today,
            "Opération",
            Money.FromCents(amountCents),
            accountId,
            destinationAccountId,
            mark,
            categoryId,
            null,
            null,
            null,
            Today,
            Today);
    }

    public static Operation Transfer(long id, long source, long destination, long amountCents = 1000, DateOnly? date = null) =>
        Operation(id, OperationType.Transfer, amountCents, date, source, destination);

    public static OperationInput Input(
        OperationType type = OperationType.Expense,
        string? description = "Courses",
        long amountCents = 1000,
        DateOnly? date = null,
        long accountId = 1,
        long? destinationAccountId = null,
        long? categoryId = null,
        string? note = null,
        long? observedCents = null,
        string? reason = null)
    {
        return new OperationInput(
            type,
            date ?? Today,
            description,
            Money.FromCents(amountCents),
            accountId,
            destinationAccountId,
            categoryId,
            note,
            observedCents is { } observed ? Money.FromCents(observed) : null,
            reason);
    }

    public static OperationInput AdjustmentInput(long amountCents = -5000, long observedCents = 115000, DateOnly? date = null, string? reason = null) =>
        Input(OperationType.Adjustment, "Ajustement", amountCents, date, 1, null, null, null, observedCents, reason);

    public static OperationInput TransferInput(long source = 1, long? destination = 2, long amountCents = 20000) =>
        Input(OperationType.Transfer, "Virement", amountCents, null, source, destination);

    public static OperationContext Context() => new(
        Today,
        new Dictionary<long, AccountState>
        {
            [1] = AccountState.Active,
            [2] = AccountState.Active,
            [3] = AccountState.Archived,
        },
        new Dictionary<long, CategoryKind>
        {
            [10] = CategoryKind.Expense,
            [11] = CategoryKind.Income,
        });
}
