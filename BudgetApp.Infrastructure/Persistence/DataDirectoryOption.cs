namespace BudgetApp.Infrastructure.Persistence;

public enum DataDirectoryOptionStatus
{
    /// <summary>Le paramètre est absent : l'emplacement par défaut s'applique.</summary>
    NotProvided,

    /// <summary>Le paramètre est valide : <see cref="DataDirectoryOptionResult.Location"/> est renseignée.</summary>
    Valid,

    /// <summary>Le paramètre est présent mais invalide : <see cref="DataDirectoryOptionResult.Problem"/> en donne la raison.</summary>
    Invalid,
}

public enum DataDirectoryProblem
{
    /// <summary>Aucun chemin après <c>--data-dir</c>.</summary>
    MissingValue,

    /// <summary>Le paramètre est indiqué plusieurs fois.</summary>
    Duplicate,

    /// <summary>Écriture non reconnue (par exemple <c>--data-dir=chemin</c>) : elle n'est jamais ignorée en silence.</summary>
    UnrecognizedForm,

    /// <summary>Le chemin n'est pas absolu.</summary>
    NotAbsolute,

    /// <summary>Le chemin contient des caractères non valides.</summary>
    InvalidCharacters,

    /// <summary>Le chemin désigne un fichier existant, pas un dossier.</summary>
    IsFile,

    /// <summary>
    /// Option inconnue (argument commençant par <c>-</c> autre que <c>--data-dir</c>), par exemple <c>--datadir</c> :
    /// elle ne doit jamais faire retomber en silence sur l'emplacement par défaut.
    /// </summary>
    UnknownOption,

    /// <summary>Argument qui n'est ni une option ni la valeur de <c>--data-dir</c> : l'application n'en attend aucun.</summary>
    UnexpectedArgument,
}

public sealed record DataDirectoryOptionResult(
    DataDirectoryOptionStatus Status,
    DataLocation? Location,
    DataDirectoryProblem? Problem,
    string? Value);

/// <summary>
/// Paramètre facultatif de ligne de commande <c>--data-dir &lt;chemin absolu&gt;</c> : il remplace uniquement le dossier
/// des données SQLite (base et copies de sécurité). Il ne change ni l'emplacement de <c>settings.json</c>, ni
/// l'emplacement par défaut lorsqu'il est absent. L'analyse ne lit le disque que pour savoir si le chemin est un fichier
/// existant et ne crée jamais de dossier ni de fichier.
///
/// C'est la seule option de l'application : tout autre argument non vide est refusé (<see cref="DataDirectoryProblem.UnknownOption"/>
/// ou <see cref="DataDirectoryProblem.UnexpectedArgument"/>), pour qu'une faute de frappe ne fasse jamais ouvrir en silence le dossier
/// de données par défaut. Avalonia 12.1.5 n'attend aucun argument de ce côté du processus sous Windows. Les arguments vides ou
/// blancs sont ignorés. Un argument qui suit <c>--data-dir</c> et commence par <c>-</c> est pris pour une option, donc la valeur manque.
/// </summary>
public static class DataDirectoryOption
{
    public const string Name = "--data-dir";

    private static readonly char[] InvalidPathCharacters = [.. Path.GetInvalidPathChars(), '<', '>', '"', '*'];

    public static DataDirectoryOptionResult Parse(IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(arguments);

        DataDirectoryOptionResult? found = null;

        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];

            if (string.IsNullOrWhiteSpace(argument))
                continue;

            if (!argument.StartsWith(Name, StringComparison.OrdinalIgnoreCase))
            {
                // Ni --data-dir ni sa valeur : une option inconnue (ou une faute de frappe) ne doit jamais être ignorée.
                return Invalid(
                    argument.StartsWith('-') ? DataDirectoryProblem.UnknownOption : DataDirectoryProblem.UnexpectedArgument,
                    argument);
            }

            if (!string.Equals(argument, Name, StringComparison.OrdinalIgnoreCase))
                return Invalid(DataDirectoryProblem.UnrecognizedForm, argument);

            if (found is not null)
                return Invalid(DataDirectoryProblem.Duplicate, null);

            if (i + 1 >= arguments.Count || arguments[i + 1].StartsWith('-'))
                return Invalid(DataDirectoryProblem.MissingValue, null);

            found = Validate(arguments[++i]);
            if (found.Status == DataDirectoryOptionStatus.Invalid)
                return found;
        }

        return found ?? new DataDirectoryOptionResult(DataDirectoryOptionStatus.NotProvided, null, null, null);
    }

    private static DataDirectoryOptionResult Validate(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Invalid(DataDirectoryProblem.MissingValue, value);

        if (value.IndexOfAny(InvalidPathCharacters) >= 0)
            return Invalid(DataDirectoryProblem.InvalidCharacters, value);

        if (!Path.IsPathFullyQualified(value))
            return Invalid(DataDirectoryProblem.NotAbsolute, value);

        if (File.Exists(value))
            return Invalid(DataDirectoryProblem.IsFile, value);

        return new DataDirectoryOptionResult(DataDirectoryOptionStatus.Valid, new DataLocation(value), null, value);
    }

    private static DataDirectoryOptionResult Invalid(DataDirectoryProblem problem, string? value) =>
        new(DataDirectoryOptionStatus.Invalid, null, problem, value);
}
