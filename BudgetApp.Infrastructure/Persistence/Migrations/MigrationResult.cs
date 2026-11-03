namespace BudgetApp.Infrastructure.Persistence.Migrations;

public enum MigrationStatus
{
    /// <summary>La base était déjà à la dernière version : rien n'a été écrit.</summary>
    UpToDate,

    /// <summary>Au moins une migration a été appliquée et validée.</summary>
    Migrated,

    /// <summary>La base a une version supérieure à celle que connaît cette application : rien n'a été écrit.</summary>
    DatabaseTooNew,

    /// <summary>
    /// La base n'est pas reconnue (version négative, ou version 0 avec des tables, index, vues ou déclencheurs déjà présents) :
    /// rien n'a été écrit.
    /// </summary>
    UnrecognizedDatabase,

    /// <summary>
    /// Une erreur de stockage ou d'exécution a interrompu les migrations. La migration en cours est annulée en entier ;
    /// celles déjà validées avant elle sont conservées.
    /// </summary>
    Failed,
}

/// <param name="Status">Situation constatée ou résultat obtenu.</param>
/// <param name="InitialVersion">Version de la base avant l'opération, ou -1 si elle n'a pas pu être lue.</param>
/// <param name="FinalVersion">Version de la base à la fin de l'opération.</param>
/// <param name="AppliedVersions">Versions réellement appliquées et validées par cet appel, dans l'ordre.</param>
/// <param name="FailedMigration">Migration en cours lors de l'échec ; <c>null</c> si l'échec a eu lieu avant la première.</param>
/// <param name="Error">Erreur d'origine en cas d'échec ; <c>null</c> sinon.</param>
public sealed record MigrationResult(
    MigrationStatus Status,
    int InitialVersion,
    int FinalVersion,
    IReadOnlyList<int> AppliedVersions,
    Migration? FailedMigration,
    Exception? Error);

/// <summary>Constat en lecture seule de l'état d'une base par rapport au catalogue de migrations.</summary>
/// <param name="CurrentVersion">Valeur de <c>PRAGMA user_version</c> (0 si le fichier n'existe pas).</param>
/// <param name="LatestVersion">Dernière version du catalogue (0 si le catalogue est vide).</param>
/// <param name="HasUserObjects">La base contient des tables, index, vues ou déclencheurs (hors objets internes <c>sqlite_%</c>).</param>
public sealed record MigrationInspection(int CurrentVersion, int LatestVersion, bool HasUserObjects)
{
    public bool IsUnrecognized => CurrentVersion < 0 || (CurrentVersion == 0 && HasUserObjects);

    public bool IsTooNew => CurrentVersion > LatestVersion;

    /// <summary>Nombre de migrations à appliquer ; 0 si la base est à jour, trop récente ou non reconnue.</summary>
    public int PendingCount => IsUnrecognized || IsTooNew ? 0 : LatestVersion - CurrentVersion;
}
