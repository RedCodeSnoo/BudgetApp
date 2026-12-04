using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Un bloc du flux : colonne (0 à gauche), nom, montant écrit, valeur pour l'épaisseur, couleur, détail pour l'infobulle, et repère court écrit
/// dans l'étiquette (<paramref name="Badge"/> : part du total « 40,0 % », ou « ×3 » pour trois opérations de même libellé).
/// </summary>
public sealed record FlowChartNode(string Id, int Column, string Label, string ValueText, double Value, string ColorKey, string? Detail = null, string? Badge = null);

/// <summary>Un ruban entre deux blocs de colonnes voisines ; son épaisseur suit la valeur.</summary>
public sealed record FlowChartLink(string From, string To, double Value, string ColorKey);

/// <summary>
/// Flux de l'argent en plusieurs colonnes (demande de l'utilisateur du 2026-12-04, sur le modèle qu'il a fourni) : sources → total → catégories →
/// détail des opérations. Chaque bloc est une barre fine ; les rubans relient les blocs, leur épaisseur est proportionnelle au montant. Chaque bloc
/// porte une étiquette « Nom : montant  repère » : à droite de la barre pour la première et la dernière colonne (une marge est réservée à droite
/// pour que les étiquettes du détail ne recouvrent pas les rubans), à gauche pour les colonnes du milieu. Au survol, les rubans du bloc sont mis
/// en avant et une infobulle écrit le détail. Les montants viennent de Core ; ce contrôle ne fait que dessiner.
/// </summary>
public sealed class FlowTreeChart : ChartBase
{
    private const double BarWidth = 10;
    private const double Gap = 10;
    private const double MinSlot = 30;
    private const double Edge = 4;
    private const double FontSize = 12.5;

    public static readonly StyledProperty<IReadOnlyList<FlowChartNode>?> NodesProperty =
        AvaloniaProperty.Register<FlowTreeChart, IReadOnlyList<FlowChartNode>?>(nameof(Nodes));

    public static readonly StyledProperty<IReadOnlyList<FlowChartLink>?> LinksProperty =
        AvaloniaProperty.Register<FlowTreeChart, IReadOnlyList<FlowChartLink>?>(nameof(Links));

    static FlowTreeChart()
    {
        AffectsRender<FlowTreeChart>(NodesProperty, LinksProperty);
    }

    public IReadOnlyList<FlowChartNode>? Nodes
    {
        get => GetValue(NodesProperty);
        set => SetValue(NodesProperty, value);
    }

    public IReadOnlyList<FlowChartLink>? Links
    {
        get => GetValue(LinksProperty);
        set => SetValue(LinksProperty, value);
    }

    private sealed record Placed(FlowChartNode Node, Rect Box, Rect Slot);

    public override void Render(DrawingContext context)
    {
        var nodes = (Nodes ?? []).Where(n => n.Value > 0).ToList();
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var links = (Links ?? []).Where(l => l.Value > 0 && ids.Contains(l.From) && ids.Contains(l.To)).ToList();
        if (nodes.Count == 0 || Bounds.Width < 320 || Bounds.Height < 120)
            return;

        var columns = nodes.GroupBy(n => n.Column).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();
        var height = Bounds.Height - 2 * Edge;
        var scale = Scale(columns, height);

        // Marge à droite pour les étiquettes de la dernière colonne (au plus un quart de la largeur).
        var lastColumn = columns[^1];
        var rightArea = columns.Count == 1 ? 0 : Math.Min(Bounds.Width * 0.25, lastColumn.Max(n => PillWidth(n, double.MaxValue)) + 14);
        var step = columns.Count == 1 ? 0 : (Bounds.Width - 2 * Edge - BarWidth - rightArea) / (columns.Count - 1);

        var placed = new Dictionary<string, Placed>();
        for (var c = 0; c < columns.Count; c++)
        {
            var x = Edge + c * step;
            var needed = Needed(columns[c], scale);
            var y = Edge + Math.Max(0, (height - needed) / 2);
            foreach (var node in columns[c])
            {
                var nodeHeight = Math.Max(3, node.Value * scale);
                var slot = Math.Max(nodeHeight, MinSlot);
                var hit = c == columns.Count - 1 ? new Rect(x, y, BarWidth + rightArea, slot) : new Rect(Math.Max(0, x - step + BarWidth), y, step, slot);
                placed[node.Id] = new Placed(node, new Rect(x, y + (slot - nodeHeight) / 2, BarWidth, nodeHeight), hit);
                y += slot + Gap;
            }
        }

        var hovered = Hover is { } p ? placed.Values.FirstOrDefault(n => n.Box.Inflate(6).Contains(p)) ?? placed.Values.FirstOrDefault(n => n.Slot.Contains(p)) : null;

        // Rubans : les départs d'un bloc suivent l'ordre de leurs arrivées, et inversement, pour éviter les croisements.
        var outOffset = placed.Keys.ToDictionary(k => k, _ => 0.0);
        var inOffset = placed.Keys.ToDictionary(k => k, _ => 0.0);
        var order = links
            .OrderBy(l => placed[l.From].Box.Left).ThenBy(l => placed[l.From].Box.Top).ThenBy(l => placed[l.To].Box.Top)
            .ToList();
        var bands = new List<(FlowChartLink Link, double Y1, double Y2, double Thickness)>();
        foreach (var link in order)
        {
            var thickness = link.Value * scale;
            var from = placed[link.From].Box;
            var to = placed[link.To].Box;
            bands.Add((link, from.Top + outOffset[link.From], to.Top + inOffset[link.To], thickness));
            outOffset[link.From] += thickness;
            inOffset[link.To] += thickness;
        }

        foreach (var (link, y1, y2, thickness) in bands)
        {
            var connected = hovered is not null && (link.From == hovered.Node.Id || link.To == hovered.Node.Id);
            var opacity = hovered is null ? 0.5 : connected ? 0.85 : 0.12;
            DrawBand(context, placed[link.From].Box.Right, y1, placed[link.To].Box.Left, y2, Math.Max(0.8, thickness), Brush(link.ColorKey), opacity);
        }

        foreach (var item in placed.Values)
            context.DrawRectangle(Brush(item.Node.ColorKey), null, item.Box, 4, 4);

        var first = columns[0][0].Column;
        var last = lastColumn[0].Column;
        // Une colonne d'un seul bloc (le total) écrit son étiquette à droite : à gauche, elle recouvrirait celles des sources.
        var single = columns.Where(c => c.Count == 1).Select(c => c[0].Column).ToHashSet();
        foreach (var item in placed.Values)
        {
            var right = item.Node.Column == first || item.Node.Column == last || single.Contains(item.Node.Column);
            var maxWidth = item.Node.Column == last ? rightArea - 8 : step - BarWidth - 24;
            DrawLabel(context, item, right, Math.Max(60, maxWidth));
        }

        if (hovered is not null && Hover is { } point)
        {
            var lines = new List<(IBrush?, string)> { (Brush(hovered.Node.ColorKey), hovered.Node.ValueText) };
            if (hovered.Node.Detail is { } detail)
                lines.Add((null, detail));
            DrawTooltip(context, point, hovered.Node.Label, lines);
        }
    }

