using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Graphique en anneau (camembert évidé) : une part par catégorie, texte au centre (total), part survolée mise en avant avec une infobulle
/// (nom, montant, part).
/// </summary>
public sealed class DonutChart : ChartBase
{
    public static readonly StyledProperty<IReadOnlyList<ChartSlice>?> SlicesProperty =
        AvaloniaProperty.Register<DonutChart, IReadOnlyList<ChartSlice>?>(nameof(Slices));

    public static readonly StyledProperty<string?> CenterTitleProperty =
        AvaloniaProperty.Register<DonutChart, string?>(nameof(CenterTitle));

    public static readonly StyledProperty<string?> CenterValueProperty =
        AvaloniaProperty.Register<DonutChart, string?>(nameof(CenterValue));

    public static readonly StyledProperty<double> ThicknessProperty =
        AvaloniaProperty.Register<DonutChart, double>(nameof(Thickness), 30);

    static DonutChart()
    {
        AffectsRender<DonutChart>(SlicesProperty, CenterTitleProperty, CenterValueProperty, ThicknessProperty);
    }

    public IReadOnlyList<ChartSlice>? Slices
    {
        get => GetValue(SlicesProperty);
        set => SetValue(SlicesProperty, value);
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

    public double Thickness
    {
        get => GetValue(ThicknessProperty);
        set => SetValue(ThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0)
            return;

        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var outer = size / 2 - 6;
        var inner = Math.Max(4, outer - Thickness);
        var slices = (Slices ?? []).Where(s => s.Value > 0).ToList();
        var total = slices.Sum(s => s.Value);

        // Fond de l'anneau (visible quand il n'y a rien à montrer).
        context.DrawGeometry(null, new Pen(Brush("TrackBrush"), outer - inner), new EllipseGeometry(new Rect(
            center.X - (outer + inner) / 2, center.Y - (outer + inner) / 2, outer + inner, outer + inner)));

        var hovered = -1;
        if (Hover is { } p && total > 0)
        {
            var dx = p.X - center.X;
            var dy = p.Y - center.Y;
            var distance = Math.Sqrt(dx * dx + dy * dy);
            if (distance >= inner - 2 && distance <= outer + 6)
            {
                var angle = (Math.Atan2(dy, dx) * 180 / Math.PI + 90 + 360) % 360;
                var cumulative = 0.0;
                for (var i = 0; i < slices.Count; i++)
                {
                    cumulative += slices[i].Value / total * 360;
                    if (angle <= cumulative)
                    {
                        hovered = i;
                        break;
                    }
                }
            }
        }

        var start = 0.0;
        for (var i = 0; i < slices.Count; i++)
        {
            var sweep = slices[i].Value / total * 360;
            var gap = slices.Count > 1 ? Math.Min(1.6, sweep / 3) : 0;
            var grow = i == hovered ? 5 : 0;
            DrawSegment(context, center, outer + grow, inner, start + gap / 2, sweep - gap, Brush(slices[i].ColorKey));
            start += sweep;
        }

        if (CenterValue is { Length: > 0 } value)
        {
            var valueText = Text(value, Math.Max(13, Math.Min(22, inner / 4)), Brush("TextPrimaryBrush"), bold: true);
            var titleText = Text(CenterTitle ?? string.Empty, 12, Brush("TextSecondaryBrush"));
            var blockHeight = valueText.Height + titleText.Height;
            context.DrawText(titleText, new Point(center.X - titleText.Width / 2, center.Y - blockHeight / 2));
            context.DrawText(valueText, new Point(center.X - valueText.Width / 2, center.Y - blockHeight / 2 + titleText.Height));
        }

        if (hovered >= 0 && Hover is { } point)
        {
            var slice = slices[hovered];
            var lines = new List<(IBrush?, string)> { (Brush(slice.ColorKey), slice.ValueText) };
            if (slice.Detail is { Length: > 0 } detail)
                lines.Add((null, detail));
            DrawTooltip(context, point, slice.Label, lines);
        }
    }

    private static void DrawSegment(DrawingContext context, Point center, double outer, double inner, double startDegrees, double sweepDegrees, IBrush brush)
    {
        if (sweepDegrees <= 0.01)
            return;
        if (sweepDegrees >= 359.9)
        {
            // Une seule part : un anneau complet (deux demi-arcs, un arc de 360° n'existe pas).
            DrawSegment(context, center, outer, inner, startDegrees, 180, brush);
            DrawSegment(context, center, outer, inner, startDegrees + 180, sweepDegrees - 180, brush);
            return;
        }

        Point At(double radius, double degrees)
        {
            var radians = (degrees - 90) * Math.PI / 180;
            return new Point(center.X + radius * Math.Cos(radians), center.Y + radius * Math.Sin(radians));
        }

        var large = sweepDegrees > 180;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(At(outer, startDegrees), true);
            g.ArcTo(At(outer, startDegrees + sweepDegrees), new Size(outer, outer), 0, large, SweepDirection.Clockwise);
            g.LineTo(At(inner, startDegrees + sweepDegrees));
            g.ArcTo(At(inner, startDegrees), new Size(inner, inner), 0, large, SweepDirection.CounterClockwise);
            g.EndFigure(true);
        }

        context.DrawGeometry(brush, null, geometry);
    }
}
