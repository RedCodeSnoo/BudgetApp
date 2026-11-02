using System.Text.Json;

namespace BudgetApp.Infrastructure.Settings;

public enum SettingsLoadStatus
{
    /// <summary>Aucun fichier : premier lancement, valeurs par défaut.</summary>
    Missing,

    /// <summary>Fichier lu correctement (les valeurs manquantes ont reçu leur valeur par défaut).</summary>
    Loaded,

    /// <summary>Fichier présent mais illisible ou corrompu : valeurs par défaut, fichier laissé intact.</summary>
    Unreadable,
}

public sealed record SettingsLoadResult(AppSettings Settings, SettingsLoadStatus Status);

/// <summary>
/// Lit et écrit le fichier de réglages (JSON). Le chemin est fourni à la construction, ce qui permet
/// aux tests d'utiliser un dossier temporaire sans jamais toucher aux vrais réglages de l'utilisateur.
/// </summary>
public sealed class SettingsStore
{
    private const double MinWindowSize = 200;
    private const double MaxWindowSize = 20000;
    private const int MaxWindowCoordinate = 100000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _filePath;
    private bool _existingFileUnreadable;

    public SettingsStore(string filePath)
    {
        _filePath = filePath;
    }

    /// <summary>%LOCALAPPDATA%\BudgetApp\settings.json</summary>
    public static string DefaultFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BudgetApp",
        "settings.json");

    /// <summary>
    /// Charge les réglages. Ne lève jamais d'exception pour un fichier absent, vide, corrompu ou incomplet,
    /// et ne modifie jamais le fichier existant.
    /// </summary>
    public SettingsLoadResult Load()
    {
        _existingFileUnreadable = false;

        if (!File.Exists(_filePath))
            return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.Missing);

        try
        {
            var json = File.ReadAllText(_filePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

            if (settings is not null)
                return new SettingsLoadResult(Sanitize(settings), SettingsLoadStatus.Loaded);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
        }

        _existingFileUnreadable = true;
        return new SettingsLoadResult(new AppSettings(), SettingsLoadStatus.Unreadable);
    }

    /// <summary>
    /// Enregistre les réglages de façon atomique : le contenu est d'abord écrit dans un fichier temporaire,
    /// puis il remplace le fichier existant d'un seul coup. En cas d'échec, l'ancien fichier reste intact.
    /// Si le fichier précédent était illisible, une copie « .corrupt » est conservée avant de le remplacer.
    /// </summary>
    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        if (_existingFileUnreadable && File.Exists(_filePath))
            File.Copy(_filePath, _filePath + ".corrupt", overwrite: true);

        var temporaryPath = _filePath + ".tmp";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, JsonOptions);

        using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
        }

        if (File.Exists(_filePath))
            File.Replace(temporaryPath, _filePath, destinationBackupFileName: null);
        else
            File.Move(temporaryPath, _filePath);

        _existingFileUnreadable = false;
    }

    // Écarte les valeurs de fenêtre aberrantes plutôt que de risquer une fenêtre invisible ou démesurée.
    private static AppSettings Sanitize(AppSettings settings)
    {
        var validSize = IsValidSize(settings.WindowWidth) && IsValidSize(settings.WindowHeight);
        var validPosition = IsValidCoordinate(settings.WindowX) && IsValidCoordinate(settings.WindowY);

        return settings with
        {
            WindowWidth = validSize ? settings.WindowWidth : null,
            WindowHeight = validSize ? settings.WindowHeight : null,
            WindowX = validPosition ? settings.WindowX : null,
            WindowY = validPosition ? settings.WindowY : null,
        };
    }

    private static bool IsValidSize(double? value) =>
        value is { } v && double.IsFinite(v) && v >= MinWindowSize && v <= MaxWindowSize;

    private static bool IsValidCoordinate(int? value) =>
        value is { } v && Math.Abs(v) <= MaxWindowCoordinate;
}
