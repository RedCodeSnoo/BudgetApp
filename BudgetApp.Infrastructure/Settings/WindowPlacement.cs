namespace BudgetApp.Infrastructure.Settings;

/// <summary>Rectangle en pixels (une fenêtre ou la zone utile d'un écran).</summary>
public readonly record struct PixelBounds(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;
}

public static class WindowPlacement
{
    // Partie minimale de la fenêtre qui doit être visible pour que l'utilisateur puisse la saisir et la déplacer.
    private const int MinVisibleWidth = 100;
    private const int MinVisibleHeight = 50;

    /// <summary>
    /// Indique si une position mémorisée est utilisable : la fenêtre doit être suffisamment visible sur
    /// au moins un des écrans actuels (par exemple, un écran débranché depuis la dernière fermeture la rend invalide).
    /// Sans information sur les écrans, la position est considérée comme non utilisable.
    /// </summary>
    public static bool IsVisibleOnAnyScreen(PixelBounds window, IEnumerable<PixelBounds> screens)
    {
        foreach (var screen in screens)
        {
            var width = Math.Min(window.Right, screen.Right) - Math.Max(window.X, screen.X);
            var height = Math.Min(window.Bottom, screen.Bottom) - Math.Max(window.Y, screen.Y);

            if (width >= MinVisibleWidth && height >= MinVisibleHeight)
                return true;
        }

        return false;
    }
}
