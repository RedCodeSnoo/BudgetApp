using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BudgetApp.Desktop.Controls;

/// <summary>
/// Pastille de couleur d'un compte. La couleur est désignée par sa clé (« blue », « green »…, voir <c>AccountColors</c> dans Core) ;
/// le pinceau est lu dans les ressources du thème courant (<c>Account…Brush</c>) et suit le changement de thème en direct.
/// Avec <see cref="IsSolid"/>, le disque est plein et sans icône (choix de couleur) ; sinon il est estompé derrière l'icône.
/// </summary>
public partial class AccountAvatar : UserControl
{
    public static readonly StyledProperty<string?> ColorKeyProperty =
        AvaloniaProperty.Register<AccountAvatar, string?>(nameof(ColorKey));

    public static readonly StyledProperty<string?> IconKindProperty =
        AvaloniaProperty.Register<AccountAvatar, string?>(nameof(IconKind));

    public static readonly StyledProperty<bool> IsSolidProperty =
        AvaloniaProperty.Register<AccountAvatar, bool>(nameof(IsSolid));

    public static readonly StyledProperty<IBrush?> BrushProperty =
        AvaloniaProperty.Register<AccountAvatar, IBrush?>(nameof(Brush));

    public static readonly StyledProperty<double> FillOpacityProperty =
        AvaloniaProperty.Register<AccountAvatar, double>(nameof(FillOpacity), SoftOpacity);

    public static readonly StyledProperty<bool> HasIconProperty =
        AvaloniaProperty.Register<AccountAvatar, bool>(nameof(HasIcon));

    private const double SoftOpacity = 0.16;

    private IDisposable? _brushBinding;

    public AccountAvatar()
    {
        InitializeComponent();
    }

    public string? ColorKey
    {
        get => GetValue(ColorKeyProperty);
        set => SetValue(ColorKeyProperty, value);
    }

    public string? IconKind
    {
        get => GetValue(IconKindProperty);
        set => SetValue(IconKindProperty, value);
    }

    public bool IsSolid
    {
        get => GetValue(IsSolidProperty);
        set => SetValue(IsSolidProperty, value);
    }

    /// <summary>Pinceau de la couleur, calculé à partir de <see cref="ColorKey"/> et du thème.</summary>
    public IBrush? Brush => GetValue(BrushProperty);

    public double FillOpacity => GetValue(FillOpacityProperty);

    public bool HasIcon => GetValue(HasIconProperty);

    /// <summary>Marge de l'icône : un quart de la taille de chaque côté.</summary>
    public Thickness IconMargin => new(Bounds.Width > 0 ? Bounds.Width / 4 : 11);

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        RaisePropertyChanged(IconMarginProperty, default, IconMargin);
    }

    public static readonly DirectProperty<AccountAvatar, Thickness> IconMarginProperty =
        AvaloniaProperty.RegisterDirect<AccountAvatar, Thickness>(nameof(IconMargin), o => o.IconMargin);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ColorKeyProperty)
            BindBrush();

        if (change.Property == IsSolidProperty)
            SetValue(FillOpacityProperty, IsSolid ? 1.0 : SoftOpacity);

        if (change.Property == IsSolidProperty || change.Property == IconKindProperty)
            SetValue(HasIconProperty, !IsSolid && !string.IsNullOrEmpty(IconKind));
    }

    private void BindBrush()
    {
        _brushBinding?.Dispose();
        _brushBinding = null;

        if (string.IsNullOrEmpty(ColorKey))
        {
            SetValue(BrushProperty, null);
            return;
        }

        var resourceKey = "Account" + char.ToUpperInvariant(ColorKey[0]) + ColorKey[1..] + "Brush";
        _brushBinding = this.Bind(BrushProperty, this.GetResourceObservable(resourceKey));
    }
}
