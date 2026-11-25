using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une échéance affichée dans une case du calendrier.</summary>
public sealed record CalendarEntryItem(string Description, string AmountText, string ColorKey, string IconKind, bool IsIncome, bool IsTransfer, bool IsUpcoming, string KindText)
{
    public static CalendarEntryItem From(CalendarEntry entry, CategoryLook look)
    {
        var sign = entry.Type switch { OperationType.Income => "+", OperationType.Expense => "−", _ => string.Empty };
        var kind = entry.Kind switch
        {
            CalendarEntryKind.Generated => "passée",
            CalendarEntryKind.Planned => "prévue",
            _ => "à venir (récurrente)",
        };
        return new CalendarEntryItem(entry.Description, sign + MoneyFormatter.Format(entry.Amount), look.ColorKey, look.IconKind,
            entry.Type == OperationType.Income, entry.Type == OperationType.Transfer, entry.Kind != CalendarEntryKind.Generated, kind);
    }
}

/// <summary>Une case du calendrier : numéro du jour, appartenance au mois affiché, aujourd'hui, échéances (trois au plus affichées).</summary>
public sealed class CalendarDayItem
{
    public const int MaxShown = 3;

    public CalendarDayItem(int day, bool inMonth, bool isToday, IReadOnlyList<CalendarEntryItem> entries)
    {
        DayText = day.ToString(System.Globalization.CultureInfo.InvariantCulture);
        InMonth = inMonth;
        IsToday = isToday;
        Entries = entries.Take(MaxShown).ToList();
        MoreText = entries.Count > MaxShown ? $"+ {entries.Count - MaxShown} autre(s)" : string.Empty;
        ToolTipText = entries.Count == 0
            ? null
            : string.Join("\n", entries.Select(e => $"{e.AmountText}  {e.Description} ({e.KindText})"));
    }

    public string DayText { get; }

    public bool InMonth { get; }

    public bool IsToday { get; }

    public double Opacity => InMonth ? 1 : 0.4;

    public IReadOnlyList<CalendarEntryItem> Entries { get; }

    public string MoreText { get; }

    public bool HasMore => MoreText.Length > 0;

    public string? ToolTipText { get; }
}

/// <summary>Un abonnement du récapitulatif : coût mensuel moyen et annuel, rythme, prochaine échéance.</summary>
public sealed record SubscriptionItem(string Name, string PerMonthText, string PerYearText, string DetailText, string ColorKey, string IconKind);
