using System.Text;
using System.Text.Json;
using BudgetApp.Core.Export;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Export;

/// <summary>Issue d'un export.</summary>
public sealed record ExportResult(bool IsSuccess, string? Path, int Count);

/// <summary>
/// Exports (§17.3, phase 15) : CSV des opérations (<see cref="OperationsCsv"/>) et export complet au format JSON documenté dans
/// <c>docs/FORMAT_EXPORT.md</c> : toutes les tables de la base, ligne par ligne, avec leurs identifiants (réimportables plus tard). Chaque fichier est
/// écrit dans un fichier temporaire voisin puis renommé : un export interrompu ne laisse jamais un fichier tronqué à la place d'un ancien. La base
/// n'est jamais modifiée. Aucune bibliothèque externe : <c>System.Text.Json</c> fait partie de .NET.
/// </summary>
public sealed class ExportService
{
    /// <summary>Version du format de l'export complet ; elle augmente si la structure du document change.</summary>
    public const int FullExportFormatVersion = 1;

    private readonly SqliteDatabase _database;
    private readonly AccountRepository _accounts;
    private readonly CategoryRepository _categories;
    private readonly OperationRepository _operations;

    public ExportService(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _accounts = new AccountRepository(database);
        _categories = new CategoryRepository(database);
        _operations = new OperationRepository(database);
    }

    public static string SuggestedCsvName(DateOnly today) => $"BudgetApp-operations-{today:yyyy-MM-dd}.csv";

    public static string SuggestedJsonName(DateOnly today) => $"BudgetApp-export-{today:yyyy-MM-dd}.json";

    /// <summary>Écrit le CSV des opérations, en UTF-8 avec marque d'ordre (pour que les tableurs reconnaissent les accents).</summary>
    public ExportResult ExportOperationsCsv(string path, DateOnly today)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var operations = _operations.GetOperations();
        var csv = OperationsCsv.Build(
            operations,
            _accounts.GetAccounts().ToDictionary(a => a.Id, a => a.Name),
            _categories.GetCategories().ToDictionary(c => c.Id, c => c.Name),
            _operations.GetSplits(),
            today);
        return Write(path, Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(), operations.Count);
    }

    /// <summary>Écrit l'export complet : en-tête (format, application, date, version du schéma) puis chaque table, lignes triées par identifiant.</summary>
    public ExportResult ExportFull(string path, string appVersion, DateTime exportedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var connection = _database.OpenConnection();
        using var stream = new MemoryStream();
        var rows = 0;
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("format_version", FullExportFormatVersion);
            writer.WriteString("application", "BudgetApp");
            writer.WriteString("app_version", appVersion);
            writer.WriteString("exported_at", exportedAt.ToString("yyyy-MM-dd'T'HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteNumber("schema_version", Scalar(connection, "PRAGMA user_version;"));
            writer.WriteString("amounts", "centimes (entiers)");
            writer.WriteString("dates", "AAAA-MM-JJ");
            writer.WriteStartObject("tables");
            foreach (var table in Tables(connection))
            {
                writer.WriteStartArray(table);
                using var command = connection.Command(null, $"SELECT * FROM \"{table}\" ORDER BY rowid;");
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    writer.WriteStartObject();
                    for (var i = 0; i < reader.FieldCount; i++)
                    {
                        var name = reader.GetName(i);
                        if (reader.IsDBNull(i))
                            writer.WriteNull(name);
                        else if (reader.GetFieldType(i) == typeof(long))
                            writer.WriteNumber(name, reader.GetInt64(i));
                        else
                            writer.WriteString(name, reader.GetValue(i).ToString());
                    }

                    writer.WriteEndObject();
                    rows++;
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Write(path, stream.ToArray(), rows);
    }

    // Toutes les tables de l'application, dans l'ordre alphabétique (les tables internes de SQLite sont exclues).
    private static List<string> Tables(SqliteConnection connection)
    {
        using var command = connection.Command(null, "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;");
        using var reader = command.ExecuteReader();
        var list = new List<string>();
        while (reader.Read())
            list.Add(reader.GetString(0));
        return list;
    }

    private static long Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.Command(null, sql);
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static ExportResult Write(string path, byte[] content, int count)
    {
        var partial = path + ".partial";
        try
        {
            File.WriteAllBytes(partial, content);
            File.Move(partial, path, overwrite: true);
            return new ExportResult(true, path, count);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            try
            {
                if (File.Exists(partial))
                    File.Delete(partial);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
                // Le fichier temporaire reste ; il ne remplace rien.
            }

            return new ExportResult(false, null, 0);
        }
    }
}
