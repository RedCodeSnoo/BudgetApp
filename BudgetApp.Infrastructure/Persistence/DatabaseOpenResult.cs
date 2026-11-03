using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Persistence;

public enum DatabaseOpenStatus
{
    /// <summary>La base est prête : rien n'était à faire (ou aucune migration n'existe et aucun fichier n'a été créé).</summary>
    Ready,

    /// <summary>La base était absente ou vide : elle a été créée et migrée jusqu'à la dernière version.</summary>
    Initialized,

    /// <summary>La base existante a été migrée, après une copie de sécurité vérifiée.</summary>
    Migrated,

    /// <summary>La base a une version supérieure à celle que connaît l'application : rien n'a été écrit.</summary>
    TooNew,

    /// <summary>Le fichier n'est pas une base reconnue (pas une base SQLite, version négative, base étrangère) : rien n'a été écrit.</summary>
    Unrecognized,

    /// <summary>La base a l'en-tête d'une base SQLite mais son intégrité n'est pas bonne : rien n'a été écrit.</summary>
    Corrupt,

    /// <summary>La base n'a pas pu être lue ou écrite (verrouillée, droits, erreur d'entrée-sortie) : rien n'a été modifié.</summary>
    Inaccessible,

    /// <summary>La copie de sécurité a échoué : aucune migration n'a été tentée.</summary>
    SafetyCopyFailed,

    /// <summary>Une migration a échoué ; elle a été annulée en entier. La copie de sécurité, si elle existe, est conservée.</summary>
    MigrationFailed,
}

/// <param name="Status">Résultat de l'ouverture.</param>
/// <param name="Migration">Résultat des migrations, si elles ont été appelées.</param>
/// <param name="SafetyCopyPath">Chemin de la copie de sécurité vérifiée, si elle a été créée.</param>
/// <param name="Error">Erreur d'origine lorsque l'ouverture a échoué à cause d'une erreur ; sinon <c>null</c>.</param>
public sealed record DatabaseOpenResult(
    DatabaseOpenStatus Status,
    MigrationResult? Migration,
    string? SafetyCopyPath,
    Exception? Error)
{
    /// <summary>
    /// Vrai uniquement si l'application peut démarrer sur cette base (<c>Ready</c>, <c>Initialized</c>, <c>Migrated</c>).
    /// Toute autre valeur, y compris une valeur d'énumération inconnue, est un échec.
    /// </summary>
    public bool IsUsable => Status is DatabaseOpenStatus.Ready or DatabaseOpenStatus.Initialized or DatabaseOpenStatus.Migrated;

    /// <summary>Nature de l'erreur d'accès, déduite de <see cref="Error"/> (utile pour <see cref="DatabaseOpenStatus.Inaccessible"/>).</summary>
    public DatabaseAccessProblem AccessProblem => DatabaseAccessProblems.Classify(Error);
}

public enum DatabaseAccessProblem
{
    /// <summary>Le fichier est utilisé par une autre connexion ou un autre programme.</summary>
    Locked,

    /// <summary>L'accès est refusé ou le fichier est en lecture seule.</summary>
    AccessDenied,

    /// <summary>Autre erreur, ou aucune erreur connue.</summary>
    Other,
}

public static class DatabaseAccessProblems
{
    // Codes de résultat primaires de SQLite.
    private const int SqlitePerm = 3;
    private const int SqliteBusy = 5;
    private const int SqliteLocked = 6;
    private const int SqliteReadOnly = 8;

    // Erreurs Windows de partage de fichier (ERROR_SHARING_VIOLATION et ERROR_LOCK_VIOLATION), portées par IOException.HResult.
    private const int HResultSharingViolation = unchecked((int)0x80070020);
    private const int HResultLockViolation = unchecked((int)0x80070021);

    public static DatabaseAccessProblem Classify(Exception? error) => error switch
    {
        SqliteException { SqliteErrorCode: SqliteBusy or SqliteLocked } => DatabaseAccessProblem.Locked,
        SqliteException { SqliteErrorCode: SqliteReadOnly or SqlitePerm } => DatabaseAccessProblem.AccessDenied,
        UnauthorizedAccessException => DatabaseAccessProblem.AccessDenied,
        IOException { HResult: HResultSharingViolation or HResultLockViolation } => DatabaseAccessProblem.Locked,
        _ => DatabaseAccessProblem.Other,
    };
}
