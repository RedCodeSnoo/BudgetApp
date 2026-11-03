using System.Globalization;
using BudgetApp.Core.Monetary;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Vérifie, avec des tables réservées aux tests, les conventions de stockage décidées pour la phase 4 :
// montants en centimes dans une colonne INTEGER, dates calendaires en texte ISO (yyyy-MM-dd), aucune colonne REAL.
// Aucune table métier n'existe : ces tables n'ont de sens que dans la base temporaire du test.
public class PersistenceConventionsTests
{
    private static void CreateConventionTables(TemporaryDatabase temp)
    {
        temp.Database.InTransaction((connection, _) =>
        {
            connection.Execute("CREATE TABLE test_amounts (id INTEGER PRIMARY KEY, amount_cents INTEGER NOT NULL)");
            connection.Execute("CREATE TABLE test_days (id INTEGER PRIMARY KEY, day TEXT NOT NULL)");
        });
    }

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(-1L)]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(long.MaxValue)]
    public void Un_montant_en_centimes_fait_l_aller_retour_exact_dans_une_colonne_INTEGER(long cents)
    {
        using var temp = new TemporaryDatabase();
        CreateConventionTables(temp);
        var original = Money.FromCents(cents);

        temp.Database.InTransaction((connection, _) =>
            connection.Execute("INSERT INTO test_amounts (id, amount_cents) VALUES (1, $cents)", ("$cents", original.Cents)));

        using var reader = temp.Database.OpenConnection();
        var stored = reader.Scalar<long>("SELECT amount_cents FROM test_amounts WHERE id = 1");

        Assert.Equal(cents, stored);
        Assert.Equal(original, Money.FromCents(stored));
        Assert.Equal(cents, Money.FromCents(stored).Cents);
        Assert.Equal("integer", reader.Scalar<string>("SELECT typeof(amount_cents) FROM test_amounts WHERE id = 1"));
    }

    [Theory]
    [InlineData(1, 1, 1, "0001-01-01")]
    [InlineData(9999, 12, 31, "9999-12-31")]
    [InlineData(2024, 2, 29, "2024-02-29")]
    [InlineData(2000, 2, 29, "2000-02-29")]
    [InlineData(2023, 2, 28, "2023-02-28")]
    [InlineData(2026, 11, 3, "2026-11-03")]
    public void Une_date_calendaire_est_stockee_en_texte_ISO_et_relue_a_l_identique(int year, int month, int day, string expectedText)
    {
        using var temp = new TemporaryDatabase();
        CreateConventionTables(temp);
        var original = new DateOnly(year, month, day);

        var text = original.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        temp.Database.InTransaction((connection, _) =>
            connection.Execute("INSERT INTO test_days (id, day) VALUES (1, $day)", ("$day", text)));

        using var reader = temp.Database.OpenConnection();
        var stored = reader.Scalar<string>("SELECT day FROM test_days WHERE id = 1");

        Assert.Equal(expectedText, text);
        Assert.Equal(expectedText, stored);
        Assert.Equal("text", reader.Scalar<string>("SELECT typeof(day) FROM test_days WHERE id = 1"));
        Assert.Equal(original, DateOnly.ParseExact(stored, "yyyy-MM-dd", CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("fr-FR")]
    [InlineData("en-US")]
    public void Le_texte_de_la_date_ne_depend_pas_de_la_culture_de_la_machine(string cultureName)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);

            var text = new DateOnly(2024, 2, 29).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            Assert.Equal("2024-02-29", text);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Aucune_colonne_des_tables_de_test_n_est_de_type_REAL()
    {
        using var temp = new TemporaryDatabase();
        CreateConventionTables(temp);

        using var connection = temp.Database.OpenConnection();
        var columnTypes = new List<string>();

        using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT m.name || '.' || c.name || ':' || upper(c.type) " +
                "FROM sqlite_master AS m, pragma_table_info(m.name) AS c " +
                "WHERE m.type = 'table' AND m.name LIKE 'test_%'";

            using var reader = command.ExecuteReader();
            while (reader.Read())
                columnTypes.Add(reader.GetString(0));
        }

        Assert.Equal(4, columnTypes.Count);
        Assert.Contains("test_amounts.amount_cents:INTEGER", columnTypes);
        Assert.Contains("test_days.day:TEXT", columnTypes);
        Assert.DoesNotContain(columnTypes, type => type.EndsWith(":REAL", StringComparison.Ordinal)
            || type.EndsWith(":FLOAT", StringComparison.Ordinal)
            || type.EndsWith(":DOUBLE", StringComparison.Ordinal));
    }

    [Fact]
    public void Les_cles_etrangeres_sont_effectivement_actives_pour_les_tables_de_test()
    {
        using var temp = new TemporaryDatabase();
        temp.Database.InTransaction((connection, _) =>
        {
            connection.Execute("CREATE TABLE test_owners (id INTEGER PRIMARY KEY)");
            connection.Execute("CREATE TABLE test_items (id INTEGER PRIMARY KEY, owner_id INTEGER NOT NULL REFERENCES test_owners(id))");
        });

        Assert.Throws<SqliteException>(() =>
            temp.Database.InTransaction((connection, _) =>
                connection.Execute("INSERT INTO test_items (id, owner_id) VALUES (1, 42)")));

        using var reader = temp.Database.OpenConnection();
        Assert.Equal(0, reader.Scalar<long>("SELECT COUNT(*) FROM test_items"));
    }
}
