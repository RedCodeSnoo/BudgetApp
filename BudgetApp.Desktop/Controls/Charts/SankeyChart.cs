using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Diagramme de flux de l'argent (type « Sankey ») : à gauche d'où vient l'argent, au centre le total, à droite où il va. L'épaisseur de chaque
/// ruban est proportionnelle au montant ; les rubans passent en dégradé de la couleur de la source à celle de la destination. À droite, les
/// destinations peuvent former deux groupes titrés (<see cref="UsesGroupBreak"/> : dépenses, puis épargne et reste). Chaque bloc écrit son nom,
/// son montant et sa part ; au survol, ses rubans sont mis en avant et une infobulle écrit le détail.
/// </summary>
public sealed class SankeyChart : ChartBase
{
    private const double NodeWidth = 16;
    private const double CenterWidth = 26;
    private const double Gap = 10;
    private const double GroupGap = 30;
    private const double PreferredSlot = 34;
    private const double TopMargin = 56;

    public static readonly StyledProperty<IReadOnlyList<ChartSlice>?> SourcesProperty =
        AvaloniaProperty.Register<SankeyChart, IReadOnlyList<ChartSlice>?>(nameof(Sources));

    public static readonly StyledProperty<IReadOnlyList<ChartSlice>?> UsesProperty =
        AvaloniaProperty.Register<SankeyChart, IReadOnlyList<ChartSlice>?>(nameof(Uses));

    public static readonly StyledProperty<string?> CenterTitleProperty =
        AvaloniaProperty.Register<SankeyChart, string?>(nameof(CenterTitle));

    public static readonly StyledProperty<string?> CenterValueProperty =
        AvaloniaProperty.Register<SankeyChart, string?>(nameof(CenterValue));

    public static readonly StyledProperty<int> UsesGroupBreakProperty =
        AvaloniaProperty.Register<SankeyChart, int>(nameof(UsesGroupBreak), -1);

    public static readonly StyledProperty<string?> FirstGroupTitleProperty =
        AvaloniaProperty.Register<SankeyChart, string?>(nameof(FirstGroupTitle));

    public static readonly StyledProperty<string?> SecondGroupTitleProperty =
        AvaloniaProperty.Register<SankeyChart, string?>(nameof(SecondGroupTitle));

    public static readonly StyledProperty<string?> SourcesTitleProperty =
        AvaloniaProperty.Register<SankeyChart, string?>(nameof(SourcesTitle));

