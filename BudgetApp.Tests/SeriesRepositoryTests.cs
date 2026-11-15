using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using BudgetApp.Infrastructure.Recurrences;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Tests;

// Protège le stockage des séries et la génération des occurrences (§8.5.3, §8.5.4) : rattrapage atomique, clé unique, occurrence supprimée
// jamais regénérée, suspension et reprise, arrêt, modification sans effet sur le passé, suppression qui garde les opérations, comptes archivés
// ou supprimés, catégorie supprimée. Base temporaire dédiée.
public sealed class SeriesRepositoryTests : IDisposable
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private readonly OperationsDatabase _db = new();
    private readonly SeriesRepository _series;

    public SeriesRepositoryTests() => _series = new SeriesRepository(_db.Database);

    public void Dispose() => _db.Dispose();

    private static SeriesInput Input(long account, DateOnly start, OperationType type = OperationType.Expense, long? destination = null, long? category = null, DateOnly? end = null, Recurrence? recurrence = null, string description = "Loyer", long cents = 80000) =>
        new(type, description, Money.FromCents(cents), account, destination, category, "note", start, end, recurrence ?? Recurrence.Monthly);

    private Series Create(SeriesInput input, DateOnly today)
    {
        var result = _series.Create(input, today);
        Assert.True(result.IsSaved, $"{result.Status} {string.Join(",", result.OperationErrors)} {string.Join(",", result.SeriesErrors)}");
        return result.Series!;
    }

    [Fact]
    public void Creer_une_serie_dont_le_debut_est_passe_genere_les_occurrences_retroactives()
    {
        var account = _db.NewAccount("Courant");
        var category = _db.NewCategory("Logement");

        var result = _series.Create(Input(account.Id, D(2026, 8, 31), category: category.Id), D(2026, 11, 4));

        Assert.True(result.IsSaved);
        Assert.Equal(3, result.GeneratedCount);
        var operations = _db.Operations.GetOperations().OrderBy(o => o.Date).ToList();
        Assert.Equal([D(2026, 8, 31), D(2026, 9, 30), D(2026, 10, 31)], operations.Select(o => o.Date));
        Assert.All(operations, o =>
        {
            Assert.Equal(80000, o.Amount.Cents);
            Assert.Equal(category.Id, o.CategoryId);
            Assert.Equal("Loyer", o.Description);
            Assert.Equal("note", o.Note);
        });
        Assert.Equal(operations.Select(o => o.Id).ToHashSet(), _series.GetGeneratedOperationIds());
    }

    [Fact]
    public void Une_serie_future_ne_genere_rien_avant_sa_date()
    {
        var account = _db.NewAccount("Courant");

        var result = _series.Create(Input(account.Id, D(2026, 12, 1)), D(2026, 11, 4));

        Assert.Equal(0, result.GeneratedCount);
        Assert.Empty(_db.Operations.GetOperations());
        Assert.Equal(1, _series.GenerateDue(D(2026, 12, 1)));
        Assert.Equal(0, _series.GenerateDue(D(2026, 12, 1)));
        Assert.Equal(D(2026, 12, 1), _db.Operations.GetOperations().Single().Date);
    }

    [Fact]
    public void Le_rattrapage_apres_plusieurs_mois_d_absence_cree_toutes_les_echeances_une_seule_fois()
    {
        var account = _db.NewAccount("Courant");
        Create(Input(account.Id, D(2026, 1, 15)), D(2026, 1, 15));

        Assert.Equal(4, _series.GenerateDue(D(2026, 5, 20)));
        Assert.Equal(0, _series.GenerateDue(D(2026, 5, 20)));
        Assert.Equal(5, _db.Operations.GetOperations().Count);
    }

    [Fact]
    public void Une_occurrence_supprimee_n_est_jamais_generee_de_nouveau()
    {
        var account = _db.NewAccount("Courant");
        Create(Input(account.Id, D(2026, 9, 1)), D(2026, 11, 4));
        var october = _db.Operations.GetOperations().Single(o => o.Date == D(2026, 10, 1));

        _db.Operations.DeleteOperation(october.Id);
        _series.GenerateDue(D(2026, 11, 4));

        Assert.DoesNotContain(_db.Operations.GetOperations(), o => o.Date == D(2026, 10, 1));
        var occurrence = _series.GetOccurrences(_series.GetSeries().Single().Id).Single(o => o.PlannedDate == D(2026, 10, 1));
        Assert.Null(occurrence.OperationId);
    }

    [Fact]
    public void Une_occurrence_modifiee_garde_ses_modifications()
    {
        var account = _db.NewAccount("Courant");
        Create(Input(account.Id, D(2026, 11, 1)), D(2026, 11, 4));
        var operation = _db.Operations.GetOperations().Single();

        var updated = _db.Operations.UpdateOperation(
            operation.Id, OperationTestData.Input(OperationType.Expense, "Loyer novembre", 81000, D(2026, 11, 3), account.Id), D(2026, 11, 4));
        Assert.True(updated.IsSaved);
        _series.GenerateDue(D(2026, 11, 4));

        var only = _db.Operations.GetOperations().Single();
        Assert.Equal(81000, only.Amount.Cents);
        Assert.Equal(D(2026, 11, 3), only.Date);
    }

    [Fact]
    public void La_cle_serie_et_date_prevue_est_unique_en_base()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 11, 1)), D(2026, 11, 4));

        using var connection = _db.Database.OpenConnection();
        using var command = connection.CreateCommand();
        command.CommandText = $"INSERT INTO series_occurrences (series_id, planned_date) VALUES ({series.Id}, '2026-11-01');";
        Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
    }

    [Fact]
    public void Suspendre_puis_reprendre_ignore_les_echeances_manquees()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 1, 10)), D(2026, 1, 10));

        Assert.True(_series.ChangeState(series.Id, SeriesState.Suspended, D(2026, 1, 20)).IsSaved);
        Assert.Equal(0, _series.GenerateDue(D(2026, 4, 1)));
        var resumed = _series.ChangeState(series.Id, SeriesState.Active, D(2026, 4, 1));

        Assert.True(resumed.IsSaved);
        Assert.Equal(0, resumed.GeneratedCount);
        Assert.Equal(1, _series.GenerateDue(D(2026, 4, 10)));
        Assert.Equal([D(2026, 1, 10), D(2026, 4, 10)], _db.Operations.GetOperations().Select(o => o.Date).OrderBy(d => d));
    }

    [Fact]
    public void Reprendre_le_jour_d_une_echeance_la_genere()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 1, 10)), D(2026, 1, 10));
        _series.ChangeState(series.Id, SeriesState.Suspended, D(2026, 1, 20));

        var resumed = _series.ChangeState(series.Id, SeriesState.Active, D(2026, 3, 10));

        Assert.Equal(1, resumed.GeneratedCount);
    }

    [Fact]
    public void Arreter_puis_reactiver_fonctionne_et_les_transitions_impossibles_sont_refusees()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 12, 1)), D(2026, 11, 4));

        Assert.Equal(SeriesSaveStatus.StateChangeRefused, _series.ChangeState(series.Id, SeriesState.Active, D(2026, 11, 4)).Status);
        Assert.True(_series.ChangeState(series.Id, SeriesState.Stopped, D(2026, 11, 4)).IsSaved);
        Assert.Equal(SeriesSaveStatus.StateChangeRefused, _series.ChangeState(series.Id, SeriesState.Suspended, D(2026, 11, 4)).Status);
        Assert.Equal(0, _series.GenerateDue(D(2027, 1, 5)));
        Assert.Equal(SeriesState.Active, _series.ChangeState(series.Id, SeriesState.Active, D(2027, 1, 5)).Series!.State);
        Assert.Equal(SeriesSaveStatus.NotFound, _series.ChangeState(999, SeriesState.Stopped, D(2027, 1, 5)).Status);
    }

    [Fact]
    public void Modifier_une_serie_ne_change_pas_les_operations_deja_generees_ni_ne_cree_de_passe()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 10, 1)), D(2026, 11, 4));

        var updated = _series.Update(series.Id, Input(account.Id, D(2026, 1, 15), cents: 90000, description: "Nouveau loyer"), D(2026, 11, 4));

        Assert.True(updated.IsSaved);
        Assert.Equal(D(2026, 11, 5), updated.Series!.ResumeFrom);
        Assert.Equal(0, _series.GenerateDue(D(2026, 11, 4)));
        Assert.All(_db.Operations.GetOperations(), o => Assert.Equal(80000, o.Amount.Cents));
        Assert.Equal(1, _series.GenerateDue(D(2026, 11, 15)));
        Assert.Contains(_db.Operations.GetOperations(), o => o.Amount.Cents == 90000 && o.Date == D(2026, 11, 15) && o.Description == "Nouveau loyer");
    }

    [Fact]
    public void Le_type_d_une_serie_ne_change_pas_et_une_saisie_invalide_est_refusee()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 12, 1)), D(2026, 11, 4));

        Assert.Equal(SeriesSaveStatus.TypeChangeRefused, _series.Update(series.Id, Input(account.Id, D(2026, 12, 1), OperationType.Income), D(2026, 11, 4)).Status);
        Assert.Equal(SeriesSaveStatus.Invalid, _series.Update(series.Id, Input(account.Id, D(2026, 12, 1), cents: 0), D(2026, 11, 4)).Status);
        Assert.Equal(SeriesSaveStatus.NotFound, _series.Update(999, Input(account.Id, D(2026, 12, 1)), D(2026, 11, 4)).Status);
        var invalid = _series.Create(Input(account.Id, D(2026, 12, 1), end: D(2026, 11, 1)), D(2026, 11, 4));
        Assert.Contains(SeriesError.EndBeforeStart, invalid.SeriesErrors);
        Assert.Single(_series.GetSeries());
    }

    [Fact]
    public void Supprimer_une_serie_garde_les_operations_generees()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 9, 1)), D(2026, 11, 4));

        Assert.True(_series.Delete(series.Id));

        Assert.Empty(_series.GetSeries());
        Assert.Equal(3, _db.Operations.GetOperations().Count);
        Assert.Empty(_series.GetGeneratedOperationIds());
        Assert.False(_series.Delete(series.Id));
    }

    [Fact]
    public void Un_virement_recurrent_cree_une_seule_ligne_par_occurrence()
    {
        var a = _db.NewAccount("A");
        var b = _db.NewAccount("B");

        Create(Input(a.Id, D(2026, 10, 1), OperationType.Transfer, b.Id, description: "Épargne"), D(2026, 11, 4));

        var operations = _db.Operations.GetOperations();
        Assert.Equal(2, operations.Count);
        Assert.All(operations, o => Assert.Equal((OperationType.Transfer, a.Id, (long?)b.Id), (o.Type, o.AccountId!.Value, o.DestinationAccountId)));
    }

    [Fact]
    public void Une_serie_dont_le_compte_est_archive_est_suspendue_puis_reprend_sans_rattraper()
    {
        var account = _db.NewAccount("Courant");
        var series = Create(Input(account.Id, D(2026, 1, 5)), D(2026, 1, 5));
        _db.Accounts.Archive(account.Id);

        Assert.Equal(0, _series.GenerateDue(D(2026, 3, 1)));
        Assert.True(_series.GetSeries().Single().AutoSuspended);
        _db.Accounts.Reactivate(account.Id);
        Assert.Equal(0, _series.GenerateDue(D(2026, 4, 1)));
        var after = _series.GetSeries().Single();
        Assert.False(after.AutoSuspended);
        Assert.Equal(D(2026, 4, 1), after.ResumeFrom);
        Assert.Equal(1, _series.GenerateDue(D(2026, 4, 5)));
        Assert.Equal([D(2026, 1, 5), D(2026, 4, 5)], _db.Operations.GetOperations().Select(o => o.Date).OrderBy(d => d));
        Assert.Equal(SeriesState.Active, after.State);
        _ = series;
    }

    [Fact]
    public void Un_virement_recurrent_dont_le_compte_destinataire_est_archive_est_suspendu()
    {
        var a = _db.NewAccount("A");
        var b = _db.NewAccount("B");
        Create(Input(a.Id, D(2026, 12, 1), OperationType.Transfer, b.Id), D(2026, 11, 4));
        _db.Accounts.Archive(b.Id);

        Assert.Equal(0, _series.GenerateDue(D(2026, 12, 1)));
        Assert.Empty(_db.Operations.GetOperations());
    }

    [Fact]
    public void Supprimer_le_compte_supprime_ses_series()
    {
        var a = _db.NewAccount("A");
        var b = _db.NewAccount("B");
        Create(Input(a.Id, D(2026, 12, 1)), D(2026, 11, 4));
        Create(Input(a.Id, D(2026, 12, 1), OperationType.Transfer, b.Id), D(2026, 11, 4));

        Assert.True(_db.Accounts.DeleteAccount(b.Id));
        Assert.Single(_series.GetSeries());
        Assert.True(_db.Accounts.DeleteAccount(a.Id));
        Assert.Empty(_series.GetSeries());
    }

    [Fact]
    public void Supprimer_la_categorie_laisse_la_serie_sans_categorie_et_une_categorie_utilisee_par_une_serie_est_signalee()
    {
        var account = _db.NewAccount("Courant");
        var category = _db.NewCategory("Logement");
        Create(Input(account.Id, D(2026, 12, 1), category: category.Id), D(2026, 11, 4));

        Assert.True(_db.Operations.IsCategoryUsed(category.Id));
        Assert.True(_db.Categories.DeleteCategory(category.Id));

        Assert.Null(_series.GetSeries().Single().CategoryId);
        Assert.Equal(1, _series.GenerateDue(D(2026, 12, 1)));
        Assert.Null(_db.Operations.GetOperations().Single().CategoryId);
    }

    [Fact]
    public void La_generation_ecrit_tout_le_lot_ou_rien()
    {
        var account = _db.NewAccount("Courant");
        Create(Input(account.Id, D(2026, 12, 1), recurrence: Recurrence.Daily), D(2026, 11, 4));
        using (var connection = _db.Database.OpenConnection())
        using (var command = connection.CreateCommand())
        {
            // Une occurrence au milieu du lot échouera à l'insertion de sa clé : tout le lot doit être annulé.
            command.CommandText = """
                CREATE TRIGGER fail_on_fifth BEFORE INSERT ON series_occurrences
                WHEN NEW.planned_date = '2026-12-05' BEGIN SELECT RAISE(ABORT, 'panne simulée'); END;
                """;
            command.ExecuteNonQuery();
        }

        Assert.ThrowsAny<SqliteException>(() => _series.GenerateDue(D(2026, 12, 10)));

        Assert.Empty(_db.Operations.GetOperations());
        Assert.Empty(_series.GetOccurrences(_series.GetSeries().Single().Id));
    }

    [Fact]
    public void Les_series_sont_lues_avec_tous_leurs_champs()
    {
        var account = _db.NewAccount("Courant");
        var created = Create(Input(account.Id, D(2026, 12, 31), end: D(2027, 12, 31), recurrence: new Recurrence(RecurrenceUnit.Week, 2)), D(2026, 11, 4));

        var read = _series.GetSeries().Single();

        Assert.Equal(created, read);
        Assert.Equal(new Recurrence(RecurrenceUnit.Week, 2), read.Recurrence);
        Assert.Equal(D(2027, 12, 31), read.EndDate);
        Assert.Equal(D(2026, 11, 4), read.CreatedOn);
        Assert.Null(read.ResumeFrom);
    }
}
