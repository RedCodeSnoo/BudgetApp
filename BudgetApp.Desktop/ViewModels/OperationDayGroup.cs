using System;
using System.Collections.Generic;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Les opérations d'une même date dans la liste : en-tête lisible (« Aujourd'hui », « Hier », « Samedi 28 novembre 2026 ») et nombre de lignes.
/// Les lignes gardent l'ordre de la liste (date la plus récente d'abord).
/// </summary>
public sealed record OperationDayGroup(DateOnly Date, string Title, string Subtitle, string CountText, bool IsFuture, IReadOnlyList<OperationRowViewModel> Rows)
{
    private static readonly string[] Days = ["Dimanche", "Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi"];

    public bool HasSubtitle => Subtitle.Length > 0;

    public static IReadOnlyList<OperationDayGroup> From(IReadOnlyList<OperationRowViewModel> rows, DateOnly today)
    {
        var groups = new List<OperationDayGroup>();
        var current = new List<OperationRowViewModel>();
        DateOnly? date = null;

        void Close()
        {
            if (date is not { } d || current.Count == 0)
                return;
            var title = $"{Days[(int)d.DayOfWeek]} {FrenchDate.Long(d)}";
            var subtitle = d == today ? "Aujourd'hui" : d == today.AddDays(-1) ? "Hier" : d == today.AddDays(1) ? "Demain" : d > today ? "À venir" : string.Empty;
            groups.Add(new OperationDayGroup(d, title, subtitle, current.Count == 1 ? "1 opération" : $"{current.Count} opérations", d > today, current.ToArray()));
            current.Clear();
        }

        foreach (var row in rows)
        {
            if (row.Operation.Date != date)
            {
                Close();
                date = row.Operation.Date;
            }

            current.Add(row);
        }

        Close();
        return groups;
    }
}
