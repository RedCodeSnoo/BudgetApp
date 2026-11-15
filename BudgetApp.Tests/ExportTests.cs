using System.Text;
using System.Text.Json;
using BudgetApp.Core.Export;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Backups;
using BudgetApp.Infrastructure.Export;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège les exports (§17.3, phase 15) : format du CSV (séparateur, dates, montants signés, état, sous-opérations, guillemets, protection contre
// les formules), écriture atomique, export complet JSON de toutes les tables, et la section Export de la page Paramètres. Dossiers temporaires.
public sealed class ExportTests : IDisposable
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private readonly OperationsDatabase _db = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), TemporaryDatabase.DirectoryPrefix + Guid.NewGuid().ToString("N"));

    public ExportTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        _db.Dispose();
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    [Theory]
    [InlineData(0, "0,00")]
    [InlineData(5, "0,05")]
    [InlineData(-5, "-0,05")]
    [InlineData(123456, "1234,56")]
    [InlineData(long.MinValue, "-92233720368547758,08")]
    public void Les_montants_sont_au_format_francais_sans_symbole(long cents, string expected)
    {
        Assert.Equal(expected, OperationsCsv.Amount(Money.FromCents(cents)));
    }

    [Theory]
    [InlineData("Courses", "Courses")]
    [InlineData("Pain; lait", "\"Pain; lait\"")]
    [InlineData("Dit \"bonjour\"", "\"Dit \"\"bonjour\"\"\"")]
    [InlineData("Ligne\nsuivante", "\"Ligne\nsuivante\"")]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("@SOMME", "'@SOMME")]
    [InlineData("-moins", "'-moins")]
    [InlineData("", "")]
    public void Les_champs_sont_proteges(string field, string expected)
    {
        Assert.Equal(expected, OperationsCsv.Escape(field));
    }

    [Fact]
    public void Un_champ_avec_guillemet_et_point_virgule_est_entoure_et_double()
    {
        Assert.Equal("\"a \"\"b\"\"; c\"", OperationsCsv.Escape("a \"b\"; c"));
    }

    [Fact]
    public void Le_csv_liste_chaque_operation_avec_son_signe_son_etat_et_ses_sous_operations()
    {
        var ops = new[]
        {
            Operation(2, OperationType.Income, 200000, D(2026, 11, 1), 1, categoryId: 11) with { Description = "Salaire" },
            Operation(1, OperationType.Expense, 20000, D(2026, 10, 30), 1, categoryId: 10) with { Description = "Courses; samedi", Note = "=SOMME(A1)" },
            Transfer(3, 1, 2, 5000, D(2026, 11, 3)),
            Operation(4, OperationType.Adjustment, -1234, D(2026, 11, 4), 1) with { ObservedBalance = Money.FromCents(100000), Reason = "Oubli" },
            Operation(5, OperationType.Expense, 999, D(2026, 12, 1), 1),
            Operation(6, OperationType.Transfer, 700, D(2026, 11, 2), null, 2, DeletedAccountMark.SourceDeleted),
        };
        var accounts = new Dictionary<long, string> { [1] = "Courant", [2] = "Livret" };
        var categories = new Dictionary<long, string> { [10] = "Courses", [11] = "Salaire", [20] = "Légumes" };
        var splits = new Dictionary<long, IReadOnlyList<SplitPart>> { [1] = [new SplitPart("Légumes", 20, Money.FromCents(1000)), new SplitPart("Divers", null, Money.FromCents(500))] };

        var lines = OperationsCsv.Build(ops, accounts, categories, splits, Today).Split("\r\n");

        Assert.Equal("Date;Type;Description;Montant;Compte;Compte destinataire;Catégorie;État;Note;Motif;Solde constaté;Mention;Sous-opérations", lines[0]);
        Assert.Equal("30/10/2026;Dépense;\"Courses; samedi\";-200,00;Courant;;Courses;Effective;'=SOMME(A1);;;;Légumes 10,00 (Légumes) | Divers 5,00 (sans catégorie)", lines[1]);
        Assert.Equal("01/11/2026;Revenu;Salaire;2000,00;Courant;;Salaire;Effective;;;;;", lines[2]);
        Assert.Equal("02/11/2026;Virement;Opération;7,00;;Livret;;Effective;;;;Compte d'origine supprimé;", lines[3]);
        Assert.Equal("03/11/2026;Virement;Opération;50,00;Courant;Livret;;Effective;;;;;", lines[4]);
        Assert.Equal("04/11/2026;Ajustement;Opération;-12,34;Courant;;;Effective;;Oubli;1000,00;;", lines[5]);
        Assert.Equal("01/12/2026;Dépense;Opération;-9,99;Courant;;;Prévue;;;;;", lines[6]);
        Assert.Equal(string.Empty, lines[^1]);
        Assert.Equal(8, lines.Length);
    }

    [Fact]
    public void Le_fichier_csv_est_ecrit_en_utf8_avec_bom_et_remplace_un_ancien_fichier()
    {
        var account = _db.NewAccount("Compte été");
        _db.SaveExpense(account.Id, 1234);
        var path = Path.Combine(_folder, "ops.csv");
        File.WriteAllText(path, "ancien");

        var result = new ExportService(_db.Database).ExportOperationsCsv(path, Today);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, result.Count);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3));
        Assert.Contains("Compte été", Encoding.UTF8.GetString(bytes));
        Assert.Empty(Directory.GetFiles(_folder, "*.partial"));
    }

    [Fact]
    public void Un_emplacement_impossible_est_signale_sans_exception()
    {
        var result = new ExportService(_db.Database).ExportOperationsCsv(Path.Combine(_folder, "absent", "x.csv"), Today);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public void L_export_complet_contient_toutes_les_tables_avec_leurs_lignes()
    {
        var account = _db.NewAccount("Courant", 100000);
        var category = _db.NewCategory("Courses");
        _db.SaveExpense(account.Id, 2500, category.Id);
        var path = Path.Combine(_folder, "export.json");

        var result = new ExportService(_db.Database).ExportFull(path, "1.2.3", new DateTime(2026, 11, 15, 10, 30, 0));

        Assert.True(result.IsSuccess);
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        Assert.Equal(ExportService.FullExportFormatVersion, root.GetProperty("format_version").GetInt32());
        Assert.Equal("1.2.3", root.GetProperty("app_version").GetString());
        Assert.Equal("2026-11-15T10:30:00", root.GetProperty("exported_at").GetString());
        Assert.Equal(ProductionMigrations.All.Count, root.GetProperty("schema_version").GetInt32());
        var tables = root.GetProperty("tables");
        foreach (var expected in new[] { "accounts", "account_types", "categories", "operations", "operation_splits", "budgets", "budget_versions", "series", "series_occurrences", "envelopes", "envelope_movements", "operation_envelopes" })
            Assert.True(tables.TryGetProperty(expected, out _), expected);
        Assert.False(tables.TryGetProperty("sqlite_sequence", out _));
        var operation = tables.GetProperty("operations").EnumerateArray().Single();
        Assert.Equal(2500, operation.GetProperty("amount_cents").GetInt64());
        Assert.Equal(JsonValueKind.Null, operation.GetProperty("note").ValueKind);
        Assert.Equal("Courant", tables.GetProperty("accounts").EnumerateArray().Single().GetProperty("name").GetString());
        Assert.Equal(4, result.Count); // type, compte, catégorie, opération
    }

    [Fact]
    public async Task La_page_parametres_exporte_et_annonce_le_resultat()
    {
        var account = _db.NewAccount("Courant");
        _db.SaveExpense(account.Id, 1000);
        _db.SaveExpense(account.Id, 2000);
        var log = new DialogLog();
        var target = Path.Combine(_folder, "choisi.csv");
        var asked = new List<(string Title, string Suggested, string Pattern)>();
        var page = new DataManagementViewModel(
            new BackupService(_db.Database, _db.Location, ProductionMigrations.All), "base", "copies", "1.0.0", new FixedClock(Today), () => "{}",
            (_, _) => Task.FromResult<string?>(null), _ => Task.FromResult<string?>(null), log.Confirm, log.ShowMessage, _ => { },
            new ExportService(_db.Database),
            (title, suggested, _, pattern) =>
            {
                asked.Add((title, suggested, pattern));
                return Task.FromResult<string?>(pattern == "*.csv" ? target : Path.Combine(_folder, "absent", "x.json"));
            });

        Assert.True(page.CanExport);
        await page.ExportCsvCommand.ExecuteAsync(null);
        Assert.Equal($"2 opérations exportées : {target}", page.StatusText);
        Assert.Equal(("BudgetApp-operations-2026-11-04.csv", "*.csv"), (asked[0].Suggested, asked[0].Pattern));

        await page.ExportJsonCommand.ExecuteAsync(null);
        Assert.Equal("Export non créé", Assert.Single(log.Messages).Title);
        Assert.Equal("BudgetApp-export-2026-11-04.json", asked[1].Suggested);
    }

    [Fact]
    public async Task Sans_service_d_export_la_section_est_absente_et_annuler_ne_fait_rien()
    {
        var log = new DialogLog();
        var without = new DataManagementViewModel(
            new BackupService(_db.Database, _db.Location, ProductionMigrations.All), "base", "copies", "1.0.0", new FixedClock(Today), () => "{}",
            (_, _) => Task.FromResult<string?>(null), _ => Task.FromResult<string?>(null), log.Confirm, log.ShowMessage, _ => { });
        var cancelled = new DataManagementViewModel(
            new BackupService(_db.Database, _db.Location, ProductionMigrations.All), "base", "copies", "1.0.0", new FixedClock(Today), () => "{}",
            (_, _) => Task.FromResult<string?>(null), _ => Task.FromResult<string?>(null), log.Confirm, log.ShowMessage, _ => { },
            new ExportService(_db.Database), (_, _, _, _) => Task.FromResult<string?>(null));

        Assert.False(without.CanExport);
        await cancelled.ExportCsvCommand.ExecuteAsync(null);
        await cancelled.ExportJsonCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, cancelled.StatusText);
        Assert.Empty(log.Messages);
        Assert.Empty(Directory.GetFiles(_folder));
    }
}
