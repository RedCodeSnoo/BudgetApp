using BudgetApp.Infrastructure.Settings;

namespace BudgetApp.Tests;

public class WindowPlacementTests
{
    private static readonly PixelBounds Primary = new(0, 0, 1920, 1040);
    private static readonly PixelBounds LeftScreen = new(-1920, 0, 1920, 1040);

    [Fact]
    public void Fenetre_entierement_sur_l_ecran_est_visible()
    {
        Assert.True(WindowPlacement.IsVisibleOnAnyScreen(new PixelBounds(100, 100, 1280, 800), new[] { Primary }));
    }

    [Fact]
    public void Fenetre_sur_un_ecran_secondaire_a_gauche_est_visible_si_l_ecran_existe()
    {
        var window = new PixelBounds(-1700, 50, 1280, 800);

        Assert.True(WindowPlacement.IsVisibleOnAnyScreen(window, new[] { Primary, LeftScreen }));
    }

    [Fact]
    public void Fenetre_sur_un_ecran_debranche_n_est_pas_visible()
    {
        var window = new PixelBounds(-1700, 50, 1280, 800);

        Assert.False(WindowPlacement.IsVisibleOnAnyScreen(window, new[] { Primary }));
    }

    [Fact]
    public void Fenetre_totalement_hors_ecran_n_est_pas_visible()
    {
        Assert.False(WindowPlacement.IsVisibleOnAnyScreen(new PixelBounds(5000, 5000, 1280, 800), new[] { Primary }));
    }

    [Fact]
    public void Fenetre_qui_depasse_mais_dont_une_partie_suffisante_reste_visible_est_acceptee()
    {
        // 200 pixels de largeur et 300 de hauteur restent visibles dans le coin de l'écran.
        var window = new PixelBounds(1720, 740, 1280, 800);

        Assert.True(WindowPlacement.IsVisibleOnAnyScreen(window, new[] { Primary }));
    }

    [Fact]
    public void Fenetre_dont_seul_un_bord_minuscule_reste_visible_est_refusee()
    {
        // Seulement 20 pixels de large visibles : impossible de la saisir confortablement.
        var window = new PixelBounds(1900, 100, 1280, 800);

        Assert.False(WindowPlacement.IsVisibleOnAnyScreen(window, new[] { Primary }));
    }

    [Fact]
    public void Barre_de_titre_au_dessus_de_l_ecran_n_est_pas_visible()
    {
        // Seule une bande de 30 pixels de hauteur serait visible en bas de la fenêtre.
        var window = new PixelBounds(100, -770, 1280, 800);

        Assert.False(WindowPlacement.IsVisibleOnAnyScreen(window, new[] { Primary }));
    }

    [Fact]
    public void Sans_information_sur_les_ecrans_la_position_n_est_pas_utilisable()
    {
        Assert.False(WindowPlacement.IsVisibleOnAnyScreen(new PixelBounds(100, 100, 1280, 800), Array.Empty<PixelBounds>()));
    }
}
