using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls.Charts;

/// <summary>
/// Une part d'un graphique en anneau. <see cref="Value"/> ne sert qu'à la géométrie (taille de la part) : le montant affiché est toujours
/// <see cref="ValueText"/>, formaté à partir des centimes par <c>MoneyFormatter</c>. <see cref="ColorKey"/> : couleur de catégorie (« blue »…)
/// ou nom d'une ressource de pinceau (« IncomeBrush »).
/// </summary>
public sealed record ChartSlice(string Label, double Value, string ColorKey, string ValueText, string? Detail = null);

/// <summary>
/// Une série d'un graphique en barres ou en courbes : une valeur par libellé (<c>null</c> : pas de point). Les valeurs ne servent qu'au dessin ;
/// les textes de l'infobulle viennent de <see cref="ValueTexts"/>. <see cref="Dashed"/> : série prévisionnelle (trait pointillé, barres estompées).
/// <see cref="DashedPoints"/> : seulement certains points sont prévisionnels (mois futurs d'un graphique en barres, 2026-12-04).
/// </summary>
public sealed record ChartSeries(
    string Name,
    string ColorKey,
    IReadOnlyList<double?> Values,
    IReadOnlyList<string> ValueTexts,
    bool Dashed = false,
    bool Area = false,
    IReadOnlyList<bool>? DashedPoints = null)
{
    /// <summary>Vrai si le point <paramref name="index"/> est une prévision.</summary>
    public bool IsDashedAt(int index) => Dashed || (DashedPoints is { } points && index < points.Count && points[index]);
}

/// <summary>
/// Base des graphiques de BudgetApp, dessinés par l'application (aucune bibliothèque) : pinceaux du thème, texte, axes, légende et infobulle
/// au survol. Les couleurs ne portent jamais seules l'information : la légende et l'infobulle écrivent les noms et les montants.
/// </summary>
public abstract class ChartBase : Control
{
    protected Point? Hover { get; private set; }

