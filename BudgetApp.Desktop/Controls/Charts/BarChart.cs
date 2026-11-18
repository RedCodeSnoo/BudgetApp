using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Graphique en barres groupées : un groupe par libellé (mois, semaine…), une barre par série (revenus, dépenses…), axe des montants gradué,
/// légende, groupe survolé surligné avec une infobulle qui écrit chaque montant. Les séries prévisionnelles sont estompées et bordées de pointillés.
/// </summary>
public sealed class BarChart : ChartBase
{
    public static readonly StyledProperty<IReadOnlyList<string>?> LabelsProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<string>?>(nameof(Labels));

    public static readonly StyledProperty<IReadOnlyList<ChartSeries>?> SeriesProperty =
        AvaloniaProperty.Register<BarChart, IReadOnlyList<ChartSeries>?>(nameof(Series));

    static BarChart()
    {
        AffectsRender<BarChart>(LabelsProperty, SeriesProperty);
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

    public override void Render(DrawingContext context)
    {
        var labels = Labels ?? [];
        var series = Series ?? [];
        if (labels.Count == 0 || series.Count == 0 || Bounds.Width < 60 || Bounds.Height < 60)
            return;

        var legendHeight = DrawLegend(context, series, 0);
        var (min, max, step) = NiceScale(series.SelectMany(s => s.Values).Where(v => v is not null).Select(v => v!.Value));
        var axisWidth = Enumerable.Range(0, (int)Math.Round((max - min) / step) + 1)
            .Max(i => Text(AxisText(min + i * step), 11, Brush("TextSecondaryBrush")).Width) + 10;
        var plot = new Rect(axisWidth, legendHeight + 6, Bounds.Width - axisWidth, Bounds.Height - legendHeight - 6 - 24);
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
        if (hovered >= 0)
            context.DrawRectangle(Brush("NavHoverBrush"), null, new Rect(plot.Left + hovered * groupWidth + 2, plot.Top, groupWidth - 4, plot.Height), 8, 8);

        var barWidth = Math.Min(26, groupWidth * 0.72 / series.Count);
        var zero = Y(0);
        var everyOther = groupWidth < 46 ? (int)Math.Ceiling(46 / groupWidth) : 1;
        for (var i = 0; i < labels.Count; i++)
        {
            var groupLeft = plot.Left + i * groupWidth + (groupWidth - barWidth * series.Count - 4 * (series.Count - 1)) / 2;
            for (var s = 0; s < series.Count; s++)
            {
                if (i >= series[s].Values.Count || series[s].Values[i] is not { } value)
                    continue;
                var top = Math.Min(Y(value), zero);
                var height = Math.Max(1.5, Math.Abs(Y(value) - zero));
                var rect = new Rect(groupLeft + s * (barWidth + 4), top, barWidth, height);
                var brush = Brush(series[s].ColorKey);
                if (series[s].Dashed)
                {
                    using (context.PushOpacity(0.35))
                        context.DrawRectangle(brush, null, rect, 5, 5);
                    context.DrawRectangle(null, new Pen(brush, 1.5, new DashStyle([3, 2], 0)), rect, 5, 5);
                }
                else
                {
                    context.DrawRectangle(brush, null, rect, 5, 5);
                }
            }

            if (i % everyOther == 0)
            {
                var label = Text(labels[i], 11, Brush("TextSecondaryBrush"));
                context.DrawText(label, new Point(plot.Left + i * groupWidth + groupWidth / 2 - label.Width / 2, plot.Bottom + 6));
            }
        }

        context.DrawLine(new Pen(Brush("AppBorderBrush"), 1), new Point(plot.Left, zero), new Point(plot.Right, zero));

        if (hovered >= 0 && Hover is { } point)
        {
            var lines = series
                .Where(s => hovered < s.ValueTexts.Count)
                .Select(s => ((IBrush?)Brush(s.ColorKey), $"{s.Name}{(s.Dashed ? " (prévision)" : string.Empty)} : {s.ValueTexts[hovered]}"))
                .ToList();
            DrawTooltip(context, point, labels[hovered], lines);
        }
    }
}
