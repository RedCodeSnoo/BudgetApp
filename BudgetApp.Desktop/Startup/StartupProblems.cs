using System;
using System.Collections.Generic;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.Startup;

/// <summary>Ce que la fenêtre d'erreur de démarrage affiche, plus la ligne écrite dans les traces (sans chemin ni donnée).</summary>
internal sealed record StartupProblem(string Title, string Message, string Details, string LogLine);

/// <summary>
/// Messages français affichés lorsque l'application ne peut pas démarrer. Aucun message ne propose de supprimer
/// ni de recréer la base. Ce fichier ne dépend d'aucun composant d'interface : les tests le compilent aussi.
/// </summary>
internal static class StartupProblems
{
    public static StartupProblem ForDatabase(DatabaseOpenResult result, DataLocation location)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(location);

        var (title, message) = result.Status switch
        {
            DatabaseOpenStatus.TooNew => (
                "Données créées par une version plus récente",
                "Le fichier de données a été créé par une version plus récente de BudgetApp. Cette version ne l'ouvre pas, " +
                "pour ne pas risquer de l'abîmer. Installez la dernière version de BudgetApp pour continuer."),

            DatabaseOpenStatus.Unrecognized => (
                "Fichier de données non reconnu",
                "Le fichier de données n'a pas le format attendu par BudgetApp. BudgetApp ne l'ouvre pas et n'a pas cherché " +
                "à le modifier. Conservez-le tel quel : ne le supprimez pas."),

            DatabaseOpenStatus.Corrupt => (
                "Données endommagées",
                "Le fichier de données semble endommagé. BudgetApp n'a pas cherché à le modifier. Ne le supprimez pas : " +
                "il pourra peut-être encore être récupéré. Des copies de sécurité créées avant des mises à jour peuvent se " +
                "trouver dans le dossier « backups », à côté de ce fichier."),

            DatabaseOpenStatus.Inaccessible => InaccessibleMessage(result.AccessProblem),

            DatabaseOpenStatus.SafetyCopyFailed => (
                "Mise à jour des données non lancée",
                "BudgetApp doit mettre à jour le format de vos données, mais n'a pas pu créer la copie de sécurité qui " +
                "précède cette mise à jour. La mise à jour n'a donc pas été lancée. Vérifiez l'espace disque et l'accès au " +
                "dossier des sauvegardes (" + location.BackupDirectory + "), puis relancez BudgetApp."),

            DatabaseOpenStatus.MigrationFailed => (
                "La mise à jour des données a échoué",
                "La mise à jour du format de vos données a échoué. L'étape en cours a été annulée ; les étapes précédentes, " +
                "déjà validées, sont conservées. " +
                (result.SafetyCopyPath is null
                    ? "Aucune copie de sécurité n'a été nécessaire : le fichier de données venait d'être créé. "
                    : "Une copie de vos données d'avant la mise à jour est conservée : " + result.SafetyCopyPath + ". ") +
                "Ne supprimez aucun de ces fichiers."),

            // Valeur inattendue (y compris une valeur d'énumération inconnue) : jamais un démarrage normal.
            _ => (
                "Ouverture des données impossible",
                "BudgetApp n'a pas pu ouvrir ses données et s'arrête par précaution. BudgetApp n'a supprimé aucune donnée."),
        };