    protected ChartBase()
    {
        ClipToBounds = false;
        Cursor = new Cursor(StandardCursorType.Arrow);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hover = e.GetPosition(this);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover = null;
        InvalidateVisual();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property.Name == nameof(ActualThemeVariant))
            InvalidateVisual();
    }

    /// <summary>Pinceau d'une clé de couleur : « blue » → ressource « AccountBlueBrush » ; un nom finissant par « Brush » est lu tel quel.</summary>
    protected IBrush Brush(string key)
    {
        var resource = key.EndsWith("Brush", StringComparison.Ordinal)
            ? key
            : "Account" + char.ToUpperInvariant(key[0]) + key[1..] + "Brush";
        return this.TryFindResource(resource, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;
    }

    protected static Color ColorOf(IBrush brush) => brush is ISolidColorBrush solid ? solid.Color : Colors.Gray;

    protected FormattedText Text(string text, double size, IBrush brush, bool bold = false) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(TextElement.GetFontFamily(this), FontStyle.Normal, bold ? FontWeight.SemiBold : FontWeight.Normal), size, brush);

    /// <summary>Infobulle dessinée près du pointeur : un titre puis des lignes « pastille de couleur + texte ».</summary>
    protected void DrawTooltip(DrawingContext context, Point anchor, string title, IReadOnlyList<(IBrush? Dot, string Text)> lines)
    {
        var titleText = Text(title, 12.5, Brush("TextPrimaryBrush"), bold: true);
        var texts = lines.Select(l => (l.Dot, Text: Text(l.Text, 12, Brush("TextPrimaryBrush")))).ToList();
        var width = Math.Max(titleText.Width, texts.Count == 0 ? 0 : texts.Max(t => t.Text.Width + (t.Dot is null ? 0 : 16))) + 24;
        var height = 16 + titleText.Height + texts.Sum(t => t.Text.Height + 4) + 6;
        var x = anchor.X + 14;
        var y = anchor.Y - height - 10;
        if (x + width > Bounds.Width)
            x = anchor.X - width - 14;
        if (y < 0)
            y = anchor.Y + 14;
        x = Math.Max(0, x);

        var box = new Rect(x, y, width, height);
        context.DrawRectangle(Brush("SurfaceRaisedBrush"), new Pen(Brush("AppBorderBrush"), 1), box, 10, 10,
            new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 18, Color = Color.FromArgb(0x40, 0, 0, 0) }));
        context.DrawText(titleText, new Point(x + 12, y + 10));
        var lineY = y + 14 + titleText.Height;
        foreach (var (dot, text) in texts)
        {
            var textX = x + 12;
            if (dot is not null)
            {
                context.DrawEllipse(dot, null, new Point(textX + 4, lineY + text.Height / 2), 4, 4);
                textX += 16;
            }

            context.DrawText(text, new Point(textX, lineY));
            lineY += text.Height + 4;
        }
    }

    /// <summary>
    /// Légende horizontale, sur plusieurs lignes si besoin : pastille (ou trait pour une série dessinée en courbe, listée dans
    /// <paramref name="lineSeries"/>) et nom de chaque série. Renvoie la hauteur occupée.
    /// </summary>
    protected double DrawLegend(DrawingContext context, IReadOnlyList<ChartSeries> series, double top, IReadOnlyCollection<ChartSeries>? lineSeries = null)
    {
        var x = 0.0;
        var y = top;
        double rowHeight = 0;
        foreach (var s in series)
        {
            var isLine = lineSeries is not null && lineSeries.Contains(s);
            var text = Text(s.Dashed && !isLine ? s.Name + " (prévision)" : s.Name, 12, Brush("TextSecondaryBrush"));
            if (x > 0 && x + text.Width + 18 > Bounds.Width)
            {
                x = 0;
                y += rowHeight + 6;
            }

            var brush = Brush(s.ColorKey);
            var middle = y + text.Height / 2;
            if (s.Dashed)
                context.DrawLine(new Pen(brush, 2.5, new DashStyle([2, 2], 0)), new Point(x, middle), new Point(x + 14, middle));
            else if (isLine)
                context.DrawLine(new Pen(brush, 2.5, lineCap: PenLineCap.Round), new Point(x, middle), new Point(x + 14, middle));
            else
                context.DrawRectangle(brush, null, new Rect(x, middle - 5, 10, 10), 3, 3);
            context.DrawText(text, new Point(x + 18, y));
            x += text.Width + 36;
            rowHeight = Math.Max(rowHeight, text.Height);
        }

        return y - top + rowHeight + 12;
    }

    /// <summary>Graduations « rondes » (1, 2 ou 5 × 10ⁿ) qui encadrent les valeurs, zéro compris.</summary>
    protected static (double Min, double Max, double Step) NiceScale(IEnumerable<double> values)
    {
        var list = values.ToList();
        var min = Math.Min(0, list.Count == 0 ? 0 : list.Min());
        var max = Math.Max(0, list.Count == 0 ? 0 : list.Max());
        if (max - min < 1e-9)
            max = min + 1;
        var raw = (max - min) / 4;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(f => f * magnitude).First(s => s >= raw);
        return (Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }

    /// <summary>Montant court écrit sur une barre : « 850 € », « 2,5 k€ ».</summary>
    protected static string CompactText(double euros)
    {
        var culture = CultureInfo.GetCultureInfo("fr-FR");
        return Math.Abs(euros) >= 1000
            ? (euros / 1000).ToString("0.#", culture) + " k€"
            : euros.ToString("N0", culture) + " €";
    }

    /// <summary>Texte d'une graduation de l'axe des montants (euros entiers, « 1,2 k€ » au-delà de 10 000).</summary>
    protected static string AxisText(double euros)
    {
        var culture = CultureInfo.GetCultureInfo("fr-FR");
        return Math.Abs(euros) >= 10000
            ? (euros / 1000).ToString("0.#", culture) + " k€"
            : euros.ToString("N0", culture) + " €";
    }
}
