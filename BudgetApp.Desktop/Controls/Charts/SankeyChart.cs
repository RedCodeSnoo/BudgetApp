using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Diagramme de flux de l'argent (type « Sankey ») : à gauche d'où vient l'argent, au centre le total, à droite où il va. L'épaisseur de chaque
/// ruban est proportionnelle au montant ; chaque nœud écrit son nom, son montant et sa part (<see cref="ChartSlice.Detail"/>). Au survol d'un
/// nœud, ses rubans sont mis en avant et une infobulle écrit le détail.
/// </summary>
public sealed class SankeyChart : ChartBase
{
    private const double NodeWidth = 14;
    private const double Gap = 8;
    private const double MinSlot = 30;
    private const double TopMargin = 44;

    public static readonly StyledProperty<IReadOnlyList<ChartSlice>?> SourcesProperty =
        AvaloniaProperty.Register<SankeyChart, IReadOnlyList<ChartSlice>?>(nameof(Sources));

    public static readonly StyledProperty<IReadOnlyList<ChartSlice>?> UsesProperty =
        AvaloniaProperty.Register<SankeyChart, IReadOnlyList<ChartSlice>?>(nameof(Uses));

    public static readonly StyledProperty<string?> CenterTitleProperty =
        AvaloniaProperty.Register<SankeyChart, string?>(nameof(CenterTitle));

    public static readonly StyledProperty<string?> CenterValueProperty =
        AvaloniaProperty.Register<SankeyChart, string?>(nameof(CenterValue));

    static SankeyChart()
    {
        AffectsRender<SankeyChart>(SourcesProperty, UsesProperty, CenterTitleProperty, CenterValueProperty);
    }

    public IReadOnlyList<ChartSlice>? Sources
    {
        get => GetValue(SourcesProperty);
        set => SetValue(SourcesProperty, value);
    }

    public IReadOnlyList<ChartSlice>? Uses
    {
        get => GetValue(UsesProperty);
        set => SetValue(UsesProperty, value);
    }

    public string? CenterTitle
    {
        get => GetValue(CenterTitleProperty);
        set => SetValue(CenterTitleProperty, value);
    }

    public string? CenterValue
    {
        get => GetValue(CenterValueProperty);
        set => SetValue(CenterValueProperty, value);
    }

    private sealed record Node(ChartSlice Slice, Rect Box, Rect HitArea);

    public override void Render(DrawingContext context)
    {
        var sources = (Sources ?? []).Where(s => s.Value > 0).ToList();
        var uses = (Uses ?? []).Where(s => s.Value > 0).ToList();
        if (sources.Count == 0 || uses.Count == 0 || Bounds.Width < 300 || Bounds.Height < 120)
            return;

        var total = Math.Max(sources.Sum(s => s.Value), uses.Sum(s => s.Value));
        var height = Bounds.Height - TopMargin;
        var labelWidth = Math.Min(230, Bounds.Width * 0.27);
        var leftX = labelWidth + 10;
        var rightX = Bounds.Width - labelWidth - 10 - NodeWidth;
        var centerX = (leftX + rightX) / 2;

        var scale = Scale(sources, uses, total, height);
        var left = Layout(sources, leftX, scale, height, rightAligned: true);
        var right = Layout(uses, rightX, scale, height, rightAligned: false);
        var centerHeight = total * scale;
        var center = new Rect(centerX, TopMargin + (height - centerHeight) / 2, NodeWidth, centerHeight);

        var hovered = Hover is { } p ? left.Concat(right).FirstOrDefault(n => n.HitArea.Contains(p)) : null;
        var hoveringCenter = Hover is { } c && center.Inflate(new Thickness(10, 0)).Contains(c);

        // Rubans : de chaque source vers sa tranche du centre, puis de la tranche du centre vers chaque destination.
        var offset = center.Top;
        foreach (var node in left)
        {
            var bandHeight = node.Slice.Value * scale;
            DrawBand(context, node.Box.Right, node.Box.Top + (node.Box.Height - bandHeight) / 2, center.Left, offset, bandHeight,
                Brush(node.Slice.ColorKey), Emphasis(node, hovered, hoveringCenter));
            offset += bandHeight;
        }

        offset = center.Top;
        foreach (var node in right)
        {
            var bandHeight = node.Slice.Value * scale;
            DrawBand(context, center.Right, offset, node.Box.Left, node.Box.Top + (node.Box.Height - bandHeight) / 2, bandHeight,
                Brush(node.Slice.ColorKey), Emphasis(node, hovered, hoveringCenter));
            offset += bandHeight;
        }

        foreach (var node in left.Concat(right))
            context.DrawRectangle(Brush(node.Slice.ColorKey), null, node.Box, 4, 4);
        context.DrawRectangle(Brush("AccentBrush"), null, center, 4, 4);

        foreach (var node in left)
            DrawLabel(context, node, rightAligned: true);
        foreach (var node in right)
            DrawLabel(context, node, rightAligned: false);

        var title = Text(CenterTitle ?? string.Empty, 12, Brush("TextSecondaryBrush"));
        var value = Text(CenterValue ?? string.Empty, 15, Brush("TextPrimaryBrush"), bold: true);
        context.DrawText(title, new Point(center.Center.X - title.Width / 2, 0));
        context.DrawText(value, new Point(center.Center.X - value.Width / 2, title.Height + 2));

        if (hovered is not null && Hover is { } point)
        {
            var lines = new List<(IBrush?, string)> { (Brush(hovered.Slice.ColorKey), hovered.Slice.ValueText) };
            if (hovered.Slice.Detail is { } detail)
                lines.Add((null, detail));
            DrawTooltip(context, point, hovered.Slice.Label, lines);
        }
    }

