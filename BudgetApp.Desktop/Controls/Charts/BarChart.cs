using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Graphique en barres : un groupe par libellé (mois, semaine…), une barre par série (revenus, dépenses…) ou, avec <see cref="Stacked"/>, une
/// seule barre par groupe où les séries s'empilent (dépenses par catégorie). <see cref="Overlays"/> ajoute des courbes par-dessus les barres
/// (budget, moyenne). Axe des montants gradué, légende, groupe survolé surligné avec une infobulle qui écrit chaque montant. Les séries
/// prévisionnelles sont estompées et bordées de pointillés.
/// </summary>
public sealed class BarChart : ChartBase
{
    public static readonly StyledProperty<IReadOnlyList<string>?> LabelsProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<string>?>(nameof(Labels));

    public static readonly StyledProperty<IReadOnlyList<ChartSeries>?> SeriesProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<ChartSeries>?>(nameof(Series));

    public static readonly StyledProperty<bool> StackedProperty =
        AvaloniaProperty.Register<BarChart, bool>(nameof(Stacked));

    public static readonly StyledProperty<IReadOnlyList<ChartSeries>?> OverlaysProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<ChartSeries>?>(nameof(Overlays));

    public static readonly StyledProperty<IReadOnlyList<string>?> TotalTextsProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<string>?>(nameof(TotalTexts));

    public static readonly StyledProperty<bool> ShowValuesProperty =
        AvaloniaProperty.Register<BarChart, bool>(nameof(ShowValues));

    public static readonly StyledProperty<int> HighlightIndexProperty =
        AvaloniaProperty.Register<BarChart, int>(nameof(HighlightIndex), -1);

    static BarChart()
    {
        AffectsRender<BarChart>(LabelsProperty, SeriesProperty, StackedProperty, OverlaysProperty, TotalTextsProperty, ShowValuesProperty, HighlightIndexProperty);
    }

    /// <summary>Écrit le montant (court) au-dessus de chaque barre, en mode groupé.</summary>
    public bool ShowValues
    {
        get => GetValue(ShowValuesProperty);
        set => SetValue(ShowValuesProperty, value);
    }

    /// <summary>Groupe mis en valeur (le mois choisi), ou −1.</summary>
    public int HighlightIndex
    {
        get => GetValue(HighlightIndexProperty);
        set => SetValue(HighlightIndexProperty, value);
    }

    public IReadOnlyList<string>? Labels
    {
        get => GetValue(LabelsProperty);
        set => SetValue(LabelsProperty, value);
    }

    public IReadOnlyList<ChartSeries>? Series
    {
        get => GetValue(SeriesProperty);
        set => SetValue(SeriesProperty, value);
    }

    /// <summary>Vrai : les séries s'empilent dans une seule barre par groupe (valeurs positives).</summary>
    public bool Stacked
    {
        get => GetValue(StackedProperty);
        set => SetValue(StackedProperty, value);
    }

    /// <summary>Courbes dessinées par-dessus les barres (une valeur par libellé ; pointillés pour une série <see cref="ChartSeries.Dashed"/>).</summary>
    public IReadOnlyList<ChartSeries>? Overlays
    {
        get => GetValue(OverlaysProperty);
        set => SetValue(OverlaysProperty, value);
    }

