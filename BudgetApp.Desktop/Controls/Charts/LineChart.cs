using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Graphique en courbes : une courbe par série, surface en dégradé sous la courbe (option), série prévisionnelle en pointillés, axe des montants
/// gradué, légende ; au survol, un repère vertical, les points de chaque série et une infobulle qui écrit les montants.
/// </summary>
public sealed class LineChart : ChartBase
{
    public static readonly StyledProperty<IReadOnlyList<string>?> LabelsProperty =
        AvaloniaProperty.Register<LineChart, IReadOnlyList<string>?>(nameof(Labels));

    public static readonly StyledProperty<IReadOnlyList<ChartSeries>?> SeriesProperty =
        AvaloniaProperty.Register<LineChart, IReadOnlyList<ChartSeries>?>(nameof(Series));

    public static readonly StyledProperty<bool> IncludeZeroProperty =
        AvaloniaProperty.Register<LineChart, bool>(nameof(IncludeZero), true);

    static LineChart()
    {
        AffectsRender<LineChart>(LabelsProperty, SeriesProperty, IncludeZeroProperty);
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

    /// <summary>Faux : l'axe s'ajuste aux valeurs (utile pour un solde qui varie peu autour d'un montant élevé).</summary>
    public bool IncludeZero
    {
        get => GetValue(IncludeZeroProperty);
        set => SetValue(IncludeZeroProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var labels = Labels ?? [];
        var series = Series ?? [];
        if (labels.Count == 0 || series.Count == 0 || Bounds.Width < 60 || Bounds.Height < 60)
            return;

        var legendHeight = DrawLegend(context, series, 0);
        var values = series.SelectMany(s => s.Values).Where(v => v is not null).Select(v => v!.Value).ToList();
        var (min, max, step) = NiceScale(values);
        if (!IncludeZero && values.Count > 0)
        {
            var low = values.Min();
            var high = values.Max();
            var padding = Math.Max((high - low) * 0.15, Math.Abs(high) * 0.02 + 1);
            (min, max, step) = NiceScale([low - padding, high + padding]);
            if (low - padding > 0)
                min = Math.Floor((low - padding) / step) * step;
        }

        var axisWidth = Enumerable.Range(0, (int)Math.Round((max - min) / step) + 1)
            .Max(i => Text(AxisText(min + i * step), 11, Brush("TextSecondaryBrush")).Width) + 10;
        var plot = new Rect(axisWidth + 6, legendHeight + 8, Bounds.Width - axisWidth - 14, Bounds.Height - legendHeight - 8 - 24);
        double Y(double v) => plot.Bottom - (v - min) / (max - min) * plot.Height;
        double X(int i) => labels.Count == 1 ? plot.Left + plot.Width / 2 : plot.Left + i * plot.Width / (labels.Count - 1);

        var grid = new Pen(Brush("GridLineBrush"), 1);
        for (var v = min; v <= max + step / 2; v += step)
        {
            var y = Y(v);
            context.DrawLine(grid, new Point(plot.Left, y), new Point(plot.Right, y));
            var t = Text(AxisText(v), 11, Brush("TextSecondaryBrush"));
            context.DrawText(t, new Point(axisWidth - 4 - t.Width, y - t.Height / 2));
        }

        if (min < 0 && max > 0)
            context.DrawLine(new Pen(Brush("AppBorderBrush"), 1.2), new Point(plot.Left, Y(0)), new Point(plot.Right, Y(0)));

        var everyOther = Math.Max(1, (int)Math.Ceiling(labels.Count / (plot.Width / 70)));
        for (var i = 0; i < labels.Count; i += everyOther)
        {
            var t = Text(labels[i], 11, Brush("TextSecondaryBrush"));
            context.DrawText(t, new Point(Math.Clamp(X(i) - t.Width / 2, plot.Left - 10, plot.Right - t.Width), plot.Bottom + 6));
        }

        foreach (var s in series)
        {
            var brush = Brush(s.ColorKey);
            var points = s.Values.Select((v, i) => v is { } value ? new Point(X(i), Y(value)) : (Point?)null).ToList();
            var segment = new List<Point>();
            void Flush()
            {
                if (segment.Count == 0)
                    return;
                if (s.Area && segment.Count > 1)
                {
                    var area = new StreamGeometry();
                    using (var g = area.Open())
                    {
                        g.BeginFigure(new Point(segment[0].X, plot.Bottom), true);
                        foreach (var pt in segment)
                            g.LineTo(pt);
                        g.LineTo(new Point(segment[^1].X, plot.Bottom));
                        g.EndFigure(true);
                    }

                    var color = ColorOf(brush);
                    var fill = new LinearGradientBrush
                    {
                        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                        GradientStops =
                        {
                            new GradientStop(Color.FromArgb(0x55, color.R, color.G, color.B), 0),
                            new GradientStop(Color.FromArgb(0x00, color.R, color.G, color.B), 1),
                        },
                    };
                    context.DrawGeometry(fill, null, area);
                }

                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    g.BeginFigure(segment[0], false);
                    foreach (var pt in segment.Skip(1))
                        g.LineTo(pt);
                    g.EndFigure(false);
                }

                context.DrawGeometry(null, new Pen(brush, 2.6, s.Dashed ? new DashStyle([2.5, 2], 0) : null, PenLineCap.Round, PenLineJoin.Round), line);
                if (segment.Count == 1)
                    context.DrawEllipse(brush, null, segment[0], 3.5, 3.5);
                segment.Clear();
            }

            foreach (var pt in points)
            {
                if (pt is { } value)
                    segment.Add(value);
                else
                    Flush();
            }

            Flush();
        }

        if (Hover is { } h && plot.Inflate(new Thickness(12, 0)).Contains(h))
        {
            var index = labels.Count == 1 ? 0 : (int)Math.Round((h.X - plot.Left) / (plot.Width / (labels.Count - 1)));
            index = Math.Clamp(index, 0, labels.Count - 1);
            context.DrawLine(new Pen(Brush("AppBorderBrush"), 1, new DashStyle([3, 3], 0)), new Point(X(index), plot.Top), new Point(X(index), plot.Bottom));
            var lines = new List<(IBrush?, string)>();
            foreach (var s in series)
            {
                if (index >= s.Values.Count || s.Values[index] is not { } value)
                    continue;
                var brush = Brush(s.ColorKey);
                context.DrawEllipse(Brush("SurfaceBrush"), new Pen(brush, 2.5), new Point(X(index), Y(value)), 5, 5);
                lines.Add((brush, $"{s.Name}{(s.Dashed ? " (prévision)" : string.Empty)} : {(index < s.ValueTexts.Count ? s.ValueTexts[index] : string.Empty)}"));
            }

            if (lines.Count > 0)
                DrawTooltip(context, new Point(X(index), h.Y), labels[index], lines);
        }
    }
}
