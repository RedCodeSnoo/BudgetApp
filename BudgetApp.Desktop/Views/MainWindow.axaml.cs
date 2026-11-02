using Avalonia;
using Avalonia.Controls;
using BudgetApp.Desktop.ViewModels;

namespace BudgetApp.Desktop.Views;

public partial class MainWindow : Window
{
    // En dessous de cette largeur, la barre latérale se réduit automatiquement à une colonne d'icônes.
    private const double NarrowWidth = 1100;

    private bool _isNarrow;

    public MainWindow()
    {
        InitializeComponent();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property != ClientSizeProperty || DataContext is not MainViewModel viewModel)
            return;

        var narrow = ClientSize.Width < NarrowWidth;
        if (narrow == _isNarrow)
            return;

        _isNarrow = narrow;
        viewModel.IsSidebarCollapsed = narrow;
    }
}
