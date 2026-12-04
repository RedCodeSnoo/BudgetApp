using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using BudgetApp.Desktop.Controls.Charts;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Le flux de l'argent prêt à dessiner : blocs, rubans et hauteur conseillée (selon le nombre de blocs de la colonne la plus chargée).</summary>
public sealed record FlowChartData(IReadOnlyList<FlowChartNode> Nodes, IReadOnlyList<FlowChartLink> Links, double Height)
{
    public static FlowChartData Empty { get; } = new([], [], 0);
}

/// <summary>
/// Mise en forme des graphiques de la page Statistiques et de leur vue agrandie (demande de l'utilisateur du 2026-12-04). Aucun calcul financier :
/// les montants viennent de Core (<see cref="MoneyFlowTree"/>, <see cref="Statistics"/>, <see cref="KnownFuture"/>) ; ici, seulement des noms,
/// des couleurs et des textes.
/// </summary>
public static class StatisticsChartData
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Flux sur quatre colonnes : sources → « Budget » → catégories (et virements envoyés) → détail des opérations.</summary>
    public static FlowChartData Flow(MoneyFlowTreeResult flow, IReadOnlyDictionary<long, Category> categories, IReadOnlyDictionary<long, string> accountNames)
    {
        if (flow.IsEmpty)
            return FlowChartData.Empty;

        string Account(long? id) => id is { } value && accountNames.TryGetValue(value, out var name) ? name : "un compte supprimé";
        string? Percent(Money amount) => MoneyFlow.ShareTenths(amount, flow.Total) is { } tenths ? PercentFormatter.FormatTenths(tenths) : null;
        string Share(Money amount) => Percent(amount) is { } text ? text + " du total" : string.Empty;

        var nodes = new List<FlowChartNode>();
        var links = new List<FlowChartLink>();
        const string center = "budget";

        for (var i = 0; i < flow.Sources.Count; i++)
        {
            var source = flow.Sources[i];
            var (label, color) = source.Kind switch
            {
                FlowSourceKind.Income => (CategoryLooks.Name(source.CategoryId, categories), CategoryLooks.ChartColor(source.CategoryId, categories, i)),
                FlowSourceKind.TransferIn => ("Virement de " + Account(source.AccountId), "blue"),
                _ => ("Pris sur vos soldes", "red"),
            };
            var id = "s" + i;
            nodes.Add(new FlowChartNode(id, 0, label, MoneyFormatter.Format(source.Amount), source.Amount.Cents, color, Share(source.Amount), Percent(source.Amount)));
            links.Add(new FlowChartLink(id, center, source.Amount.Cents, color));
        }

        nodes.Add(new FlowChartNode(center, 1, "Budget", MoneyFormatter.Format(flow.Total), flow.Total.Cents, "AccentBrush"));

        for (var b = 0; b < flow.Uses.Count; b++)
        {
            var branch = flow.Uses[b];
            var (label, color) = branch.Kind switch
            {
                FlowUseKind.Expense => (CategoryLooks.Name(branch.CategoryId, categories), CategoryLooks.ChartColor(branch.CategoryId, categories, b + 2)),
                FlowUseKind.OtherExpenses => ($"Autres ({branch.GroupedCount} catégories)", "gray"),
                FlowUseKind.TransferOut => ("Virement vers " + Account(branch.AccountId), "blue"),
                _ => ("Non dépensé", "teal"),
            };
            var id = "u" + b;
            nodes.Add(new FlowChartNode(id, 2, label, MoneyFormatter.Format(branch.Amount), branch.Amount.Cents, color, Share(branch.Amount), Percent(branch.Amount)));
            links.Add(new FlowChartLink(center, id, branch.Amount.Cents, color));
            for (var l = 0; l < branch.Leaves.Count; l++)
            {
                var leaf = branch.Leaves[l];
                var leafLabel = leaf.IsRest
                    ? $"Autres ({leaf.Count} opération{(leaf.Count > 1 ? "s" : string.Empty)})"
                    : leaf.Label ?? CategoryLooks.Name(leaf.CategoryId, categories);
                var detail = (leaf.Count > 1 && !leaf.IsRest ? $"{leaf.Count} opérations · " : string.Empty) + Share(leaf.Amount);
                var badge = leaf.Count > 1 && !leaf.IsRest ? "×" + leaf.Count : null;
                var leafId = $"u{b}l{l}";
                nodes.Add(new FlowChartNode(leafId, 3, leafLabel, MoneyFormatter.Format(leaf.Amount), leaf.Amount.Cents, color, detail, badge));
                links.Add(new FlowChartLink(id, leafId, leaf.Amount.Cents, color));
            }
        }

        var busiest = nodes.GroupBy(n => n.Column).Max(g => g.Count());
        return new FlowChartData(nodes, links, Math.Max(460, busiest * 42 + 40));
    }

    /// <summary>« D'où vient votre argent » pour un seul compte : revenus par catégorie et virements reçus par compte d'origine.</summary>
    public static (IReadOnlyList<ChartSlice> Slices, IReadOnlyList<ShareItem> Legend) SourceDonut(
        MoneyFlowTreeResult flow, IReadOnlyDictionary<long, Category> categories, IReadOnlyDictionary<long, string> accountNames) =>
        Parts(flow.Sources.Where(s => s.Kind != FlowSourceKind.Shortfall).Select((s, rank) => s.Kind == FlowSourceKind.Income
            ? (CategoryLooks.Name(s.CategoryId, categories), CategoryLooks.ChartColor(s.CategoryId, categories, rank), CategoryLooks.For(s.CategoryId, categories).IconKind, s.Amount)
            : ("Virement de " + Name(s.AccountId, accountNames), "blue", "arrows-exchange", s.Amount)).ToList());

    /// <summary>« Où va votre argent » pour un seul compte : dépenses par catégorie et virements envoyés par compte de destination.</summary>
    public static (IReadOnlyList<ChartSlice> Slices, IReadOnlyList<ShareItem> Legend) UseDonut(
        MoneyFlowTreeResult flow, IReadOnlyDictionary<long, Category> categories, IReadOnlyDictionary<long, string> accountNames) =>
        Parts(flow.Uses.Where(u => u.Kind != FlowUseKind.Remainder).Select((u, rank) => u.Kind switch
        {
            FlowUseKind.Expense => (CategoryLooks.Name(u.CategoryId, categories), CategoryLooks.ChartColor(u.CategoryId, categories, rank), CategoryLooks.For(u.CategoryId, categories).IconKind, u.Amount),
            FlowUseKind.OtherExpenses => ($"Autres ({u.GroupedCount} catégories)", "gray", "other", u.Amount),
            _ => ("Virement vers " + Name(u.AccountId, accountNames), "blue", "arrows-exchange", u.Amount),
        }).ToList());

    private static string Name(long? accountId, IReadOnlyDictionary<long, string> names) =>
        accountId is { } id && names.TryGetValue(id, out var name) ? name : "un compte supprimé";

    private static (IReadOnlyList<ChartSlice> Slices, IReadOnlyList<ShareItem> Legend) Parts(IReadOnlyList<(string Name, string Color, string Icon, Money Amount)> parts)
    {
        var total = Money.Zero;
        foreach (var part in parts)
            total += part.Amount;
        var legend = parts.Select(p =>
        {
            var tenths = MoneyFlow.ShareTenths(p.Amount, total);
            return new ShareItem(p.Name, MoneyFormatter.Format(p.Amount), tenths is { } t ? PercentFormatter.FormatTenths(t) : "—",
                tenths is { } v ? Math.Clamp(v / 10.0, 0, 100) : 0, p.Color, p.Icon);
        }).ToList();
        var slices = legend.Select((l, i) => new ChartSlice(l.Name, parts[i].Amount.Cents, l.ColorKey, l.AmountText, l.PercentText + " du total")).ToList();
        return (slices, legend);
    }

    /// <summary>Un anneau garde les <paramref name="count"/> premières catégories et regroupe les autres ; la légende les détaille toutes.</summary>
    public static (IReadOnlyList<ChartSlice> Slices, IReadOnlyList<ShareItem> Legend) Donut(
        IReadOnlyList<CategoryShare> shares, IReadOnlyDictionary<long, Category> categories, int count)
    {
        var legend = shares.Select((s, rank) => new ShareItem(
                CategoryLooks.Name(s.CategoryId, categories),
                MoneyFormatter.Format(s.Amount),
                s.PercentTenths is { } tenths ? PercentFormatter.FormatTenths(tenths) : "—",
                s.PercentTenths is { } value ? Math.Clamp(value / 10.0, 0, 100) : 0,
                CategoryLooks.ChartColor(s.CategoryId, categories, rank),
                CategoryLooks.For(s.CategoryId, categories).IconKind))
            .ToList();
        var groups = Statistics.Group(shares, count);
        var slices = groups.Top.Select((s, rank) => new ChartSlice(
                legend[rank].Name, s.Amount.Cents, legend[rank].ColorKey, legend[rank].AmountText, legend[rank].PercentText + " du total"))
            .ToList();
        if (groups.OthersCount > 0)
        {
            slices.Add(new ChartSlice(
                $"Autres ({groups.OthersCount} catégories)", groups.Others.Cents, "gray", MoneyFormatter.Format(groups.Others),
                groups.OthersPercentTenths is { } tenths ? PercentFormatter.FormatTenths(tenths) + " du total" : null));
        }

        return (slices, legend);
    }

    /// <summary>Libellé court d'une période sur l'axe : « lun. 2 », « 02/11 » (semaine), « nov. 26 », « 2026 ».</summary>
    public static string ShortLabel(ChartGranularity granularity, DatePeriod period) => granularity switch
    {
        ChartGranularity.Day => period.Start.ToString("ddd d", French),
        ChartGranularity.Week => period.Start.ToString("dd/MM", French),
        ChartGranularity.Month => FrenchDate.ShortMonth(period.Start),
        _ => period.Start.Year.ToString(French),
    };

    /// <summary>Titre d'une période : « Lundi 2 novembre 2026 », « Semaine du 2 au 8 novembre 2026 », « Novembre 2026 », « Année 2026 ».</summary>
    public static string Title(ChartGranularity granularity, DatePeriod period) => granularity switch
    {
        ChartGranularity.Day => Capitalize(period.Start.ToString("dddd d MMMM yyyy", French)),
        ChartGranularity.Week => "Semaine " + FrenchDate.Range(period.Start, period.End),
        ChartGranularity.Month => FrenchDate.MonthYearTitle(period.Start),
        _ => "Année " + period.Start.Year.ToString(French),
    };

    private static string Capitalize(string text) => text.Length == 0 ? text : char.ToUpper(text[0], French) + text[1..];

    /// <summary>Courbe d'un solde : trait plein pour le réel, pointillés pour la projection, reliés à la dernière période réelle.</summary>
    public static IReadOnlyList<ChartSeries> ProjectedLine(IReadOnlyList<SavingsProjectionPoint> points, string name, string colorKey)
    {
        var texts = points.Select(p => MoneyFormatter.Format(p.Total)).ToList();
        var lastReal = points.Select((p, i) => (p, i)).LastOrDefault(x => !x.p.IsProjected, (null!, -1)).i;
        var series = new List<ChartSeries>();
        if (lastReal >= 0)
            series.Add(new ChartSeries(name, colorKey, points.Select((p, i) => i <= lastReal ? (double?)p.Total.Cents / 100 : null).ToList(), texts, Area: true));
        if (points.Any(p => p.IsProjected))
        {
            series.Add(new ChartSeries(name, colorKey,
                points.Select((p, i) => p.IsProjected || i == lastReal ? (double?)p.Total.Cents / 100 : null).ToList(), texts, Dashed: true));
        }

        return series;
    }
}