    /// <summary>Total écrit dans l'infobulle de chaque groupe (barres empilées).</summary>
    public IReadOnlyList<string>? TotalTexts
    {
        get => GetValue(TotalTextsProperty);
        set => SetValue(TotalTextsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var labels = Labels ?? [];
        var series = Series ?? [];
        var overlays = Overlays ?? [];
        if (labels.Count == 0 || series.Count + overlays.Count == 0 || Bounds.Width < 60 || Bounds.Height < 60)
            return;

        var legendHeight = DrawLegend(context, [.. series, .. overlays], 0, overlays);
        var stacked = Stacked;
        // Empilées : les valeurs positives s'empilent au-dessus de zéro, les négatives en dessous (revenus en haut, dépenses en bas).
        var barValues = stacked
            ? Enumerable.Range(0, labels.Count).SelectMany(i => new[]
            {
                series.Sum(s => i < s.Values.Count ? Math.Max(0, s.Values[i] ?? 0) : 0),
                series.Sum(s => i < s.Values.Count ? Math.Min(0, s.Values[i] ?? 0) : 0),
            })
            : series.SelectMany(s => s.Values).Where(v => v is not null).Select(v => v!.Value);
        var (min, max, step) = NiceScale(barValues.Concat(overlays.SelectMany(s => s.Values).Where(v => v is not null).Select(v => v!.Value)));
        var axisWidth = Enumerable.Range(0, (int)Math.Round((max - min) / step) + 1)
            .Max(i => Text(AxisText(min + i * step), 11, Brush("TextSecondaryBrush")).Width) + 10;
        var plot = new Rect(axisWidth, legendHeight + 6, Bounds.Width - axisWidth, Bounds.Height - legendHeight - 6 - 24);
        if (plot.Height < 20)
            return;
        double Y(double v) => plot.Bottom - (v - min) / (max - min) * plot.Height;

        var grid = new Pen(Brush("GridLineBrush"), 1);
        for (var v = min; v <= max + step / 2; v += step)
        {
            var y = Y(v);
            context.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = Text(AxisText(v), 11, Brush("TextSecondaryBrush"));
            context.DrawText(t, new Point(axisWidth - 10 - t.Width, y - t.Height / 2));
        }

        var groupWidth = plot.Width / labels.Count;
        var hovered = Hover is { } h && plot.Contains(h) ? (int)((h.X - plot.Left) / groupWidth) : -1;
        if (hovered >= labels.Count)
            hovered = -1;
        if (HighlightIndex >= 0 && HighlightIndex < labels.Count)
            context.DrawRectangle(Brush("AccentSoftBrush"), null, new Rect(plot.Left + HighlightIndex * groupWidth + 1, plot.Top, groupWidth - 2, plot.Height), 8, 8);
        if (hovered >= 0)
            context.DrawRectangle(Brush("NavHoverBrush"), null, new Rect(plot.Left + hovered * groupWidth + 2, plot.Top, groupWidth - 4, plot.Height), 8, 8);

        var zero = Y(0);
        if (stacked)
            DrawStacked(context, labels.Count, series, groupWidth, plot, Y);
        else
            DrawGrouped(context, labels.Count, series, groupWidth, plot, Y, zero);

        var everyOther = groupWidth < 46 ? (int)Math.Ceiling(46 / groupWidth) : 1;
        for (var i = 0; i < labels.Count; i += everyOther)
        {
            var label = Text(labels[i], 11, Brush(i == HighlightIndex ? "TextPrimaryBrush" : "TextSecondaryBrush"));
            context.DrawText(label, new Point(plot.Left + i * groupWidth + groupWidth / 2 - label.Width / 2, plot.Bottom + 6));
        }

        context.DrawLine(new Pen(Brush("AppBorderBrush"), 1), new Point(plot.Left, zero), new Point(plot.Right, zero));

        foreach (var overlay in overlays)
            DrawOverlay(context, overlay, groupWidth, plot, Y);

        if (hovered >= 0 && Hover is { } point)
        {
            var lines = new List<(IBrush?, string)>();
            // Empilées : la série du haut de la barre est listée en premier, comme à l'écran.
            foreach (var s in stacked ? series.Reverse() : series)
            {
                if (hovered < s.ValueTexts.Count && (!stacked || (hovered < s.Values.Count && s.Values[hovered] is { } v && v != 0)))
                    lines.Add((Brush(s.ColorKey), $"{s.Name}{(s.IsDashedAt(hovered) ? " (prévision)" : string.Empty)} : {s.ValueTexts[hovered]}"));
            }

            if (TotalTexts is { } totals && hovered < totals.Count)
                lines.Add((null, "Total : " + totals[hovered]));
            foreach (var s in overlays.Where(s => hovered < s.ValueTexts.Count && hovered < s.Values.Count && s.Values[hovered] is not null))
                lines.Add((Brush(s.ColorKey), $"{s.Name} : {s.ValueTexts[hovered]}"));
            DrawTooltip(context, point, labels[hovered], lines);
        }
    }

    private void DrawGrouped(DrawingContext context, int count, IReadOnlyList<ChartSeries> series, double groupWidth, Rect plot, Func<double, double> y, double zero)
    {
        if (series.Count == 0)
            return;
        // Une seule série (un solde par mois) : des barres plus larges ; plusieurs séries côte à côte : 26 pixels au plus chacune.
        var barWidth = Math.Min(series.Count == 1 ? 56 : 26, groupWidth * 0.72 / series.Count);
        for (var i = 0; i < count; i++)
        {
            var groupLeft = plot.Left + i * groupWidth + (groupWidth - barWidth * series.Count - 4 * (series.Count - 1)) / 2;
            for (var s = 0; s < series.Count; s++)
            {
                if (i >= series[s].Values.Count || series[s].Values[i] is not { } value)
                    continue;
                var top = Math.Min(y(value), zero);
                var height = Math.Max(1.5, Math.Abs(y(value) - zero));
                var bar = new Rect(groupLeft + s * (barWidth + 4), top, barWidth, height);
                DrawBar(context, bar, series[s], 5, series[s].IsDashedAt(i));
                if (ShowValues && value != 0)
                {
                    var text = Text(CompactText(value), 10, Brush("TextSecondaryBrush"));
                    var textY = value >= 0 ? bar.Top - text.Height - 2 : bar.Bottom + 2;
                    context.DrawText(text, new Point(bar.Center.X - text.Width / 2, textY));
                }
            }
        }
    }

    private void DrawStacked(DrawingContext context, int count, IReadOnlyList<ChartSeries> series, double groupWidth, Rect plot, Func<double, double> y)
    {
        var barWidth = Math.Min(44, groupWidth * 0.55);
        var separator = new Pen(Brush("SurfaceBrush"), 1.5);
        for (var i = 0; i < count; i++)
        {
            var left = plot.Left + i * groupWidth + (groupWidth - barWidth) / 2;
            foreach (var positive in new[] { true, false })
            {
                double edge = 0;
                var segments = new List<(Rect Rect, ChartSeries Series)>();
                foreach (var s in series)
                {
                    if (i >= s.Values.Count || s.Values[i] is not { } value || (positive ? value <= 0 : value >= 0))
                        continue;
                    var next = edge + value;
                    var top = Math.Min(y(next), y(edge));
                    segments.Add((new Rect(left, top, barWidth, Math.Max(1, Math.Abs(y(next) - y(edge)))), s));
                    edge = next;
                }

                if (segments.Count == 0)
                    continue;
                // Une seule forme arrondie du côté opposé à zéro, découpée ensuite en segments colorés.
                var whole = new Rect(left, Math.Min(y(edge), y(0)), barWidth, Math.Abs(y(0) - y(edge)));
                var clip = positive ? new RoundedRect(whole, 6, 6, 0, 0) : new RoundedRect(whole, 0, 0, 6, 6);
                using (context.PushClip(clip))
                {
                    foreach (var (rect, s) in segments)
                        DrawBar(context, rect, s, 0, s.IsDashedAt(i));
                    foreach (var (rect, _) in segments.Take(segments.Count - 1))
                        context.DrawLine(separator, positive ? rect.TopLeft : rect.BottomLeft, positive ? rect.TopRight : rect.BottomRight);
                }
            }
        }
    }

    private void DrawBar(DrawingContext context, Rect rect, ChartSeries series, double radius, bool dashed)
    {
        var brush = Brush(series.ColorKey);
        if (dashed)
        {
            using (context.PushOpacity(0.35))
                context.DrawRectangle(brush, null, rect, radius, radius);
            context.DrawRectangle(null, new Pen(brush, 1.5, new DashStyle([3, 2], 0)), rect, radius, radius);
        }
        else
        {
            context.DrawRectangle(brush, null, rect, radius, radius);
        }
    }

    private void DrawOverlay(DrawingContext context, ChartSeries overlay, double groupWidth, Rect plot, Func<double, double> y)
    {
        var brush = Brush(overlay.ColorKey);
        var pen = overlay.Dashed
            ? new Pen(brush, 2, new DashStyle([4, 3], 0), PenLineCap.Round)
            : new Pen(brush, 2.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var points = new List<Point>();
        for (var i = 0; i < overlay.Values.Count; i++)
        {
            if (overlay.Values[i] is not { } value)
            {
                DrawPolyline(context, pen, points);
                points.Clear();
                continue;
            }

            points.Add(new Point(plot.Left + i * groupWidth + groupWidth / 2, y(value)));
        }

        DrawPolyline(context, pen, points);
        if (!overlay.Dashed)
        {
            for (var i = 0; i < overlay.Values.Count; i++)
            {
                if (overlay.Values[i] is { } value)
                    context.DrawEllipse(Brush("SurfaceBrush"), new Pen(brush, 2), new Point(plot.Left + i * groupWidth + groupWidth / 2, y(value)), 4, 4);
            }
        }
    }

    private static void DrawPolyline(DrawingContext context, IPen pen, IReadOnlyList<Point> points)
    {
        if (points.Count == 1)
            context.DrawLine(pen, points[0] - new Point(8, 0), points[0] + new Point(8, 0));
        for (var i = 1; i < points.Count; i++)
            context.DrawLine(pen, points[i - 1], points[i]);
    }
}