    static SankeyChart()
    {
        AffectsRender<SankeyChart>(SourcesProperty, UsesProperty, CenterTitleProperty, CenterValueProperty, UsesGroupBreakProperty,
            FirstGroupTitleProperty, SecondGroupTitleProperty, SourcesTitleProperty);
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

    /// <summary>Index, dans <see cref="Uses"/>, de la première destination du second groupe (-1 : un seul groupe).</summary>
    public int UsesGroupBreak
    {
        get => GetValue(UsesGroupBreakProperty);
        set => SetValue(UsesGroupBreakProperty, value);
    }

    public string? FirstGroupTitle
    {
        get => GetValue(FirstGroupTitleProperty);
        set => SetValue(FirstGroupTitleProperty, value);
    }

    public string? SecondGroupTitle
    {
        get => GetValue(SecondGroupTitleProperty);
        set => SetValue(SecondGroupTitleProperty, value);
    }

    public string? SourcesTitle
    {
        get => GetValue(SourcesTitleProperty);
        set => SetValue(SourcesTitleProperty, value);
    }

    private sealed record Node(ChartSlice Slice, Rect Box, Rect HitArea);

    // Place minimale d'un bloc et de son étiquette ; réduite quand les blocs sont nombreux, pour que les rubans gardent une épaisseur lisible.
    private double _minSlot = PreferredSlot;

    public override void Render(DrawingContext context)
    {
        var sources = (Sources ?? []).Where(s => s.Value > 0).ToList();
        var allUses = Uses ?? [];
        var breakAt = UsesGroupBreak < 0 ? -1 : allUses.Take(UsesGroupBreak).Count(u => u.Value > 0);
        var uses = allUses.Where(s => s.Value > 0).ToList();
        if (breakAt <= 0 || breakAt >= uses.Count)
            breakAt = -1;
        if (sources.Count == 0 || uses.Count == 0 || Bounds.Width < 320 || Bounds.Height < 140)
            return;

        var total = Math.Max(sources.Sum(s => s.Value), uses.Sum(s => s.Value));
        var height = Bounds.Height - TopMargin;
        var labelWidth = Math.Min(240, Bounds.Width * 0.26);
        var leftX = labelWidth + 14;
        var rightX = Bounds.Width - labelWidth - 14 - NodeWidth;
        var centerX = (leftX + NodeWidth + rightX) / 2 - CenterWidth / 2;

        var crowded = Math.Max(sources.Count, uses.Count);
        _minSlot = Math.Min(PreferredSlot, (height * 0.55 - Gap * (crowded - 1) - (breakAt > 0 ? GroupGap : 0)) / crowded);
        _minSlot = Math.Max(_minSlot, 26);
        var scale = Scale(sources, uses, total, height, breakAt);
        var left = Layout(sources, leftX, scale, height, rightAligned: true, -1);
        var right = Layout(uses, rightX, scale, height, rightAligned: false, breakAt);
        var centerHeight = total * scale;
        var center = new Rect(centerX, TopMargin + (height - centerHeight) / 2, CenterWidth, centerHeight);

        var hovered = Hover is { } p ? left.Concat(right).FirstOrDefault(n => n.HitArea.Contains(p)) : null;
        var hoveringCenter = Hover is { } c && center.Inflate(new Thickness(12, 0)).Contains(c);

        // Rubans en dégradé : de chaque source vers sa tranche du centre, puis de la tranche du centre vers chaque destination.
        var accent = ColorOf(Brush("AccentBrush"));
        var offset = center.Top;
        foreach (var node in left)
        {
            var band = node.Slice.Value * scale;
            DrawBand(context, node.Box.Right, node.Box.Top + (node.Box.Height - band) / 2, center.Left, offset, band,
                ColorOf(Brush(node.Slice.ColorKey)), accent, Emphasis(node, hovered, hoveringCenter));
            offset += band;
        }

        offset = center.Top;
        foreach (var node in right)
        {
            var band = node.Slice.Value * scale;
            DrawBand(context, center.Right, offset, node.Box.Left, node.Box.Top + (node.Box.Height - band) / 2, band,
                accent, ColorOf(Brush(node.Slice.ColorKey)), Emphasis(node, hovered, hoveringCenter));
            offset += band;
        }

        foreach (var node in left.Concat(right))
            DrawNode(context, node.Box, Brush(node.Slice.ColorKey), ReferenceEquals(node, hovered));
        context.DrawRectangle(Brush("AccentGradientBrush"), null, center, 8, 8,
            new BoxShadows(new BoxShadow { Blur = 18, Color = Color.FromArgb(0x55, accent.R, accent.G, accent.B) }));

        foreach (var node in left)
            DrawLabel(context, node, rightAligned: true, labelWidth);
        foreach (var node in right)
            DrawLabel(context, node, rightAligned: false, labelWidth);

        // Titres : total au-dessus du centre, groupes au-dessus des colonnes.
        var title = Text(CenterTitle ?? string.Empty, 12, Brush("TextSecondaryBrush"));
        var value = Text(CenterValue ?? string.Empty, 17, Brush("TextPrimaryBrush"), bold: true);
        context.DrawText(title, new Point(center.Center.X - title.Width / 2, 2));
        context.DrawText(value, new Point(center.Center.X - value.Width / 2, title.Height + 4));
        DrawGroupTitle(context, SourcesTitle, left[0].Box.Right, left[0].HitArea.Top, alignRight: true);
        DrawGroupTitle(context, FirstGroupTitle, right[0].Box.Left, right[0].HitArea.Top, alignRight: false);
        if (breakAt > 0)
            DrawGroupTitle(context, SecondGroupTitle, right[breakAt].Box.Left, right[breakAt].HitArea.Top, alignRight: false);

        if (hovered is not null && Hover is { } point)
        {
            var lines = new List<(IBrush?, string)> { (Brush(hovered.Slice.ColorKey), hovered.Slice.ValueText) };
            if (hovered.Slice.Detail is { } detail)
                lines.Add((null, detail));
            DrawTooltip(context, point, hovered.Slice.Label, lines);
        }
    }

    private static double Emphasis(Node node, Node? hovered, bool hoveringCenter) =>
        hoveringCenter ? 0.62 : hovered is null ? 0.42 : ReferenceEquals(node, hovered) ? 0.8 : 0.12;

    // Échelle commune aux trois colonnes : la plus grande qui laisse à chaque bloc la place de son étiquette.
    private double Scale(IReadOnlyList<ChartSlice> sources, IReadOnlyList<ChartSlice> uses, double total, double height, int breakAt)
    {
        var scale = (height - Gap * (Math.Max(sources.Count, uses.Count) - 1) - (breakAt > 0 ? GroupGap : 0)) / total;
        for (var i = 0; i < 80 && (Needed(sources, scale, -1) > height || Needed(uses, scale, breakAt) > height); i++)
        {
            var next = scale * 0.94;
            // Si réduire encore ne libère plus de place (tous les blocs sont à leur taille minimale), on garde l'échelle.
            if (Needed(uses, next, breakAt) >= Needed(uses, scale, breakAt) && Needed(sources, next, -1) >= Needed(sources, scale, -1))
                break;
            scale = next;
        }
        return Math.Max(scale, 0);
    }

    private double Needed(IReadOnlyList<ChartSlice> slices, double scale, int breakAt) =>
        slices.Sum(s => Math.Max(s.Value * scale, _minSlot)) + Gap * (slices.Count - 1) + (breakAt > 0 ? GroupGap : 0);

    private List<Node> Layout(IReadOnlyList<ChartSlice> slices, double x, double scale, double height, bool rightAligned, int breakAt)
    {
        var needed = Needed(slices, scale, breakAt);
        var y = TopMargin + Math.Max(0, (height - needed) / 2);
        var nodes = new List<Node>();
        for (var i = 0; i < slices.Count; i++)
        {
            if (i == breakAt)
                y += GroupGap;
            var slice = slices[i];
            var nodeHeight = Math.Max(3, slice.Value * scale);
            var slot = Math.Max(nodeHeight, _minSlot);
            var box = new Rect(x, y + (slot - nodeHeight) / 2, NodeWidth, nodeHeight);
            var hit = rightAligned ? new Rect(0, y, x + NodeWidth, slot) : new Rect(x, y, double.MaxValue / 4, slot);
            nodes.Add(new Node(slice, box, hit));
            y += slot + Gap;
        }

        return nodes;
    }

    private static void DrawBand(DrawingContext context, double x1, double y1, double x2, double y2, double thickness, Color from, Color to, double opacity)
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

        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(x1, 0, RelativeUnit.Absolute),
            EndPoint = new RelativePoint(x2, 0, RelativeUnit.Absolute),
            GradientStops = { new GradientStop(from, 0), new GradientStop(to, 1) },
            Opacity = opacity,
        };
        context.DrawGeometry(brush, null, geometry);
    }

    private static void DrawNode(DrawingContext context, Rect box, IBrush brush, bool hovered)
    {
        var color = ColorOf(brush);
        context.DrawRectangle(brush, null, box, 5, 5,
            new BoxShadows(new BoxShadow { Blur = hovered ? 16 : 8, Color = Color.FromArgb(hovered ? (byte)0x90 : (byte)0x50, color.R, color.G, color.B) }));
    }

    private void DrawGroupTitle(DrawingContext context, string? title, double x, double slotTop, bool alignRight)
    {
        if (string.IsNullOrEmpty(title))
            return;
        var text = Text(title.ToUpperInvariant(), 10.5, Brush("TextSecondaryBrush"), bold: true);
        var top = slotTop - text.Height - 6;
        context.DrawText(text, new Point(alignRight ? x - text.Width : x, top));
    }

    private void DrawLabel(DrawingContext context, Node node, bool rightAligned, double labelWidth)
    {
        var maxWidth = labelWidth - 12;
        var name = Text(node.Slice.Label, 13, Brush("TextPrimaryBrush"), bold: true);
        name.MaxTextWidth = maxWidth;
        name.Trimming = TextTrimming.CharacterEllipsis;
        name.MaxLineCount = 1;
        var amount = Text(node.Slice.ValueText, 12.5, Brush(node.Slice.ColorKey), bold: true);
        var share = node.Slice.Detail is { } detail ? Text(detail, 11, Brush("TextSecondaryBrush")) : null;
        var lineHeight = Math.Max(amount.Height, share?.Height ?? 0);
        var top = node.Box.Center.Y - (name.Height + lineHeight) / 2;
        var nameWidth = Math.Min(name.Width, maxWidth);
        var secondWidth = amount.Width + (share is null ? 0 : share.Width + 8);
        if (rightAligned)
        {
            var edge = node.Box.Left - 10;
            context.DrawText(name, new Point(edge - nameWidth, top));
            context.DrawText(amount, new Point(edge - secondWidth, top + name.Height));
            if (share is not null)
                context.DrawText(share, new Point(edge - share.Width, top + name.Height + (amount.Height - share.Height) / 2));
        }
        else
        {
            var edge = node.Box.Right + 10;
            context.DrawText(name, new Point(edge, top));
            context.DrawText(amount, new Point(edge, top + name.Height));
            if (share is not null)
                context.DrawText(share, new Point(edge + amount.Width + 8, top + name.Height + (amount.Height - share.Height) / 2));
        }
    }
}
