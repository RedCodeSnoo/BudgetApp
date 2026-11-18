using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Une opération à venir sur le tableau de bord : opération prévue enregistrée, ou prochaine occurrence d'une opération récurrente (phase 11),
/// qui n'est pas encore une opération. Présentation seulement.
/// </summary>
public sealed record UpcomingItem(
    DateOnly Date,
    string Description,
    string Detail,
    string AmountText,
    IReadOnlyList<long> AccountIds,
    bool IsRecurring)
{
    public string DateText => FrenchDate.Format(Date);

    public string Origin => IsRecurring ? "Récurrente" : "Prévue";

    /// <summary>Couleur et icône de la pastille (catégorie de l'opération).</summary>
    public string AvatarColorKey { get; init; } = "gray";

    public string AvatarIcon { get; init; } = "tag";

    public bool IsIncome { get; init; }

    public bool IsExpense { get; init; }

    /// <summary>Présente une opération prévue enregistrée, avec le même détail et le même montant signé que la page Opérations.</summary>
    public static UpcomingItem From(
        Operation operation,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames,
        IReadOnlyDictionary<long, Category>? categories = null)
    {
        var row = new OperationRowViewModel(
            operation, operation.Date, accountNames, categoryNames, new Dictionary<long, AccountState>(), _ => Task.CompletedTask, _ => Task.CompletedTask,
            categories: categories);
        var accounts = new List<long>();
        if (operation.AccountId is { } source)
            accounts.Add(source);
        if (operation.DestinationAccountId is { } destination)
            accounts.Add(destination);
        return new UpcomingItem(operation.Date, operation.Description, row.Detail, row.AmountText, accounts, false)
        {
            AvatarColorKey = row.AvatarColorKey,
            AvatarIcon = row.AvatarIcon,
            IsIncome = row.IsIncome,
            IsExpense = row.IsExpense,
        };
    }

    /// <summary>
    /// Les prochaines occurrences des séries actives entre demain et <paramref name="until"/> (§6.3 : calculées, jamais enregistrées), présentées
    /// comme l'opération qu'elles deviendront.
    /// </summary>
    public static IReadOnlyList<UpcomingItem> FromSeries(
        IEnumerable<Series> series,
        IReadOnlyDictionary<long, AccountState> accountStates,
        DateOnly today,
        DateOnly until,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames,
        IReadOnlyDictionary<long, Category>? categories = null)
    {
        var items = new List<UpcomingItem>();
        foreach (var item in series)
        {
            var archived = SeriesRules.TouchesArchivedAccount(item, accountStates);
            foreach (var date in SeriesRules.Upcoming(item, today, until, archived))
            {
                var operation = new Operation(
                    0, item.Type, date, item.Description, item.Amount, item.AccountId, item.DestinationAccountId, DeletedAccountMark.None,
                    item.CategoryId, item.Note, null, null, today, today);
                items.Add(From(operation, accountNames, categoryNames, categories) with { IsRecurring = true });
            }
        }

        return items;
    }
}
