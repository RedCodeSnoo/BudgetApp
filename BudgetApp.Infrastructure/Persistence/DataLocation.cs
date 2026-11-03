namespace BudgetApp.Infrastructure.Persistence;

/// <summary>
/// Dit où se trouvent les données de l'application. Uniquement des chemins calculés : aucun accès au disque,
/// aucun dossier créé. Le dossier racine est fourni à la construction, ce qui permet aux tests d'utiliser
/// un dossier temporaire sans jamais toucher au vrai dossier de l'utilisateur.
/// </summary>
public sealed class DataLocation
{
    private const string DatabaseFileName = "budgetapp.db";
    private const string BackupDirectoryName = "backups";

    public DataLocation(string rootDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);

        if (!Path.IsPathFullyQualified(rootDirectory))
            throw new ArgumentException("Le dossier racine doit être un chemin absolu.", nameof(rootDirectory));

        RootDirectory = rootDirectory;
        DatabasePath = Path.Combine(rootDirectory, DatabaseFileName);
        BackupDirectory = Path.Combine(rootDirectory, BackupDirectoryName);
    }

    /// <summary>%LOCALAPPDATA%\BudgetApp</summary>
    public static DataLocation Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "BudgetApp"));

    public string RootDirectory { get; }

    /// <summary>&lt;racine&gt;\budgetapp.db</summary>
    public string DatabasePath { get; }

    /// <summary>&lt;racine&gt;\backups (chemin seulement : le dossier n'est pas créé ici).</summary>
    public string BackupDirectory { get; }
}
