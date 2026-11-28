using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Monetary;
using BudgetApp.Desktop.Controls.Charts;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un mois du graphique de cash flow : revenus, dépenses, virements nets éventuels et variation (calculés par Core).</summary>
public sealed record CashFlowMonth(string Label, Money Income, Money Expense, Money? TransfersNet, Money Net);

/// <summary>
/// Données du graphique de cash flow (demande de l'utilisateur du 2026-11-29) : par mois, les revenus montent au-dessus de zéro, les dépenses
/// descendent en dessous, les virements nets (s'il y en a) s'empilent du côté de leur signe, et une courbe relie le solde de chaque mois (revenus −
/// dépenses, virements compris quand ils sont montrés). Les valeurs ne servent qu'au dessin ; les textes viennent de <see cref="MoneyFormatter"/>.
/// </summary>
public sealed record CashFlowChartData(IReadOnlyList<string> Labels, IReadOnlyList<ChartSeries> Series, IReadOnlyList<ChartSeries> Overlays)
{
    public static CashFlowChartData Empty { get; } = new([], [], []);

    public static CashFlowChartData From(IReadOnlyList<CashFlowMonth> months, bool forecast = false)
    {
        static string Signed(Money amount) => (amount.Sign > 0 ? "+" : amount.Sign < 0 ? "−" : string.Empty) + MoneyFormatter.Format(amount.Sign < 0 ? -amount : amount);

        var series = new List<ChartSeries>
        {
            new("Revenus", "IncomeBrush", months.Select(m => (double?)m.Income.Cents / 100).ToList(), months.Select(m => "+" + MoneyFormatter.Format(m.Income)).ToList(), Dashed: forecast),
            new("Dépenses", "ExpenseBrush", months.Select(m => (double?)-m.Expense.Cents / 100).ToList(), months.Select(m => "−" + MoneyFormatter.Format(m.Expense)).ToList(), Dashed: forecast),
        };
        if (months.Any(m => m.TransfersNet is { Sign: not 0 }))
        {
            series.Add(new ChartSeries("Virements (reçus − envoyés)", "AccountBlueBrush",
                months.Select(m => (double?)(m.TransfersNet?.Cents ?? 0) / 100).ToList(), months.Select(m => Signed(m.TransfersNet ?? Money.Zero)).ToList(), Dashed: forecast));
        }

        var overlays = new List<ChartSeries>
        {
            new(months.Any(m => m.TransfersNet is not null) ? "Variation du solde" : "Solde du mois", "AccentBrush",
                months.Select(m => (double?)m.Net.Cents / 100).ToList(), months.Select(m => Signed(m.Net)).ToList()),
        };
        return new CashFlowChartData(months.Select(m => m.Label).ToList(), series, overlays);
    }
}
