using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Updates;

namespace BudgetApp.Tests;

// Recherche des mises à jour sur GitHub (décision de l'utilisateur du 2026-11-28). Aucune connexion réelle : les réponses de GitHub sont simulées.
public class UpdateCheckerTests
{
    private const string Release = """
        {
          "tag_name": "v1.2.0",
          "name": "BudgetApp 1.2.0",
          "body": "- Nouveau calendrier\n- Corrections",
          "html_url": "https://github.com/RedCodeSnoo/BudgetApp/releases/tag/v1.2.0",
          "draft": false,
          "prerelease": false,
          "assets": [
            { "name": "BudgetApp.exe", "browser_download_url": "https://example.invalid/BudgetApp.exe" },
            { "name": "BudgetApp.exe.sha256", "browser_download_url": "https://example.invalid/BudgetApp.exe.sha256" }
          ]
        }
        """;

    [Fact]
    public void Une_version_publiee_est_lue_avec_ses_fichiers()
    {
        var release = UpdateChecker.Parse(Release)!;

        Assert.Equal((new Version(1, 2, 0), "v1.2.0", "BudgetApp 1.2.0"), (release.Version, release.Tag, release.Name));
        Assert.Contains("Nouveau calendrier", release.Notes);
        Assert.Equal("https://example.invalid/BudgetApp.exe", release.ExeUrl);
        Assert.Equal("https://example.invalid/BudgetApp.exe.sha256", release.Sha256Url);
    }

    [Theory]
    [InlineData("1.0.0", UpdateCheckStatus.Available)]
    [InlineData("1.1.9", UpdateCheckStatus.Available)]
    [InlineData("1.2.0", UpdateCheckStatus.UpToDate)]
    [InlineData("1.2", UpdateCheckStatus.UpToDate)]
    [InlineData("1.3.0", UpdateCheckStatus.UpToDate)]
    public void La_version_publiee_est_comparee_a_la_version_installee(string installed, UpdateCheckStatus expected) =>
        Assert.Equal(expected, UpdateChecker.Evaluate(Release, Version.Parse(installed)).Status);

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2", "1.2")]
    [InlineData("V2.0.1-beta", "2.0.1")]
    public void Les_numeros_de_version_sont_lus(string tag, string expected) => Assert.Equal(Version.Parse(expected), UpdateChecker.ParseVersion(tag));

    [Theory]
    [InlineData("")]
    [InlineData("dernière")]
    public void Un_numero_illisible_est_refuse(string tag) => Assert.Null(UpdateChecker.ParseVersion(tag));

    [Fact]
    public void Un_brouillon_une_preversion_ou_un_numero_illisible_ne_sont_pas_proposes()
    {
        Assert.Null(UpdateChecker.Parse(Release.Replace("\"draft\": false", "\"draft\": true")));
        Assert.Null(UpdateChecker.Parse(Release.Replace("\"prerelease\": false", "\"prerelease\": true")));
        Assert.Equal(UpdateCheckStatus.Failed, UpdateChecker.Evaluate(Release.Replace("v1.2.0", "bientôt"), new Version(1, 0, 0)).Status);
    }

    [Fact]
    public void L_empreinte_est_lue_au_format_sha256sum_et_une_empreinte_illisible_est_refusee()
    {
        var hash = new string('a', 64);
        Assert.Equal(hash.ToUpperInvariant(), UpdateChecker.ParseSha256($"{hash}  BudgetApp.exe\n"));
        Assert.Throws<InvalidDataException>(() => UpdateChecker.ParseSha256("pas une empreinte"));
    }

