using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Settings;

namespace BudgetApp.Desktop.Views;

public partial class MainWindow : Window
{
    // En dessous de cette largeur, la barre latérale se réduit automatiquement à une colonne d'icônes.
    private const double NarrowWidth = 1100;

    private bool _isNarrow;

    // Dernière position et taille de la fenêtre en état normal : elles servent de référence
    // lorsque la fenêtre est agrandie ou réduite au moment de la fermeture.
    private PixelPoint? _normalPosition;
    private Size? _normalSize;

    // Quand la fenêtre est agrandie, Windows signale d'abord les nouvelles dimensions, puis le changement d'état.
    // Les dimensions ne sont donc retenues comme « normales » qu'après une courte stabilisation, si l'état est toujours normal.
    private readonly DispatcherTimer _commitNormalBoundsTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };

    public MainWindow()
    {
        InitializeComponent();

        // Un clic sur le fond flouté, à côté de la fenêtre de détail, la referme.
        OverlayBackdrop.PointerPressed += (_, _) =>
        {
            if (DataContext is MainViewModel main)
                main.CloseOverlayCommand.Execute(null);
        };
        _commitNormalBoundsTimer.Tick += (_, _) => CommitNormalBounds();
        PositionChanged += (_, _) => QueueNormalBounds();

        // Barre de titre de l'application : déplacer en glissant, agrandir ou restaurer par double-clic, boutons de fenêtre.
        DragArea.PointerPressed += OnTitleBarPressed;
        BrandArea.PointerPressed += OnTitleBarPressed;
        MinimizeButton.Click += (_, _) => WindowState = WindowState.Minimized;
        MaximizeButton.Click += (_, _) => ToggleMaximized();
        CloseButton.Click += (_, _) => Close();

        // Une page ouverte depuis le menu commence toujours en haut (correction du 2026-11-29) : avant, elle gardait la position de défilement
        // de la page précédente, et le titre et les filtres étaient cachés.
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel main)
            {
                main.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.CurrentPage))
                        PageScroller.Offset = new Vector(0, 0);
                };
            }
        };
    }

    private void OnTitleBarPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        if (e.ClickCount == 2)
            ToggleMaximized();
        else
            BeginMoveDrag(e);
    }

    private void ToggleMaximized() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>
    /// Restaure la taille, la position et l'état agrandi mémorisés. Une position hors écran est ignorée :
    /// la fenêtre reste alors centrée, et le lancement n'est jamais empêché.
    /// </summary>
    public void ApplySettings(AppSettings settings)
    {
        if (settings.WindowWidth is { } width && settings.WindowHeight is { } height)
        {
            Width = width;
            Height = height;
            _normalSize = new Size(width, height);
        }

        if (settings.WindowX is { } x && settings.WindowY is { } y && IsPositionUsable(x, y))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x, y);
            _normalPosition = Position;
        }

        if (settings.IsWindowMaximized)
            WindowState = WindowState.Maximized;
    }

    /// <summary>Géométrie actuelle de la fenêtre (position et taille en état normal, et état agrandi).</summary>
    public (int? X, int? Y, double? Width, double? Height, bool IsMaximized) CaptureGeometry()
    {
        // Un déplacement tout récent n'a peut-être pas encore été retenu.
        if (_commitNormalBoundsTimer.IsEnabled)
            CommitNormalBounds();

        return (_normalPosition?.X, _normalPosition?.Y, _normalSize?.Width, _normalSize?.Height, WindowState == WindowState.Maximized);
    }

    public void WriteSettings(AppSettings settings)
    {
        var geometry = CaptureGeometry();
        settings.WindowX = geometry.X;
        settings.WindowY = geometry.Y;
        settings.WindowWidth = geometry.Width;
        settings.WindowHeight = geometry.Height;
        settings.IsWindowMaximized = geometry.IsMaximized;
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        CommitNormalBounds();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == WindowStateProperty)
        {
            var maximized = WindowState == WindowState.Maximized;
            MaximizeIcon.IsVisible = !maximized;
            RestoreIcon.IsVisible = maximized;
            ToolTip.SetTip(MaximizeButton, maximized ? "Restaurer" : "Agrandir");

            // Agrandie, la fenêtre sans barre système déborde de quelques pixels de l'écran : la marge les compense.
            Padding = maximized ? OffScreenMargin : default;
        }

        if (change.Property != ClientSizeProperty)
            return;

        QueueNormalBounds();

        if (DataContext is not MainViewModel viewModel)
            return;

        var narrow = ClientSize.Width < NarrowWidth;
        if (narrow == _isNarrow)
            return;

        _isNarrow = narrow;
        viewModel.IsSidebarCollapsed = narrow;
    }

    private void QueueNormalBounds()
    {
        _commitNormalBoundsTimer.Stop();
        _commitNormalBoundsTimer.Start();
    }

    private void CommitNormalBounds()
    {
        _commitNormalBoundsTimer.Stop();

        if (WindowState != WindowState.Normal)
            return;

        _normalPosition = Position;
        _normalSize = ClientSize;
    }

    private bool IsPositionUsable(int x, int y)
    {
        if (Screens is not { } screens)
            return false;

        var scaling = screens.Primary?.Scaling ?? 1.0;
        var window = new PixelBounds(x, y, (int)(Width * scaling), (int)(Height * scaling));
        var areas = screens.All
            .Select(screen => new PixelBounds(screen.WorkingArea.X, screen.WorkingArea.Y, screen.WorkingArea.Width, screen.WorkingArea.Height))
            .ToList();

        return WindowPlacement.IsVisibleOnAnyScreen(window, areas);
    }
}
