using System;
using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Desktop.Controls.Charts;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Graphique de l'épargne (demande de l'utilisateur du 2026-12-04, style revu le même jour) : une barre par mois, l'épargne en fin de mois
/// (aujourd'hui pour le mois en cours) ; les mois projetés sont estompés et bordés de pointillés ; le mois choisi est mis en valeur
/// (<see cref="HighlightIndex"/>). Les montants viennent de <see cref="KnownFuture.SavingsByMonth"/> (Core).
/// </summary>
public sealed record SavingsChartData(IReadOnlyList<string> Labels, IReadOnlyList<ChartSeries> Series, int HighlightIndex)
{
    public static SavingsChartData From(IReadOnlyList<SavingsProjectionPoint> points, DateOnly? highlightMonth = null)
    {
        var labels = points.Select(p => FrenchDate.ShortMonth(p.Month.Start)).ToList();
        var texts = points.Select(p => MoneyFormatter.Format(p.Total)).ToList();
        var series = new List<ChartSeries>
        {
            new("Épargne en fin de mois", "IncomeBrush", points.Select(p => (double?)p.Total.Cents / 100).ToList(), texts,
                DashedPoints: points.Select(p => p.IsProjected).ToList()),
        };
        var highlight = highlightMonth is { } month ? points.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.Month.Contains(month), (null!, -1)).i : -1;
        return new SavingsChartData(labels, series, highlight);
    }
}
