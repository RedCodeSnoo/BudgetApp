using System.Text.RegularExpressions;
using BudgetApp.Desktop.Startup;
using BudgetApp.Infrastructure.Persistence;
using BudgetApp.Infrastructure.Persistence.Migrations;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Messages de la fenêtre d'erreur de démarrage. StartupProblems.cs est compilé dans ce projet (voir BudgetApp.Tests.csproj) :
// la fenêtre elle-même (XAML) n'est pas testée automatiquement.
public class StartupProblemsTests
{
    private static readonly DataLocation Location = new(Path.Combine(Path.GetTempPath(), "BudgetAppTests-messages"));

    private static StartupProblem For(DatabaseOpenStatus status, Exception? error = null, string? copy = null, MigrationResult? migration = null) =>
        StartupProblems.ForDatabase(new DatabaseOpenResult(status, migration, copy, error), Location);

    public static TheoryData<DatabaseOpenStatus> FailureStatuses => new()
    {
        DatabaseOpenStatus.TooNew,
        DatabaseOpenStatus.Unrecognized,
        DatabaseOpenStatus.Corrupt,
        DatabaseOpenStatus.Inaccessible,
        DatabaseOpenStatus.SafetyCopyFailed,
        DatabaseOpenStatus.MigrationFailed,
        (DatabaseOpenStatus)999,
    };

    [Theory]
    [MemberData(nameof(FailureStatuses))]
    public void Chaque_echec_a_un_titre_un_message_des_details_et_une_ligne_de_trace(DatabaseOpenStatus status)
    {
        var problem = For(status);

        Assert.False(string.IsNullOrWhiteSpace(problem.Title));
        Assert.False(string.IsNullOrWhiteSpace(problem.Message));
        Assert.Contains("Statut : " + status, problem.Details);
        Assert.Contains(Location.DatabasePath, problem.Details);
        Assert.Contains(status.ToString(), problem.LogLine);
    }

