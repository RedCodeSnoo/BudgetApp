using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// IsUsable décide si l'application peut démarrer ; AccessProblem classe les erreurs d'accès.
// Les scénarios réels utilisent des bases temporaires (TemporaryDatabase).
public class DatabaseOpenResultTests
{
    private static DatabaseOpenResult Result(DatabaseOpenStatus status, Exception? error = null) => new(status, null, null, error);

    [Theory]
    [InlineData(DatabaseOpenStatus.Ready, true)]
    [InlineData(DatabaseOpenStatus.Initialized, true)]
    [InlineData(DatabaseOpenStatus.Migrated, true)]
    [InlineData(DatabaseOpenStatus.TooNew, false)]
    [InlineData(DatabaseOpenStatus.Unrecognized, false)]
    [InlineData(DatabaseOpenStatus.Corrupt, false)]
    [InlineData(DatabaseOpenStatus.Inaccessible, false)]
    [InlineData(DatabaseOpenStatus.SafetyCopyFailed, false)]
    [InlineData(DatabaseOpenStatus.MigrationFailed, false)]
    [InlineData((DatabaseOpenStatus)9, false)]
    [InlineData((DatabaseOpenStatus)999, false)]
    [InlineData((DatabaseOpenStatus)(-1), false)]
    public void Seuls_Ready_Initialized_et_Migrated_sont_utilisables_une_valeur_inconnue_est_un_echec(DatabaseOpenStatus status, bool expected)
    {
        Assert.Equal(expected, Result(status).IsUsable);
    }

    [Fact]
    public void Le_test_d_utilisabilite_couvre_tous_les_statuts_existants()
    {
        // Si un statut est ajouté, ce test échoue et rappelle de décider s'il est utilisable ou bloquant.
        Assert.Equal(9, Enum.GetValues<DatabaseOpenStatus>().Length);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    public void Les_codes_SQLite_de_verrou_sont_classes_Locked(int code)
    {
        Assert.Equal(DatabaseAccessProblem.Locked, DatabaseAccessProblems.Classify(new SqliteException("x", code)));
    }

    [Theory]
    [InlineData(8)]
    [InlineData(3)]
    public void Les_codes_SQLite_de_lecture_seule_et_de_permission_sont_classes_AccessDenied(int code)
    {
        Assert.Equal(DatabaseAccessProblem.AccessDenied, DatabaseAccessProblems.Classify(new SqliteException("x", code)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(14)]
    [InlineData(26)]
    public void Les_autres_codes_SQLite_sont_classes_Other(int code)
    {
        Assert.Equal(DatabaseAccessProblem.Other, DatabaseAccessProblems.Classify(new SqliteException("x", code)));
    }

    [Fact]
    public void Les_erreurs_Windows_de_partage_sont_classees_Locked_et_l_acces_refuse_AccessDenied()
    {
        Assert.Equal(DatabaseAccessProblem.Locked, DatabaseAccessProblems.Classify(new IOException("x", unchecked((int)0x80070020))));
        Assert.Equal(DatabaseAccessProblem.Locked, DatabaseAccessProblems.Classify(new IOException("x", unchecked((int)0x80070021))));
        Assert.Equal(DatabaseAccessProblem.AccessDenied, DatabaseAccessProblems.Classify(new UnauthorizedAccessException("x")));
    }

    [Fact]
    public void Une_autre_exception_ou_aucune_erreur_est_classee_Other()
    {
        Assert.Equal(DatabaseAccessProblem.Other, DatabaseAccessProblems.Classify(new IOException("autre")));
        Assert.Equal(DatabaseAccessProblem.Other, DatabaseAccessProblems.Classify(new InvalidDataException("x")));
        Assert.Equal(DatabaseAccessProblem.Other, DatabaseAccessProblems.Classify(null));
        Assert.Equal(DatabaseAccessProblem.Other, Result(DatabaseOpenStatus.Ready).AccessProblem);
    }

    [Fact]
    public void L_ouverture_d_une_base_reellement_verrouillee_donne_Inaccessible_et_Locked()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var opener = new DatabaseOpener(temp.Location, new Infrastructure.Persistence.Migrations.MigrationRunner(StoredDatabase.Catalog(3)), TimeSpan.FromSeconds(1));

        DatabaseOpenResult result;
        using (var holder = temp.Database.OpenConnection())
        {
            holder.Execute("BEGIN EXCLUSIVE;");
            result = opener.Open();
        }

        Assert.Equal(DatabaseOpenStatus.Inaccessible, result.Status);
        Assert.False(result.IsUsable);
        Assert.Equal(DatabaseAccessProblem.Locked, result.AccessProblem);
    }

    [Fact]
    public void Un_fichier_en_lecture_seule_dont_la_migration_echoue_est_classe_AccessDenied()
    {
        using var temp = new TemporaryDatabase();
        StoredDatabase.Seed(temp, 1);
        var path = temp.Database.DatabasePath;
        var opener = new DatabaseOpener(temp.Location, new Infrastructure.Persistence.Migrations.MigrationRunner(StoredDatabase.Catalog(3)));
        File.SetAttributes(path, FileAttributes.ReadOnly);
        DatabaseOpenResult result;
        try
        {
            result = opener.Open();
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        var error = Assert.IsType<SqliteException>(result.Error);
        Assert.False(result.IsUsable);
        // SQLITE_READONLY (8) : SQLite ouvre un fichier protégé en lecture seule, puis refuse d'y écrire.
        Assert.Equal(8, error.SqliteErrorCode);
        Assert.Equal(DatabaseAccessProblem.AccessDenied, result.AccessProblem);
    }
}
