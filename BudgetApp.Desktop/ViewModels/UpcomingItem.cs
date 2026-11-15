using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Operations;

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

    /// <summary>Présente une opération prévue enregistrée, avec le même détail et le même montant signé que la page Opérations.</summary>
    public static UpcomingItem From(Operation operation, IReadOnlyDictionary<long, string> accountNames, IReadOnlyDictionary<long, string> categoryNames)
    {
        var row = new OperationRowViewModel(
            operation, operation.Date, accountNames, categoryNames, new Dictionary<long, AccountState>(), _ => Task.CompletedTask, _ => Task.CompletedTask);
        var accounts = new List<long>();
        if (operation.AccountId is { } source)
            accounts.Add(source);
        if (operation.DestinationAccountId is { } destination)
            accounts.Add(destination);
        return new UpcomingItem(operation.Date, operation.Description, row.Detail, row.AmountText, accounts, false);
    }
}