    private static double Emphasis(Node node, Node? hovered, bool hoveringCenter) =>
        hoveringCenter ? 0.5 : hovered is null ? 0.32 : ReferenceEquals(node, hovered) ? 0.62 : 0.12;

    // Échelle commune aux trois colonnes : la plus grande qui laisse à chaque nœud la place de son étiquette.
    private static double Scale(IReadOnlyList<ChartSlice> sources, IReadOnlyList<ChartSlice> uses, double total, double height)
    {
        var scale = (height - Gap * (Math.Max(sources.Count, uses.Count) - 1)) / total;
        for (var i = 0; i < 80 && (Needed(sources, scale) > height || Needed(uses, scale) > height); i++)
            scale *= 0.94;
        return Math.Max(scale, 0);
    }

    private static double Needed(IReadOnlyList<ChartSlice> slices, double scale) =>
        slices.Sum(s => Math.Max(s.Value * scale, MinSlot)) + Gap * (slices.Count - 1);

    private static List<Node> Layout(IReadOnlyList<ChartSlice> slices, double x, double scale, double height, bool rightAligned)
    {
        var needed = Needed(slices, scale);
        var y = TopMargin + Math.Max(0, (height - needed) / 2);
        var nodes = new List<Node>();
        foreach (var slice in slices)
        {
            var nodeHeight = Math.Max(2, slice.Value * scale);
            var slot = Math.Max(nodeHeight, MinSlot);
            var box = new Rect(x, y + (slot - nodeHeight) / 2, NodeWidth, nodeHeight);
            var hit = rightAligned ? new Rect(0, y, x + NodeWidth, slot) : new Rect(x, y, double.MaxValue / 4, slot);
            nodes.Add(new Node(slice, box, hit));
            y += slot + Gap;
        }

        return nodes;
    }

    private static void DrawBand(DrawingContext context, double x1, double y1, double x2, double y2, double thickness, IBrush brush, double opacity)
    {
        if (thickness <= 0)
            return;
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

    private void DrawLabel(DrawingContext context, Node node, bool rightAligned)
    {
        var name = Text(node.Slice.Label, 12.5, Brush("TextPrimaryBrush"), bold: true);
        var amount = Text(node.Slice.Detail is { } detail ? $"{node.Slice.ValueText} · {detail}" : node.Slice.ValueText, 11.5, Brush("TextSecondaryBrush"));
        var blockHeight = name.Height + amount.Height;
        var top = node.Box.Center.Y - blockHeight / 2;
        var maxWidth = Math.Min(230, Bounds.Width * 0.27) - 4;
        name.MaxTextWidth = maxWidth;
        name.Trimming = TextTrimming.CharacterEllipsis;
        name.MaxLineCount = 1;
        if (rightAligned)
        {
            context.DrawText(name, new Point(node.Box.Left - 8 - Math.Min(name.Width, maxWidth), top));
            context.DrawText(amount, new Point(node.Box.Left - 8 - amount.Width, top + name.Height));
        }
        else
        {
            context.DrawText(name, new Point(node.Box.Right + 8, top));
            context.DrawText(amount, new Point(node.Box.Right + 8, top + name.Height));
        }
    }
}