        return new StartupProblem(title, message, DatabaseDetails(result, location), DatabaseLogLine(result));
    }

    public static StartupProblem ForDataDirectory(DataDirectoryOptionResult option)
    {
        ArgumentNullException.ThrowIfNull(option);

        var reason = option.Problem switch
        {
            DataDirectoryProblem.MissingValue => "Le paramètre " + DataDirectoryOption.Name + " doit être suivi d'un chemin de dossier.",
            DataDirectoryProblem.Duplicate => "Le paramètre " + DataDirectoryOption.Name + " ne peut être indiqué qu'une seule fois.",
            DataDirectoryProblem.UnrecognizedForm => "Écriture non reconnue. Utilisez : " + DataDirectoryOption.Name + " <chemin absolu>, avec un espace.",
            DataDirectoryProblem.NotAbsolute => "Le chemin doit être absolu (par exemple C:\\Dossier\\Donnees).",
            DataDirectoryProblem.InvalidCharacters => "Le chemin contient des caractères non valides.",
            DataDirectoryProblem.IsFile => "Le chemin désigne un fichier, pas un dossier.",
            DataDirectoryProblem.UnknownOption => "L'option « " + option.Value + " » n'existe pas. La seule option disponible est " +
                                                  DataDirectoryOption.Name + " <chemin absolu>.",
            DataDirectoryProblem.UnexpectedArgument => "L'argument « " + option.Value + " » n'est pas attendu. Pour choisir le dossier des données, utilisez : " +
                                                       DataDirectoryOption.Name + " <chemin absolu>.",
            _ => "Le paramètre n'est pas valide.",
        };

        var details = "Paramètre : " + DataDirectoryOption.Name + Environment.NewLine +
                      "Problème : " + (option.Problem?.ToString() ?? "inconnu") +
                      (option.Value is null ? string.Empty : Environment.NewLine + "Valeur reçue : " + option.Value);

        return new StartupProblem(
            "Paramètre de démarrage invalide",
            reason + " Aucune donnée n'a été ouverte ni modifiée.",
            details,
            "Paramètre de démarrage invalide : " + (option.Problem?.ToString() ?? "inconnu"));
    }

    private static (string Title, string Message) InaccessibleMessage(DatabaseAccessProblem problem) => problem switch
    {
        DatabaseAccessProblem.Locked => (
            "Données en cours d'utilisation",
            "Le fichier de données est utilisé par une autre fenêtre de BudgetApp ou par un autre programme. " +
            "Fermez-les, puis relancez BudgetApp. BudgetApp n'a supprimé aucune donnée."),

        DatabaseAccessProblem.AccessDenied => (
            "Accès aux données refusé",
            "Windows refuse à BudgetApp l'accès au fichier de données (droits insuffisants ou fichier en lecture seule). " +
            "Vérifiez les droits du dossier, puis relancez BudgetApp. BudgetApp n'a supprimé aucune donnée."),

        _ => (
            "Données inaccessibles",
            "BudgetApp n'a pas pu lire le fichier de données. Vérifiez qu'il est accessible, puis relancez BudgetApp. " +
            "BudgetApp n'a supprimé aucune donnée."),
    };

    // Détails destinés à l'utilisateur (sur sa propre machine) : statut, type d'erreur, code SQLite, chemins locaux.
    // Aucune donnée financière, aucun texte de message d'erreur.
    private static string DatabaseDetails(DatabaseOpenResult result, DataLocation location)
    {
        var lines = new List<string> { "Statut : " + result.Status };

        if (result.Error is not null)
        {
            lines.Add("Erreur : " + result.Error.GetType().Name);
            if (result.Error is SqliteException sqlite)
                lines.Add($"Code SQLite : {sqlite.SqliteErrorCode} (étendu : {sqlite.SqliteExtendedErrorCode})");
        }

        if (result.Migration?.FailedMigration is { } failed)
            lines.Add("Migration en échec : version " + failed.Version);

        lines.Add("Fichier de données : " + location.DatabasePath);

        if (result.SafetyCopyPath is not null)
            lines.Add("Copie de sécurité : " + result.SafetyCopyPath);

        return string.Join(Environment.NewLine, lines);
    }

    // Ligne de trace : statut, type d'erreur et code SQLite seulement (pas de chemin : il contient le nom d'utilisateur Windows).
    private static string DatabaseLogLine(DatabaseOpenResult result)
    {
        var line = "Ouverture des données impossible : statut " + result.Status;

        if (result.Error is not null)
            line += ", erreur " + result.Error.GetType().Name;

        if (result.Error is SqliteException sqlite)
            line += ", code SQLite " + sqlite.SqliteErrorCode;

        return line;
    }
}
