using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls;

/// <summary>Transforme une clé de couleur (« blue »…, ou un nom de ressource finissant par « Brush ») en pinceau du thème courant.</summary>
public sealed class ColorKeyConverter : IValueConverter
{
    public static ColorKeyConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string { Length: > 0 } key || Application.Current is not { } app)
            return null;
        var resource = key.EndsWith("Brush", StringComparison.Ordinal) ? key : "Account" + char.ToUpperInvariant(key[0]) + key[1..] + "Brush";
        return app.TryFindResource(resource, app.ActualThemeVariant, out var found) && found is IBrush brush ? brush : null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
