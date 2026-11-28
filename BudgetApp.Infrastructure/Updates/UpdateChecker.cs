using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace BudgetApp.Infrastructure.Updates;

/// <summary>Une version publiée sur GitHub : numéro, titre, notes, page de la version et fichiers téléchargeables.</summary>
public sealed record ReleaseInfo(Version Version, string Tag, string Name, string Notes, string PageUrl, string? ExeUrl, string? Sha256Url);

public enum UpdateCheckStatus
{
    UpToDate,
    Available,
    Failed,
}

public sealed record UpdateCheckResult(UpdateCheckStatus Status, ReleaseInfo? Release, string? Error)
{
    public bool IsAvailable => Status == UpdateCheckStatus.Available;
}

/// <summary>
/// Recherche des mises à jour sur GitHub (décision de l'utilisateur du 2026-11-28 : seule connexion réseau de l'application). Lit la dernière
/// version publiée du dépôt public, la compare à la version installée et peut télécharger le nouvel exécutable en vérifiant son empreinte
/// SHA-256. Aucune donnée de l'utilisateur n'est envoyée : la requête ne contient que l'identifiant générique « BudgetApp ».
/// </summary>
public sealed class UpdateChecker
{
    /// <summary>Dépôt GitHub public où sont publiées les versions.</summary>
    public const string Repository = "RedCodeSnoo/BudgetApp";

    public const string ExeAssetName = "BudgetApp.exe";
    public const string Sha256AssetName = "BudgetApp.exe.sha256";

    private static readonly Uri LatestRelease = new($"https://api.github.com/repos/{Repository}/releases/latest");

    private readonly HttpClient _http;
    private readonly Version _current;

    public UpdateChecker(HttpClient http, Version current)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(current);
        _http = http;
        _current = current;
    }

    public Version CurrentVersion => _current;

    public static HttpClient CreateHttpClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("BudgetApp", "1"));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellation = default)
    {
        try
        {
            using var response = await _http.GetAsync(LatestRelease, cancellation).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheckResult(UpdateCheckStatus.UpToDate, null, null); // aucune version publiée pour l'instant
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckStatus.Failed, null, $"GitHub a répondu {(int)response.StatusCode}.");
            var json = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
            return Evaluate(json, _current);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "Impossible de joindre GitHub (pas de connexion Internet ?).");
        }
    }

    /// <summary>Compare la réponse de GitHub à la version installée.</summary>
    public static UpdateCheckResult Evaluate(string json, Version current)
    {
        var release = Parse(json);
        if (release is null)
            return new UpdateCheckResult(UpdateCheckStatus.Failed, null, "La réponse de GitHub n'a pas pu être lue.");
        return Normalize(release.Version) > Normalize(current)
            ? new UpdateCheckResult(UpdateCheckStatus.Available, release, null)
            : new UpdateCheckResult(UpdateCheckStatus.UpToDate, release, null);
    }

    /// <summary>Lit une version publiée (format de l'API GitHub). Null si le numéro de version est illisible ou s'il s'agit d'un brouillon.</summary>
    public static ReleaseInfo? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
            return null;
        if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
            return null;
        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? string.Empty : string.Empty;
        if (ParseVersion(tag) is not { } version)
            return null;

        string? exe = null, sha = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                if (string.Equals(name, ExeAssetName, StringComparison.OrdinalIgnoreCase))
                    exe = url;
                else if (string.Equals(name, Sha256AssetName, StringComparison.OrdinalIgnoreCase))
                    sha = url;
            }
        }

        return new ReleaseInfo(
            version,
            tag,
            root.TryGetProperty("name", out var title) && title.GetString() is { Length: > 0 } text ? text : tag,
            root.TryGetProperty("body", out var body) ? body.GetString() ?? string.Empty : string.Empty,
            root.TryGetProperty("html_url", out var page) ? page.GetString() ?? $"https://github.com/{Repository}/releases" : $"https://github.com/{Repository}/releases",
            exe,
            sha);
    }

    /// <summary>« v1.2.3 », « 1.2 » ou « 1.2.3.4 » → numéro de version ; null si illisible.</summary>
    public static Version? ParseVersion(string? tag)
    {
        var text = (tag ?? string.Empty).Trim();
        if (text.StartsWith('v') || text.StartsWith('V'))
            text = text[1..];
        var dash = text.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
            text = text[..dash];
        return Version.TryParse(text, out var version) ? version : null;
    }

    // 1.2 et 1.2.0 sont la même version : les parties absentes valent zéro.
    private static Version Normalize(Version v) => new(v.Major, Math.Max(0, v.Minor), Math.Max(0, v.Build), Math.Max(0, v.Revision));

    /// <summary>
    /// Télécharge le nouvel exécutable dans <paramref name="folder"/> et vérifie son empreinte SHA-256 avec le fichier publié à côté. Renvoie le
    /// chemin du fichier vérifié ; lève une exception si un fichier manque ou si l'empreinte ne correspond pas (le fichier est alors supprimé).
    /// </summary>
    public async Task<string> DownloadAsync(ReleaseInfo release, string folder, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        if (release.ExeUrl is null || release.Sha256Url is null)
            throw new InvalidOperationException("Cette version ne contient pas l'exécutable ou son empreinte.");
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"BudgetApp-{release.Version.ToString(3)}.exe");
        var expected = ParseSha256(await _http.GetStringAsync(release.Sha256Url, cancellation).ConfigureAwait(false));
        await using (var source = await _http.GetStreamAsync(release.ExeUrl, cancellation).ConfigureAwait(false))
        await using (var file = File.Create(target))
            await source.CopyToAsync(file, cancellation).ConfigureAwait(false);

        string actual;
        await using (var file = File.OpenRead(target))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellation).ConfigureAwait(false));
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(target);
            throw new InvalidDataException("Le fichier téléchargé ne correspond pas à l'empreinte publiée : il a été supprimé.");
        }

        return target;
    }

    /// <summary>Lit une empreinte au format « 64 chiffres hexadécimaux » suivie éventuellement d'un nom de fichier (format de sha256sum).</summary>
    public static string ParseSha256(string text)
    {
        var first = (text ?? string.Empty).Trim().Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        if (first.Length != 64 || !first.All(Uri.IsHexDigit))
            throw new InvalidDataException("Le fichier d'empreinte est illisible.");
        return first.ToUpper(CultureInfo.InvariantCulture);
    }
}
