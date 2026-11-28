using System;
using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Import;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Reports;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une opération dans le détail d'une journée : pastille, libellé, nature, compte(s), catégorie et montant signé pour le périmètre.</summary>
public sealed record DayDetailEntry(
    string Description, string KindText, string DetailText, string AmountText, string ColorKey, string IconKind, bool IsIncome, bool IsExpense, bool IsTransfer, bool IsUpcoming);

/// <summary>
/// Détail d'une journée du calendrier, affiché par-dessus l'application (fond flouté) : dépenses, revenus et virements de la journée, puis le solde
/// en fin de journée. Rien n'est calculé ici : les montants viennent de <see cref="DailyCalendar"/>.
/// </summary>
public sealed partial class DayDetailViewModel : ViewModelBase
{
    private readonly Action _close;

    public DayDetailViewModel(
        DaySummary day,
        long? accountId,
        string scopeName,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, Category> categories,
        Action close)
    {
        _close = close;
        var title = FrenchDate.Long(day.Date);
        Title = char.ToUpperInvariant(title[0]) + title[1..];
        DayName = CalendarViewModel.WeekDayNames[((int)day.Date.DayOfWeek + 6) % 7];
        ScopeText = scopeName;
        IncomeText = "+" + MoneyFormatter.Format(day.Income);
        ExpenseText = "−" + MoneyFormatter.Format(day.Expenses);
        TransferText = CalendarViewModel.TransferText(day, accountId is not null) is { Length: > 0 } transfers ? transfers : "aucun";
        TransferNote = accountId is null && day.InternalTransfers.Sign != 0 ? "entre vos comptes : sans effet sur le total" : string.Empty;
        BalanceLabel = day.IsFuture ? "Solde prévu en fin de journée" : "Solde en fin de journée";
        BalanceText = MoneyFormatter.Format(day.Balance);
        IsNegativeBalance = day.Balance.Sign < 0;
        IsFuture = day.IsFuture;

        string Account(long? id) => id is { } value && accountNames.TryGetValue(value, out var name) ? name : "compte supprimé";
        Entries = day.Operations.Select(entry =>
        {
            var o = entry.Operation;
            var look = CategoryLooks.ForOperation(o, categories);
            var kind = o.Type switch
            {
                OperationType.Expense => "Dépense",
                OperationType.Income => "Revenu",
                OperationType.Transfer => "Virement",
                _ => "Ajustement de solde",
            };
            if (entry.IsUpcomingOccurrence)
                kind += " · à venir (récurrente)";
            else if (day.IsFuture)
                kind += " · prévue";
            var where = o.Type == OperationType.Transfer ? $"{Account(o.AccountId)} → {Account(o.DestinationAccountId)}" : Account(o.AccountId);
            var category = o.Type is OperationType.Expense or OperationType.Income ? " · " + CategoryLooks.Name(o.CategoryId, categories) : string.Empty;

            // Montant vu du périmètre : un virement entre deux comptes affichés ne change pas le total, il est écrit sans signe.
            long signed = accountId is { } only
                ? ImportPlanner.SignedEffect(o, only) ?? 0
                : o.Type switch { OperationType.Expense => -o.Amount.Cents, OperationType.Transfer => 0, _ => o.Amount.Cents };
            var amount = o.Type == OperationType.Transfer && accountId is null
                ? MoneyFormatter.Format(o.Amount)
                : (signed > 0 ? "+" : signed < 0 ? "−" : string.Empty) + MoneyFormatter.Format(Money.FromCents(Math.Abs(signed)));
            return new DayDetailEntry(o.Description, kind, where + category, amount, look.ColorKey, look.IconKind,
                signed > 0 && o.Type != OperationType.Transfer, o.Type == OperationType.Expense, o.Type == OperationType.Transfer, entry.IsUpcomingOccurrence || day.IsFuture);
        }).ToList();
        CountText = Entries.Count switch
        {
            0 => "Aucune opération ce jour-là.",
            1 => "1 opération",
            var n => $"{n} opérations",
        };
    }

    public string Title { get; }

    public string DayName { get; }

    public string ScopeText { get; }

    public string IncomeText { get; }

    public string ExpenseText { get; }

    public string TransferText { get; }

    public string TransferNote { get; }

    public bool HasTransferNote => TransferNote.Length > 0;

    public string BalanceLabel { get; }

    public string BalanceText { get; }

    public bool IsNegativeBalance { get; }

    public bool IsFuture { get; }

    public IReadOnlyList<DayDetailEntry> Entries { get; }

    public bool HasEntries => Entries.Count > 0;

    public string CountText { get; }

    [RelayCommand]
    private void Close() => _close();
}