    [Fact]
    public void Un_telechargement_dont_l_empreinte_ne_correspond_pas_est_supprime()
    {
        var folder = Path.Combine(Path.GetTempPath(), "budgetapp-test-maj-" + Guid.NewGuid().ToString("N"));
        try
        {
            var http = new HttpClient(new FakeHandler(new Dictionary<string, byte[]>
            {
                ["https://example.invalid/BudgetApp.exe"] = [1, 2, 3],
                ["https://example.invalid/BudgetApp.exe.sha256"] = System.Text.Encoding.ASCII.GetBytes(new string('0', 64)),
            }));
            var checker = new UpdateChecker(http, new Version(1, 0, 0));

            Assert.ThrowsAsync<InvalidDataException>(() => checker.DownloadAsync(UpdateChecker.Parse(Release)!, folder)).GetAwaiter().GetResult();
            Assert.Empty(Directory.GetFiles(folder));
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Un_telechargement_verifie_est_garde()
    {
        var folder = Path.Combine(Path.GetTempPath(), "budgetapp-test-maj-" + Guid.NewGuid().ToString("N"));
        try
        {
            byte[] content = [10, 20, 30, 40];
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content)).ToLowerInvariant();
            var http = new HttpClient(new FakeHandler(new Dictionary<string, byte[]>
            {
                ["https://example.invalid/BudgetApp.exe"] = content,
                ["https://example.invalid/BudgetApp.exe.sha256"] = System.Text.Encoding.ASCII.GetBytes(hash + "  BudgetApp.exe"),
            }));
            var checker = new UpdateChecker(http, new Version(1, 0, 0));

            var file = checker.DownloadAsync(UpdateChecker.Parse(Release)!, folder).GetAwaiter().GetResult();

            Assert.Equal(content, File.ReadAllBytes(file));
            Assert.EndsWith("BudgetApp-1.2.0.exe", file);
        }
        finally
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void La_page_des_parametres_annonce_une_nouvelle_version_et_previent_l_application()
    {
        var found = 0;
        var updates = new UpdatesViewModel("1.0.0", () => Task.FromResult(UpdateChecker.Evaluate(Release, new Version(1, 0, 0))),
            _ => Task.FromResult("x"), _ => { }, _ => { }, canInstall: false);
        updates.UpdateFound += _ => found++;

        updates.CheckCommand.Execute(null);

        Assert.True(updates.IsAvailable);
        Assert.Equal("1.2.0", updates.LatestVersionText);
        Assert.Equal("La version 1.2.0 est disponible (vous avez la 1.0.0).", updates.StatusText);
        Assert.Equal(1, found);
        Assert.False(updates.CanInstall); // pendant le développement : seulement le lien vers la page
        Assert.True(updates.ShowPageOnly);

        var upToDate = new UpdatesViewModel("1.2.0", () => Task.FromResult(UpdateChecker.Evaluate(Release, new Version(1, 2, 0))),
            _ => Task.FromResult("x"), _ => { }, _ => { }, canInstall: true);
        upToDate.CheckCommand.Execute(null);
        Assert.Equal(("BudgetApp est à jour (version 1.2.0).", false), (upToDate.StatusText, upToDate.IsAvailable));

        var offline = new UpdatesViewModel("1.0.0", () => Task.FromResult(new UpdateCheckResult(UpdateCheckStatus.Failed, null, "Impossible de joindre GitHub.")),
            _ => Task.FromResult("x"), _ => { }, _ => { }, canInstall: true);
        offline.CheckCommand.Execute(null);
        Assert.StartsWith("Vérification impossible", offline.StatusText);
    }

    [Fact]
    public void L_installation_telecharge_puis_lance_le_remplacement()
    {
        string? installed = null;
        var updates = new UpdatesViewModel("1.0.0", () => Task.FromResult(UpdateChecker.Evaluate(Release, new Version(1, 0, 0))),
            _ => Task.FromResult("C:\\temp\\BudgetApp-1.2.0.exe"), file => installed = file, _ => { }, canInstall: true);
        updates.CheckCommand.Execute(null);

        Assert.True(updates.CanInstall);
        updates.InstallCommand.Execute(null);

        Assert.Equal("C:\\temp\\BudgetApp-1.2.0.exe", installed);
        Assert.Contains("se fermer", updates.StatusText);
    }

    [Fact]
    public void La_fenetre_affiche_un_bandeau_qui_mene_aux_parametres()
    {
        var main = new MainViewModel(new BudgetApp.Infrastructure.Settings.AppSettings(), () => { }, null, null, null);

        main.ShowUpdateBanner("1.2.0");
        Assert.Equal((true, "La version 1.2.0 de BudgetApp est disponible."), (main.HasUpdateBanner, main.UpdateBannerText));
        main.OpenUpdatesCommand.Execute(null);

        Assert.False(main.HasUpdateBanner);
        Assert.Same(main.Items[^1].Page, main.CurrentPage);
    }

    private sealed class FakeHandler(Dictionary<string, byte[]> responses) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responses.TryGetValue(request.RequestUri!.ToString(), out var body)
                ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
    }
}
