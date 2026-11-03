using System;
using System.Collections.Generic;
using BudgetApp.Infrastructure.Persistence;

namespace BudgetApp.Desktop.Startup;

internal abstract record StartupDecision;

/// <summary>Les données sont utilisables : l'application peut créer sa fenêtre principale.</summary>
internal sealed record ContinueStartup(DataLocation Location) : StartupDecision;

/// <summary>Les données ne sont pas utilisables : seule la fenêtre d'erreur est créée, jamais la fenêtre principale.</summary>
internal sealed record BlockStartup(StartupProblem Problem) : StartupDecision;

/// <summary>
/// Décide si l'application peut démarrer. Elle lit le paramètre <c>--data-dir</c>, ouvre la base une seule fois
/// et ne laisse continuer que si l'ouverture est utilisable. Tout le reste, y compris un statut inconnu, bloque.
/// Ce fichier ne dépend d'aucun composant d'interface : les tests le compilent aussi.
/// </summary>
internal static class StartupGate
{
    /// <param name="arguments">Arguments de la ligne de commande.</param>
    /// <param name="open">Ouvre la base à l'emplacement donné (en production : <c>DatabaseOpener.Open</c>). Appelée au plus une fois.</param>
    public static StartupDecision Evaluate(IReadOnlyList<string> arguments, Func<DataLocation, DatabaseOpenResult> open)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(open);

        var option = DataDirectoryOption.Parse(arguments);
        if (option.Status == DataDirectoryOptionStatus.Invalid)
            return new BlockStartup(StartupProblems.ForDataDirectory(option));

        var location = option.Location ?? DataLocation.Default;
        var result = open(location);

        return result.IsUsable
            ? new ContinueStartup(location)
            : new BlockStartup(StartupProblems.ForDatabase(result, location));
    }
}
