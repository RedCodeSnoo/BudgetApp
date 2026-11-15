using System.Collections.Generic;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Textes français de la page « Opérations récurrentes » et de son formulaire.</summary>
internal static class SeriesMessages
{
    public const string GeneratedTitle = "Opérations récurrentes";

    /// <summary>« 1 opération récurrente a été créée. » / « 3 opérations récurrentes ont été créées. » (§8.5.3).</summary>
    public static string Generated(int count) => count == 1
        ? "1 opération récurrente a été créée."
        : $"{count} opérations récurrentes ont été créées.";

    public static string RetroactiveConfirmation(int count, string startText) => count == 1
        ? $"La date de début ({startText}) est passée ou correspond à aujourd'hui : 1 opération sera créée tout de suite, à sa date prévue."
        : $"La date de début ({startText}) est passée : {count} opérations seront créées tout de suite, chacune à sa date prévue.";

    public static string DeleteConfirmation(string description) =>
        $"Supprimer la série « {description} » ? Aucune nouvelle opération ne sera créée. Les opérations déjà créées par cette série sont conservées.";

    public static string StopConfirmation(string description) =>
        $"Arrêter la série « {description} » ? Elle ne créera plus d'opération. Vous pourrez la réactiver : les échéances passées pendant l'arrêt seront ignorées.";

    public const string EditNotice =
        "Les modifications s'appliquent aux prochaines occurrences seulement : les opérations déjà créées ne changent pas, et aucune occurrence passée n'est créée.";

    public const string StorageError = "La série n'a pas pu être enregistrée. Rien n'a été modifié.";

    public const string EndDateInvalid = "Saisissez une date au format jj/mm/aaaa, ou laissez vide.";

    public const string EndBeforeStart = "La date de fin ne peut pas précéder la date de début.";

    public const string IntervalInvalid = "Saisissez un nombre entier entre 1 et 1000.";

    public static string StateText(Series series, bool finished) => series switch
    {
        { State: SeriesState.Stopped } => "Arrêtée",
        { State: SeriesState.Suspended } => "Suspendue",
        { AutoSuspended: true } => "Suspendue (compte archivé)",
        _ when finished => "Terminée",
        _ => "Active",
    };

    public static IReadOnlyList<(string Label, Recurrence? Value)> Presets { get; } =
    [
        ("Mensuelle", Recurrence.Monthly),
        ("Hebdomadaire", Recurrence.Weekly),
        ("Quotidienne", Recurrence.Daily),
        ("Trimestrielle", Recurrence.Quarterly),
        ("Annuelle", Recurrence.Yearly),
        ("Personnalisée", null),
    ];

    public static IReadOnlyList<(string Label, RecurrenceUnit Unit)> Units { get; } =
    [
        ("jour(s)", RecurrenceUnit.Day),
        ("semaine(s)", RecurrenceUnit.Week),
        ("mois", RecurrenceUnit.Month),
        ("an(s)", RecurrenceUnit.Year),
    ];
}