    private static double Needed(IReadOnlyList<FlowChartNode> column, double scale) =>
        column.Sum(n => Math.Max(Math.Max(3, n.Value * scale), MinSlot)) + Gap * (column.Count - 1);

    // Échelle commune : la plus grande qui laisse chaque colonne tenir dans la hauteur, chaque bloc gardant la place de son étiquette.
    private static double Scale(IReadOnlyList<List<FlowChartNode>> columns, double height)
    {
        var scale = columns.Min(c => (height - Gap * (c.Count - 1)) / Math.Max(1e-9, c.Sum(n => n.Value)));
        for (var i = 0; i < 100 && columns.Any(c => Needed(c, scale) > height); i++)
        {
            var next = scale * 0.94;
            if (columns.All(c => Needed(c, next) >= Needed(c, scale)))
                break;
            scale = next;
        }

        return Math.Max(scale, 0);
    }

    private static void DrawBand(DrawingContext context, double x1, double y1, double x2, double y2, double thickness, IBrush brush, double opacity)
    {
        var middle = (x1 + x2) / 2;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(x1, y1), true);
            g.CubicBezierTo(new Point(middle, y1), new Point(middle, y2), new Point(x2, y2));
            g.LineTo(new Point(x2, y2 + thickness));
            g.CubicBezierTo(new Point(middle, y2 + thickness), new Point(middle, y1 + thickness), new Point(x1, y1 + thickness));
            g.EndFigure(true);
        }

        using (context.PushOpacity(opacity))
            context.DrawGeometry(brush, null, geometry);
    }

    private (FormattedText Name, FormattedText Value, FormattedText? Badge) Texts(FlowChartNode node, double maxWidth)
    {
        var name = Text(node.Label + " : ", FontSize, Brush("TextPrimaryBrush"));
        var value = Text(node.ValueText, FontSize, Brush("TextPrimaryBrush"), bold: true);
        var badge = node.Badge is { Length: > 0 } text ? Text(text, 11.5, Brush("TextSecondaryBrush")) : null;
        var fixedWidth = value.Width + (badge is null ? 0 : badge.Width + 8) + 18;
        if (maxWidth < double.MaxValue)
        {
            name.MaxTextWidth = Math.Max(20, maxWidth - fixedWidth);
            name.Trimming = TextTrimming.CharacterEllipsis;
            name.MaxLineCount = 1;
        }

        return (name, value, badge);
    }

    private double PillWidth(FlowChartNode node, double maxWidth)
    {
        var (name, value, badge) = Texts(node, maxWidth);
        return Math.Min(name.Width, name.MaxTextWidth) + value.Width + (badge is null ? 0 : badge.Width + 8) + 18;
    }

    // Étiquette en pastille « Nom : montant  repère », à droite ou à gauche de la barre.
    private void DrawLabel(DrawingContext context, Placed item, bool right, double maxWidth)
    {
        var (name, value, badge) = Texts(item.Node, maxWidth);
        var nameWidth = Math.Min(name.Width, name.MaxTextWidth);
        var width = nameWidth + value.Width + (badge is null ? 0 : badge.Width + 8) + 18;
        var height = Math.Max(name.Height, value.Height) + 8;
        var y = item.Box.Center.Y - height / 2;
        var x = right ? item.Box.Right + 8 : item.Box.Left - 8 - width;
        context.DrawRectangle(Brush("SurfaceBrush"), new Pen(Brush("AppBorderBrush"), 1), new Rect(x, y, width, height), 8, 8);
        context.DrawText(name, new Point(x + 9, y + 4));
        context.DrawText(value, new Point(x + 9 + nameWidth, y + 4));
        if (badge is not null)
            context.DrawText(badge, new Point(x + 9 + nameWidth + value.Width + 8, y + 4 + (value.Height - badge.Height) / 2));
    }
}
