using Avalonia;
using Avalonia.Controls;

namespace BudgetApp.Desktop.Controls;

/// <summary>État vide : icône, titre et phrase d'explication. Ne propose jamais d'action qui n'existe pas encore.</summary>
public partial class EmptyState : UserControl
{
    public static readonly StyledProperty<string?> KindProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Kind));

    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<EmptyState, string?>(nameof(Message));

    public EmptyState()
    {
        InitializeComponent();
    }

    public string? Kind
    {
        get => GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }
}
