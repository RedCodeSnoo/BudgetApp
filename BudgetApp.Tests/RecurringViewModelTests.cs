using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Recurrences;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la page « Opérations récurrentes » et son formulaire (phase 11) : liste, états, prochaine occurrence, création avec annonce des
// occurrences rétroactives, modification, suspension, reprise, arrêt avec confirmation, suppression, historique, saisie invalide, et les
// prochaines occurrences proposées au tableau de bord. Aujourd'hui : 4 novembre 2026.
public class RecurringViewModelTests
{
    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private sealed class Harness : IDisposable
    {
        public OperationsDatabase Db { get; } = new();
        public DialogLog Log { get; } = new();
        public SeriesRepository Series { get; }
        public List<SeriesFormViewModel> Forms { get; } = [];
        public Func<SeriesFormViewModel, Task<bool>>? OnForm { get; set; }

        public Harness() => Series = new SeriesRepository(Db.Database);

        public RecurringViewModel Page() => new(Series, Db.Accounts, Db.Categories, Db.Operations, new FixedClock(Today), form =>
        {
            Forms.Add(form);
            return OnForm?.Invoke(form) ?? Task.FromResult(false);
        }, Log.ShowMessage, Log.Confirm);

        public Series NewSeries(long account, DateOnly start, OperationType type = OperationType.Expense, long? destination = null, string description = "Loyer")
        {
            var result = Series.Create(new SeriesInput(type, description, Money.FromCents(80000), account, destination, null, null, start, null, Recurrence.Monthly), Today);
            Assert.True(result.IsSaved);
            return result.Series!;
        }

        public void Dispose() => Db.Dispose();
    }

    private static Func<SeriesFormViewModel, Task<bool>> Fill(Action<SeriesFormViewModel> fill) => async form =>
    {
        var closed = false;
        form.CloseRequested += result => closed = result;
        fill(form);
        await form.SaveCommand.ExecuteAsync(null);
        return closed;
    };

    [Fact]
    public void Sans_serie_la_page_est_vide_et_la_creation_demande_un_compte_actif()
    {
        using var h = new Harness();

        var page = h.Page();

        Assert.True(page.IsEmpty);
        Assert.False(page.CanCreate);
        h.Db.NewAccount("Courant");
        page.Refresh();
        Assert.True(page.CanCreate);
    }

    [Fact]
    public void Une_serie_est_affichee_avec_son_etat_sa_periodicite_et_sa_prochaine_occurrence()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant");
        h.NewSeries(account.Id, D(2026, 10, 31));

        var row = Assert.Single(h.Page().Rows);

