using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace BudgetApp.Desktop.Controls;

/// <summary>
/// Affiche une icône du jeu défini dans Styles/Icons.axaml, à partir de son nom (par exemple « wallet »).
/// La couleur suit la propriété Foreground, héritée du contrôle parent.
/// </summary>
public partial class Icon : UserControl
{
    public static readonly StyledProperty<string?> KindProperty =
        AvaloniaProperty.Register<Icon, string?>(nameof(Kind));

    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

    public Icon()
    {
        InitializeComponent();
    }

    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        private set => SetValue(DataProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateData();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == KindProperty)
            UpdateData();
    }

    private void UpdateData()
    {
        if (Kind is { Length: > 0 } kind
            && this.TryFindResource($"Icon.{kind}", ActualThemeVariant, out var resource)
            && resource is Geometry geometry)
        {
            Data = geometry;
        }
        else
        {
            Data = null;
        }
    }
}
