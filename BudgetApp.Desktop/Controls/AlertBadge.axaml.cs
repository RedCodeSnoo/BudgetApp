using Avalonia;
using Avalonia.Controls;

namespace BudgetApp.Desktop.Controls;

/// <summary>Gravité d'une étiquette d'alerte : avertissement, ou alerte forte (plus visible).</summary>
public enum AlertBadgeLevel
{
    Warning,
    Danger,
}

/// <summary>
/// Étiquette d'alerte compacte : une icône et un libellé (par exemple « Solde négatif »). La couleur ne suffit jamais à elle seule :
/// l'icône et le texte portent le message. Le niveau <see cref="AlertBadgeLevel.Danger"/> est distinct et plus marqué
/// (icône différente, texte en gras, bordure plus épaisse). Elle ne décide de rien : l'alerte vient de <c>Core</c>.
/// </summary>
public partial class AlertBadge : UserControl
{
    public static readonly StyledProperty<AlertBadgeLevel> LevelProperty =
        AvaloniaProperty.Register<AlertBadge, AlertBadgeLevel>(nameof(Level), AlertBadgeLevel.Warning);

    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<AlertBadge, string?>(nameof(Text));

    public static readonly StyledProperty<bool> IsDangerProperty =
        AvaloniaProperty.Register<AlertBadge, bool>(nameof(IsDanger));

    public static readonly StyledProperty<string> IconKindProperty =
        AvaloniaProperty.Register<AlertBadge, string>(nameof(IconKind), WarningIcon);

    private const string WarningIcon = "alert-triangle";
    private const string DangerIcon = "alert-octagon";

    public AlertBadge()
    {
        InitializeComponent();
    }

    public AlertBadgeLevel Level
    {
        get => GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Vrai pour le niveau fort ; sert aux styles. Calculé à partir de <see cref="Level"/>.</summary>
    public bool IsDanger => GetValue(IsDangerProperty);

    /// <summary>Nom de l'icône affichée ; calculé à partir de <see cref="Level"/>.</summary>
    public string IconKind => GetValue(IconKindProperty);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LevelProperty)
        {
            var danger = Level == AlertBadgeLevel.Danger;
            SetValue(IsDangerProperty, danger);
            SetValue(IconKindProperty, danger ? DangerIcon : WarningIcon);
        }
    }
}