        Assert.Equal("Loyer", row.Description);
        Assert.Equal("Active", row.StateText);
        Assert.Equal("Tous les mois", row.RecurrenceText);
        Assert.Equal("Prochaine : 30/11/2026", row.NextText);
        Assert.StartsWith("−", row.AmountText);
        Assert.Equal("Dépense · Courant", row.Detail);
        Assert.Equal(5, row.Upcoming.Count);
        Assert.Equal("30/11/2026", row.Upcoming[0].DateText);
        Assert.True(row.CanSuspend);
        Assert.False(row.CanResume);
    }

    [Fact]
    public async Task Creer_une_serie_au_debut_passe_annonce_et_confirme_les_occurrences_creees()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant");
        h.Log.ConfirmationAnswer = true;
        h.OnForm = Fill(form =>
        {
            form.AmountText = "800,00";
            form.Description = "Loyer";
            form.StartDateText = "05/09/2026";
        });
        var page = h.Page();

        await page.CreateCommand.ExecuteAsync(null);

        // Le 5 septembre et le 5 octobre sont passés ; le 5 novembre est à venir (aujourd'hui : 4 novembre).
        Assert.Contains("2 opérations seront créées", Assert.Single(h.Log.Confirmations).Message);
        Assert.Equal(("Opérations récurrentes", "2 opérations récurrentes ont été créées."), Assert.Single(h.Log.Messages));
        Assert.Equal(2, h.Db.Operations.GetOperations().Count);
        Assert.Single(page.Rows);
    }

    [Fact]
    public async Task Refuser_l_annonce_retroactive_n_enregistre_rien()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant");
        h.Log.ConfirmationAnswer = false;
        h.OnForm = Fill(form =>
        {
            form.AmountText = "800,00";
            form.Description = "Loyer";
            form.StartDateText = "05/09/2026";
        });

        await h.Page().CreateCommand.ExecuteAsync(null);

        Assert.Empty(h.Series.GetSeries());
        Assert.Empty(h.Db.Operations.GetOperations());
    }

    [Fact]
    public async Task Une_serie_future_est_creee_sans_confirmation_ni_operation()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant");
        h.OnForm = Fill(form =>
        {
            form.AmountText = "12,99";
            form.Description = "Abonnement";
            form.StartDateText = "10/11/2026";
            form.SelectedPreset = form.PresetChoices.Single(p => p.Label == "Annuelle");
            form.EndDateText = "10/11/2030";
        });

        await h.Page().CreateCommand.ExecuteAsync(null);

        Assert.Empty(h.Log.Confirmations);
        Assert.Empty(h.Log.Messages);
        var series = Assert.Single(h.Series.GetSeries());
        Assert.Equal(Recurrence.Yearly, series.Recurrence);
        Assert.Equal(D(2030, 11, 10), series.EndDate);
        Assert.Equal(1299, series.Amount.Cents);
    }

    [Fact]
    public async Task Une_periodicite_personnalisee_et_un_virement_sont_enregistres()
    {
        using var h = new Harness();
        var a = h.Db.NewAccount("A");
        var b = h.Db.NewAccount("B");
        h.OnForm = Fill(form =>
        {
            form.TypeOptions.Single(t => t.Type == OperationType.Transfer).SelectCommand.Execute(null);
            form.AmountText = "50";
            form.Description = "Épargne";
            form.StartDateText = "20/11/2026";
            form.SelectedPreset = form.PresetChoices.Single(p => p.Recurrence is null);
            form.IntervalText = "2";
            form.SelectedUnit = form.UnitChoices.Single(u => u.Unit == RecurrenceUnit.Week);
        });

        await h.Page().CreateCommand.ExecuteAsync(null);

        var series = Assert.Single(h.Series.GetSeries());
        Assert.Equal(new Recurrence(RecurrenceUnit.Week, 2), series.Recurrence);
        Assert.Equal((OperationType.Transfer, a.Id, (long?)b.Id), (series.Type, series.AccountId, series.DestinationAccountId));
        Assert.Null(series.CategoryId);
    }

    [Fact]
    public async Task Les_saisies_invalides_sont_signalees_sous_les_champs()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant");
        SeriesFormViewModel? seen = null;
        h.OnForm = Fill(form =>
        {
            seen = form;
            form.AmountText = "abc";
            form.StartDateText = "31/02/2026";
            form.EndDateText = "demain";
            form.SelectedPreset = form.PresetChoices.Single(p => p.Recurrence is null);
            form.IntervalText = "0";
        });

        await h.Page().CreateCommand.ExecuteAsync(null);

        Assert.True(seen!.HasAmountError);
        Assert.True(seen.HasStartDateError);
        Assert.True(seen.HasEndDateError);
        Assert.True(seen.HasIntervalError);
        Assert.Empty(h.Series.GetSeries());
    }

    [Fact]
    public async Task Une_date_de_fin_avant_le_debut_et_une_description_vide_sont_refusees_par_les_regles()
    {
        using var h = new Harness();
        h.Db.NewAccount("Courant");
        SeriesFormViewModel? seen = null;
        h.OnForm = Fill(form =>
        {
            seen = form;
            form.AmountText = "10";
            form.Description = "  ";
            form.StartDateText = "10/12/2026";
            form.EndDateText = "01/12/2026";
        });

        await h.Page().CreateCommand.ExecuteAsync(null);

        Assert.Equal("La date de fin ne peut pas précéder la date de début.", seen!.EndDateError);
        Assert.True(seen.HasDescriptionError);
        Assert.Empty(h.Series.GetSeries());
    }

    [Fact]
    public async Task Modifier_une_serie_garde_son_type_et_previent_que_le_passe_ne_change_pas()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant");
        h.NewSeries(account.Id, D(2026, 11, 1));
        SeriesFormViewModel? seen = null;
        h.OnForm = Fill(form =>
        {
            seen = form;
            form.AmountText = "850,00";
        });
        var page = h.Page();

        await page.Rows[0].EditCommand.ExecuteAsync(null);

        Assert.True(seen!.IsEditing);
        Assert.False(seen.ShowTypeChoice);
        Assert.Equal("Dépense", seen.TypeText);
        Assert.Equal(85000, h.Series.GetSeries().Single().Amount.Cents);
        Assert.Equal(80000, h.Db.Operations.GetOperations().Single().Amount.Cents);
    }

    [Fact]
    public async Task Suspendre_reprendre_arreter_et_reactiver_depuis_la_page()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant");
        h.NewSeries(account.Id, D(2026, 12, 1));
        var page = h.Page();

        await page.Rows[0].SuspendCommand.ExecuteAsync(null);
        Assert.Equal("Suspendue", page.Rows[0].StateText);
        Assert.True(page.Rows[0].CanResume);
        Assert.Equal("Aucune occurrence à venir", page.Rows[0].NextText);

        await page.Rows[0].ResumeCommand.ExecuteAsync(null);
        Assert.Equal("Active", page.Rows[0].StateText);

        h.Log.ConfirmationAnswer = false;
        await page.Rows[0].StopCommand.ExecuteAsync(null);
        Assert.Equal("Active", page.Rows[0].StateText);

        h.Log.ConfirmationAnswer = true;
        await page.Rows[0].StopCommand.ExecuteAsync(null);
        Assert.Equal("Arrêtée", page.Rows[0].StateText);
        Assert.True(page.Rows[0].CanReactivate);

        await page.Rows[0].ReactivateCommand.ExecuteAsync(null);
        Assert.Equal("Active", page.Rows[0].StateText);
    }

    [Fact]
    public async Task Supprimer_une_serie_demande_confirmation_et_garde_les_operations()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant");
        h.NewSeries(account.Id, D(2026, 10, 1));
        var page = h.Page();

        h.Log.ConfirmationAnswer = false;
        await page.Rows[0].DeleteCommand.ExecuteAsync(null);
        Assert.Single(page.Rows);

        h.Log.ConfirmationAnswer = true;
        await page.Rows[0].DeleteCommand.ExecuteAsync(null);
        Assert.Empty(page.Rows);
        Assert.True(page.IsEmpty);
        Assert.Equal(2, h.Db.Operations.GetOperations().Count);
        Assert.Contains("conservées", h.Log.Confirmations[^1].Message);
    }

    [Fact]
    public void L_historique_montre_les_operations_creees_modifiees_ou_supprimees()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant");
        h.NewSeries(account.Id, D(2026, 9, 1));
        var operations = h.Db.Operations.GetOperations();
        h.Db.Operations.DeleteOperation(operations.Single(o => o.Date == D(2026, 9, 1)).Id);
        var october = operations.Single(o => o.Date == D(2026, 10, 1));
        h.Db.Operations.UpdateOperation(october.Id, Input(OperationType.Expense, "Loyer", 80000, D(2026, 10, 3), account.Id), Today);
        var row = h.Page().Rows[0];

        row.ToggleDetailsCommand.Execute(null);

        Assert.True(row.IsExpanded);
        Assert.Equal("Masquer", row.DetailsButtonText);
        Assert.Equal(3, row.History.Count);
        Assert.Equal(("01/11/2026", "Loyer · 800,00 €"), (row.History[0].DateText, row.History[0].Text.Replace(' ', ' ').Replace(' ', ' ')));
        Assert.Contains("déplacée au 03/10/2026", row.History[1].Text);
        Assert.Equal("Opération supprimée", row.History[2].Text);
    }

    [Fact]
    public void Une_serie_dont_le_compte_est_archive_est_presentee_comme_suspendue()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant");
        h.NewSeries(account.Id, D(2026, 12, 1));
        h.Db.Accounts.Archive(account.Id);

        var row = h.Page().Rows[0];

        Assert.Equal("Suspendue (compte archivé)", row.StateText);
        Assert.Empty(row.Upcoming);
    }

    [Fact]
    public void Une_serie_terminee_est_presentee_comme_telle()
    {
        using var h = new Harness();
        var account = h.Db.NewAccount("Courant");
        var result = h.Series.Create(
            new SeriesInput(OperationType.Income, "Prime", Money.FromCents(1000), account.Id, null, null, null, D(2026, 9, 1), D(2026, 10, 1), Recurrence.Monthly), Today);
        Assert.True(result.IsSaved);

        var page = h.Page();
        Assert.Empty(page.Rows); // rangée à part, dans la section repliée « séries terminées » (correction du 2026-11-29)
        Assert.Equal("1 série terminée", page.FinishedTitle);
        var row = Assert.Single(page.FinishedRows);

        Assert.Equal("Terminée", row.StateText);
        Assert.True(row.IsFinished);
        Assert.False(row.CanSuspend); // plus rien à suspendre ni à arrêter
        Assert.False(row.CanStop);
        Assert.StartsWith("+", row.AmountText);
        Assert.Equal("Tous les mois, jusqu'au 01/10/2026", row.RecurrenceText);
    }

    [Fact]
    public void Les_prochaines_occurrences_sont_proposees_au_tableau_de_bord_comme_recurrentes()
    {
        var series = new Series(1, OperationType.Expense, "Loyer", Money.FromCents(80000), 1, null, null, null, D(2026, 1, 10), null, Recurrence.Monthly,
            SeriesState.Active, false, null, Today, Today);
        var archived = series with { Id = 2, AccountId = 2 };
        var states = new Dictionary<long, AccountState> { [1] = AccountState.Active, [2] = AccountState.Archived };

        var items = UpcomingItem.FromSeries([series, archived], states, Today, Today.AddDays(30), new Dictionary<long, string> { [1] = "Courant" }, new Dictionary<long, string>());

        var item = Assert.Single(items);
        Assert.Equal(D(2026, 11, 10), item.Date);
        Assert.True(item.IsRecurring);
        Assert.Equal("Récurrente", item.Origin);
        Assert.Equal([1L], item.AccountIds);
    }

    [Fact]
    public void La_navigation_genere_les_echeances_dues_avant_d_afficher_une_page()
    {
        var calls = 0;
        var main = new MainViewModel(new BudgetApp.Infrastructure.Settings.AppSettings(), () => { }, null, null, null)
        {
            BeforePageRefresh = () => calls++,
        };

        main.Items[^1].SelectCommand.Execute(null);
        main.RefreshCurrentPage();

        Assert.Equal(2, calls);
    }

    [Fact]
    public void Les_messages_de_generation_sont_accordes()
    {
        Assert.Equal("1 opération récurrente a été créée.", SeriesMessages.Generated(1));
        Assert.Equal("3 opérations récurrentes ont été créées.", SeriesMessages.Generated(3));
    }
}