    [Theory]
    [MemberData(nameof(FailureStatuses))]
    public void Aucun_message_ne_propose_de_supprimer_de_recreer_ou_de_reinitialiser_les_donnees(DatabaseOpenStatus status)
    {
        var problem = For(status, copy: @"C:\copie.db");
        var text = problem.Title + " " + problem.Message;

        Assert.DoesNotMatch(new Regex(@"(?<!\bne )(?<!\bne le )(?<!\bne les )\bsupprimez\b", RegexOptions.IgnoreCase), text);
        foreach (var forbidden in new[] { "recréer", "recréez", "réinitialis", "effacez", "écrasez", "repartir de zéro" })
            Assert.DoesNotContain(forbidden, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Une_base_trop_recente_demande_une_version_plus_recente()
    {
        var problem = For(DatabaseOpenStatus.TooNew);

        Assert.Contains("version plus récente", problem.Message);
        Assert.Contains("Installez la dernière version", problem.Message);
    }

    [Fact]
    public void Un_fichier_non_reconnu_ou_corrompu_est_a_conserver_sans_affirmer_qu_il_est_intact()
    {
        var unrecognized = For(DatabaseOpenStatus.Unrecognized);
        var corrupt = For(DatabaseOpenStatus.Corrupt);

        Assert.Contains("ne le supprimez pas", unrecognized.Message);
        Assert.Contains("n'a pas cherché à le modifier", unrecognized.Message);
        Assert.Contains("endommagé", corrupt.Message);
        Assert.Contains("backups", corrupt.Message);
        Assert.DoesNotContain("intact", unrecognized.Message + corrupt.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Les_trois_formes_d_inaccessibilite_ont_des_messages_distincts()
    {
        var locked = For(DatabaseOpenStatus.Inaccessible, new SqliteException("x", 5));
        var denied = For(DatabaseOpenStatus.Inaccessible, new UnauthorizedAccessException());
        var other = For(DatabaseOpenStatus.Inaccessible, new IOException());

        Assert.Equal(3, new[] { locked.Title, denied.Title, other.Title }.Distinct().Count());
        Assert.Contains("autre fenêtre de BudgetApp", locked.Message);
        Assert.Contains("refuse", denied.Message);
        Assert.Contains("n'a pas pu lire", other.Message);
    }

    [Fact]
    public void Une_copie_de_securite_impossible_indique_que_la_mise_a_jour_n_a_pas_ete_lancee()
    {
        var problem = For(DatabaseOpenStatus.SafetyCopyFailed, new IOException());

        Assert.Contains("n'a donc pas été lancée", problem.Message);
        Assert.Contains(Location.BackupDirectory, problem.Message);
    }

    [Fact]
    public void Un_echec_de_migration_presente_le_chemin_de_la_copie_si_elle_existe()
    {
        var withCopy = For(DatabaseOpenStatus.MigrationFailed, new SqliteException("x", 1), @"C:\sauvegardes\copie.db");
        var withoutCopy = For(DatabaseOpenStatus.MigrationFailed, new SqliteException("x", 1));

        Assert.Contains(@"C:\sauvegardes\copie.db", withCopy.Message);
        Assert.Contains(@"Copie de sécurité : C:\sauvegardes\copie.db", withCopy.Details);
        Assert.Contains("Aucune copie de sécurité n'a été nécessaire", withoutCopy.Message);
        Assert.DoesNotContain("Copie de sécurité :", withoutCopy.Details);
    }

    [Fact]
    public void Les_details_donnent_la_migration_en_echec_et_le_code_sqlite()
    {
        var failed = new Migration(2, "cassee", "SELECT 1;");
        var migration = new MigrationResult(MigrationStatus.Failed, 1, 1, [], failed, null);

        var problem = For(DatabaseOpenStatus.MigrationFailed, new SqliteException("x", 19), migration: migration);

        Assert.Contains("Migration en échec : version 2", problem.Details);
        Assert.Contains("Code SQLite : 19", problem.Details);
        Assert.Contains("Erreur : SqliteException", problem.Details);
    }

    [Fact]
    public void Ni_les_details_ni_la_trace_ne_contiennent_le_texte_du_message_d_erreur_et_la_trace_ne_contient_aucun_chemin()
    {
        var problem = For(DatabaseOpenStatus.Inaccessible, new IOException("TEXTE-SENSIBLE-DU-MESSAGE"), @"C:\Users\quelquun\copie.db");

        Assert.DoesNotContain("TEXTE-SENSIBLE", problem.Details);
        Assert.DoesNotContain("TEXTE-SENSIBLE", problem.LogLine);
        Assert.DoesNotContain(Location.RootDirectory, problem.LogLine);
        Assert.DoesNotContain("Users", problem.LogLine);
        Assert.Contains("IOException", problem.LogLine);
    }

    [Fact]
    public void Un_statut_inconnu_donne_un_message_generique_sur_qui_n_affirme_aucun_succes()
    {
        var problem = For((DatabaseOpenStatus)999);

        Assert.Contains("s'arrête par précaution", problem.Message);
        Assert.Contains("n'a supprimé aucune donnée", problem.Message);
        Assert.Contains("Statut : 999", problem.Details);
    }

    [Theory]
    [InlineData(DataDirectoryProblem.MissingValue, "suivi d'un chemin")]
    [InlineData(DataDirectoryProblem.Duplicate, "qu'une seule fois")]
    [InlineData(DataDirectoryProblem.UnrecognizedForm, "--data-dir <chemin absolu>")]
    [InlineData(DataDirectoryProblem.NotAbsolute, "absolu")]
    [InlineData(DataDirectoryProblem.InvalidCharacters, "caractères non valides")]
    [InlineData(DataDirectoryProblem.IsFile, "un fichier, pas un dossier")]
    [InlineData(DataDirectoryProblem.UnknownOption, "n'existe pas")]
    [InlineData(DataDirectoryProblem.UnexpectedArgument, "n'est pas attendu")]
    public void Chaque_probleme_de_data_dir_a_un_message_clair_et_aucune_donnee_n_est_ouverte(DataDirectoryProblem problem, string expectedText)
    {
        var option = new DataDirectoryOptionResult(DataDirectoryOptionStatus.Invalid, null, problem, @"C:\valeur");

        var result = StartupProblems.ForDataDirectory(option);

        Assert.Equal("Paramètre de démarrage invalide", result.Title);
        Assert.Contains(expectedText, result.Message);
        Assert.Contains("Aucune donnée n'a été ouverte ni modifiée", result.Message);
        Assert.Contains(@"Valeur reçue : C:\valeur", result.Details);
        Assert.Contains(problem.ToString(), result.LogLine);
    }

    [Theory]
    [InlineData(DataDirectoryProblem.UnknownOption, "--datadir")]
    [InlineData(DataDirectoryProblem.UnexpectedArgument, "valeur-superflue")]
    public void Une_option_ou_un_argument_refuse_est_nomme_dans_le_message_et_la_syntaxe_correcte_est_rappelee(DataDirectoryProblem problem, string argument)
    {
        var option = new DataDirectoryOptionResult(DataDirectoryOptionStatus.Invalid, null, problem, argument);

        var result = StartupProblems.ForDataDirectory(option);

        Assert.Contains("« " + argument + " »", result.Message);
        Assert.Contains("--data-dir <chemin absolu>", result.Message);
        Assert.Contains("Aucune donnée n'a été ouverte ni modifiée", result.Message);
    }

    [Fact]
    public void Des_arguments_nuls_sont_des_erreurs_de_programmation()
    {
        Assert.Throws<ArgumentNullException>(() => StartupProblems.ForDatabase(null!, Location));
        Assert.Throws<ArgumentNullException>(() => StartupProblems.ForDatabase(new DatabaseOpenResult(DatabaseOpenStatus.Corrupt, null, null, null), null!));
        Assert.Throws<ArgumentNullException>(() => StartupProblems.ForDataDirectory(null!));
    }
}
