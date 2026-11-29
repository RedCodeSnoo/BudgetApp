using BudgetApp.Core.Accounts;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Desktop.ViewModels;
using BudgetApp.Infrastructure.Envelopes;
using BudgetApp.Infrastructure.Operations;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Projets (refonte des enveloppes et des objectifs d'épargne demandée par l'utilisateur le 2026-11-29) : règles de calcul, virements liés (mise de
// côté, reprise d'une dépense), conversion des objectifs, page Épargne et formulaire d'opération. Base temporaire dédiée. Aujourd'hui : 4 novembre 2026.
public sealed class ProjectsTests : IDisposable
{
    private readonly OperationsDatabase _db = new();
    private readonly EnvelopeRepository _projects;
    private readonly DialogLog _log = new();

    public ProjectsTests() => _projects = new EnvelopeRepository(_db.Database);

    public void Dispose() => _db.Dispose();

    private static DateOnly D(int y, int m, int d) => new(y, m, d);

    private static string Plain(string text) => text.Replace(' ', ' ').Replace(' ', ' ');

    private static Envelope P(long id = 1, long? target = null, DateOnly? date = null, long? account = 2) =>
        new(id, "Vacances", null, target is { } t ? Money.FromCents(t) : null, date, null, D(2026, 1, 1), account);

    private static EnvelopeMovement Put(long cents, DateOnly date, long project = 1, EnvelopeMovementKind kind = EnvelopeMovementKind.Contribution) =>
        new(0, project, date, kind, Money.FromCents(cents), null);

    private static Operation Expense(long cents, DateOnly date, long account = 1) =>
        new(9, OperationType.Expense, date, "Hôtel", Money.FromCents(cents), account, null, DeletedAccountMark.None, null, null, null, null, date, date);

    private long SavingsAccount(string name, long cents)
    {
        var type = _db.Accounts.GetTypes().FirstOrDefault(t => t.IsSavings) ?? _db.Accounts.CreateType("Livret", isSavings: true).Type!;
        var result = _db.Accounts.CreateAccount(AccountsDatabase.Input(name, cents), type.Id, AccountsDatabase.CreatedOn);
        Assert.True(result.IsSaved);
        return result.Account!.Id;
    }

    private Envelope NewProject(string name, long? accountId, long? targetCents = null)
    {
        var result = _projects.Create(new EnvelopeInput(name, null, targetCents is { } t ? Money.FromCents(t) : null, null, null, accountId), Today);
        Assert.True(result.IsSaved, result.Status.ToString());
        return result.Envelope!;
    }

    private EnvelopeStatus StatusOf(long projectId, DateOnly? on = null)
    {
        var day = on ?? Today;
        var data = _projects.GetData();
        var project = data.Envelopes.Single(e => e.Id == projectId);
        return EnvelopeRules.Status(project, ProjectRules.MovementsUntil(data.Movements, day),
            EnvelopeRules.AssignedExpenses(projectId, _db.Operations.GetOperations(), data.Assignments, day));
    }

    private static OperationInput ExpenseInput(long account, long cents, DateOnly? date = null, OperationType type = OperationType.Expense) =>
        new(type, date ?? Today, "Hôtel", Money.FromCents(cents), account, null, null, null, null, null);

    // ----- Règles (Core) -----

    [Theory]
    [InlineData(2026, 1, 15, 2026, 3, 15, 2)]
    [InlineData(2026, 1, 15, 2026, 3, 14, 1)]
    [InlineData(2026, 1, 31, 2026, 2, 28, 1)] // fin février (année normale) : un mois entier
    [InlineData(2024, 1, 31, 2024, 2, 29, 1)] // année bissextile
    [InlineData(2026, 12, 20, 2027, 1, 20, 1)] // changement d'année
    [InlineData(2026, 11, 4, 2026, 11, 30, 0)]
    public void Les_mois_restants_comptent_les_mois_entiers(int y1, int m1, int d1, int y2, int m2, int d2, int months) =>
        Assert.Equal(months, ProjectRules.MonthsBetween(D(y1, m1, d1), D(y2, m2, d2)));

    [Theory]
    [InlineData(300000, 500000, 0, 300000)] // l'objectif est couvert par le solde libre
    [InlineData(300000, 500000, 400000, 100000)] // un autre projet a déjà réservé 4 000 € : il ne reste que 1 000 €
    [InlineData(300000, 500000, 500000, 0)] // plus rien de libre
    [InlineData(300000, -2000, 0, 0)] // solde négatif : rien n'est réservé
    public void Un_objectif_converti_reserve_le_libre_du_compte_sans_depasser_l_objectif(long target, long balance, long reserved, long expected) =>
        Assert.Equal(expected, ProjectRules.InitialReservation(Money.FromCents(target), Money.FromCents(balance), Money.FromCents(reserved)).Cents);

    [Fact]
    public void Les_reservations_d_un_compte_donnent_le_libre_et_signalent_un_depassement()
    {
        var available = new EnvelopeStatus(Money.FromCents(110000), Money.Zero, Money.Zero, Money.FromCents(110000), Money.Zero, null);
        var deficit = new EnvelopeStatus(Money.Zero, Money.Zero, Money.FromCents(5000), Money.Zero, Money.FromCents(5000), null);

        var reservation = ProjectRules.Reservation(2, Money.FromCents(1783547), [available, deficit]);
        Assert.Equal((110000L, 1673547L, false), (reservation.Reserved.Cents, reservation.Free.Cents, reservation.IsExceeded));

        var exceeded = ProjectRules.Reservation(2, Money.FromCents(100000), [available]);
        Assert.Equal((-10000L, true), (exceeded.Free.Cents, exceeded.IsExceeded));
    }

    [Fact]
    public void Le_rythme_donne_le_versement_mensuel_et_la_date_d_atteinte()
    {
        var today = D(2026, 11, 29);
        var project = P(target: 150000, date: D(2027, 7, 1));
        // Mises de côté : 300 € il y a plus de trois mois (hors rythme), puis 3 × 100 € et une dépense de 60 € dans les trois derniers mois.
        var movements = new[] { Put(30000, D(2026, 8, 29)), Put(10000, D(2026, 8, 30)), Put(10000, D(2026, 9, 30)), Put(10000, D(2026, 10, 30)) };
        var expenses = new[] { Expense(6000, D(2026, 11, 2)) };
        var status = EnvelopeRules.Status(project, movements, expenses);
        Assert.Equal(54000, status.Available.Cents);

        var pace = ProjectRules.Pace(project, status, movements, expenses, today);

        Assert.Equal(7, pace.MonthsLeft); // du 29 novembre au 1er juillet : 7 mois entiers
        Assert.Equal(13715, pace.MonthlyNeeded!.Value.Cents); // 960,00 € manquants ÷ 7, arrondi au centime supérieur
        Assert.Equal(8000, pace.AverageMonthlySaved.Cents); // (300 − 60) ÷ 3
        Assert.Equal(D(2027, 11, 29), pace.ProjectedDate); // 960 ÷ 80 = 12 mois
        Assert.False(pace.Overdue);
    }

    [Fact]
    public void Un_projet_atteint_sans_objectif_ou_en_retard()
    {
        var today = D(2026, 11, 29);
        var reached = P(target: 1000);
        var status = EnvelopeRules.Status(reached, [Put(1000, today)], []);
        Assert.Null(ProjectRules.Pace(reached, status, [Put(1000, today)], [], today).MonthlyNeeded);

        var noTarget = ProjectRules.Pace(P(), EnvelopeRules.Status(P(), [], []), [], [], today);
        Assert.Equal((null, null, false), (noTarget.MonthlyNeeded, noTarget.ProjectedDate, noTarget.Overdue));

        var late = P(target: 5000, date: D(2026, 11, 1));
        var pace = ProjectRules.Pace(late, EnvelopeRules.Status(late, [], []), [], [], today);
        Assert.True(pace.Overdue);
        Assert.Null(pace.ProjectedDate); // rien mis de côté : pas de date estimée

        // Moins d'un mois avant la date : tout ce qui manque est à mettre de côté ce mois-ci.
        var soon = P(target: 10000, date: D(2026, 12, 10));
        Assert.Equal((1, 10000L), (ProjectRules.Pace(soon, EnvelopeRules.Status(soon, [], []), [], [], today).MonthsLeft,
            ProjectRules.Pace(soon, EnvelopeRules.Status(soon, [], []), [], [], today).MonthlyNeeded!.Value.Cents));
    }

    [Fact]
    public void Une_mise_de_cote_future_ne_compte_qu_a_sa_date_et_l_evolution_cumule_par_jour()
    {
        var today = D(2026, 11, 29);
        var movements = new[] { Put(10000, D(2026, 11, 1)), Put(5000, D(2026, 11, 1)), Put(2000, D(2026, 11, 10), kind: EnvelopeMovementKind.Withdrawal), Put(9999, D(2026, 12, 1)) };

        Assert.Equal(3, ProjectRules.MovementsUntil(movements, today).Count);
        Assert.Equal(13000, EnvelopeRules.Status(P(), ProjectRules.MovementsUntil(movements, today), []).Available.Cents);

        var points = ProjectRules.Evolution(movements, [Expense(4000, D(2026, 11, 20)), Expense(1, D(2026, 12, 5))], today);
        Assert.Equal([(D(2026, 11, 1), 15000L), (D(2026, 11, 10), 13000L), (D(2026, 11, 20), 9000L)], points.Select(p => (p.Date, p.Balance.Cents)));
    }

    [Fact]
    public void La_reprise_n_a_lieu_que_depuis_un_autre_compte_et_les_descriptions_restent_courtes()
    {
        Assert.True(ProjectRules.CanTakeFromProject(P(account: 2), 1));
        Assert.False(ProjectRules.CanTakeFromProject(P(account: 2), 2)); // payé directement depuis le compte du projet
        Assert.False(ProjectRules.CanTakeFromProject(P(account: null), 1)); // projet sans compte

        Assert.Equal("Reprise pour le projet « Vacances »", ProjectRules.RefundDescription("Vacances"));
        var longName = new string('x', 50);
        Assert.True(ProjectRules.RefundDescription(longName).Length <= OperationLimits.DescriptionMaxLength);
        Assert.True(ProjectRules.SavingDescription(longName + longName).Length <= OperationLimits.DescriptionMaxLength);
    }

    [Fact]
    public void L_historique_dit_si_la_mise_de_cote_vient_d_un_virement()
    {
        var history = EnvelopeRules.History([Put(1000, D(2026, 11, 1)) with { Id = 1, OperationId = 7 }, Put(500, D(2026, 11, 2)) with { Id = 2, Kind = EnvelopeMovementKind.Withdrawal }], []);
        Assert.Equal(["Libération", "Mise de côté par virement"], history.Select(h => h.Label));
    }

    // ----- Prévisions : fin du mois en cours (correction du 2026-11-29) -----

    [Theory]
    [InlineData(2026, 11, 29, 114000, 72200, 3800)] // le 29 novembre : un seul jour reste, 1 140 € ÷ 30 et non les 418 € manquants
    [InlineData(2026, 11, 4, 114000, 100000, 14000)] // il manque moins que la part des jours restants : on prévoit ce qui manque
    [InlineData(2026, 11, 4, 114000, 120000, 0)] // déjà plus que la moyenne : rien
    [InlineData(2026, 11, 30, 114000, 0, 0)] // dernier jour : plus rien à prévoir
    [InlineData(2024, 2, 28, 29000, 0, 1000)] // février bissextile : 1 jour restant sur 29
    [InlineData(2026, 10, 15, 0, 0, 0)] // pas d'habitude
    public void La_fin_du_mois_ne_prevoit_que_la_part_des_jours_restants(int y, int m, int d, long average, long done, long expected)
    {
        var today = D(y, m, d);
        var month = CalendarPeriods.MonthContaining(today);
        Assert.Equal(expected, (long)ForecastEngine.RestOfMonth(average, done, today, month));
    }

    // ----- Stockage -----

    [Fact]
    public void Un_projet_se_rattache_a_un_compte_actif_et_perd_son_compte_si_le_compte_est_supprime()
    {
        var livret = SavingsAccount("Livret A", 500000);
        var project = NewProject("Vacances", livret);
        Assert.Equal(livret, _projects.GetData().Envelopes.Single().AccountId);

        Assert.Equal(EnvelopeSaveStatus.AccountInvalid, _projects.Create(new EnvelopeInput("Autre", null, null, null, null, 999), Today).Status);
        var archived = _db.NewAccount("Ancien");
        _db.Accounts.Archive(archived.Id);
        Assert.Equal(EnvelopeSaveStatus.AccountInvalid, _projects.Create(new EnvelopeInput("Autre", null, null, null, null, archived.Id), Today).Status);

        Assert.True(_db.Accounts.DeleteAccount(livret));
        Assert.Null(_projects.GetData().Envelopes.Single(e => e.Id == project.Id).AccountId);
    }

    [Fact]
    public void Mettre_de_cote_avec_virement_cree_le_virement_et_le_supprimer_retire_la_mise_de_cote()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 100000);
        var project = NewProject("Vacances", livret);

        var saved = _projects.AddMovement(project.Id, EnvelopeMovementKind.Contribution, Money.FromCents(20000), null, Today, courant.Id);

        Assert.True(saved.IsSaved);
        var transfer = Assert.Single(_db.Operations.GetOperations());
        Assert.Equal((OperationType.Transfer, courant.Id, (long?)livret, 20000L, "Mise de côté pour le projet « Vacances »"),
            (transfer.Type, transfer.AccountId!.Value, transfer.DestinationAccountId, transfer.Amount.Cents, transfer.Description));
        Assert.Equal(20000, StatusOf(project.Id).Available.Cents);
        Assert.Equal(project.Id, _db.Operations.GetSavedProjectOf(transfer.Id));

        // Sans virement : de l'argent déjà présent sur le livret est réservé, aucune opération n'est créée.
        _projects.AddMovement(project.Id, EnvelopeMovementKind.Contribution, Money.FromCents(5000), null, Today);
        Assert.Single(_db.Operations.GetOperations());
        Assert.Equal(25000, StatusOf(project.Id).Available.Cents);

        _db.Operations.DeleteOperation(transfer.Id);
        Assert.Equal(5000, StatusOf(project.Id).Available.Cents);
    }

    [Fact]
    public void Un_virement_vers_le_compte_du_projet_peut_mettre_de_cote_et_suit_ses_modifications()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 0);
        var autre = SavingsAccount("LDDS", 0);
        var project = NewProject("Vacances", livret);
        var input = new OperationInput(OperationType.Transfer, Today, "Épargne", Money.FromCents(15000), courant.Id, livret, null, null, null, null);

        // Le projet doit être sur le compte qui reçoit l'argent : sinon rien n'est écrit.
        var refused = _db.Operations.CreateOperation(input with { DestinationAccountId = autre }, Today, new EnvelopeChoice(project.Id));
        Assert.Equal(OperationSaveStatus.ProjectNotOnDestination, refused.Status);
        Assert.Empty(_db.Operations.GetOperations());

        var created = _db.Operations.CreateOperation(input, Today, new EnvelopeChoice(project.Id)).Operation!;
        Assert.Equal(15000, StatusOf(project.Id).Available.Cents);

        // Modifier le montant sans retoucher le projet : la mise de côté suit.
        _db.Operations.UpdateOperation(created.Id, input with { Amount = Money.FromCents(12000) }, Today);
        Assert.Equal(12000, StatusOf(project.Id).Available.Cents);

        // Retirer le projet du virement : la mise de côté disparaît, le virement reste.
        _db.Operations.UpdateOperation(created.Id, input, Today, new EnvelopeChoice(null));
        Assert.Equal(0, StatusOf(project.Id).Available.Cents);
        Assert.Single(_db.Operations.GetOperations());
    }

    [Fact]
    public void Une_depense_reprise_sur_le_compte_du_projet_cree_un_virement_qui_la_suit()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 200000);
        var project = NewProject("Vacances", livret);
        _projects.AddMovement(project.Id, EnvelopeMovementKind.Contribution, Money.FromCents(100000), null, Today);

        var expense = _db.Operations.CreateOperation(ExpenseInput(courant.Id, 40000), Today, new EnvelopeChoice(project.Id, TakeFromProject: true)).Operation!;

        Transfer Refund() => _db.Operations.GetOperations().Where(o => o.Type == OperationType.Transfer)
            .Select(o => new Transfer(o.Id, o.AccountId!.Value, o.DestinationAccountId!.Value, o.Amount.Cents, o.Date, o.Description)).Single();
        Assert.Equal((livret, courant.Id, 40000L, Today, "Reprise pour le projet « Vacances »"),
            (Refund().Source, Refund().Destination, Refund().Cents, Refund().Date, Refund().Description));
        Assert.True(_db.Operations.HasProjectRefund(expense.Id));
        Assert.Equal(60000, StatusOf(project.Id).Available.Cents); // la dépense est comptée une fois dans le projet
        var balances = _db.Operations.GetOperations();
        Assert.Equal(300000, BalanceCalculator.RealBalance(Money.FromCents(300000), courant.Id, balances, Today).Cents); // le compte courant est remboursé
        Assert.Equal(160000, BalanceCalculator.RealBalance(Money.FromCents(200000), livret, balances, Today).Cents);

        // Modifier la dépense : le virement suit le montant et la date.
        _db.Operations.UpdateOperation(expense.Id, ExpenseInput(courant.Id, 45000, Today.AddDays(-1)), Today, new EnvelopeChoice(project.Id, TakeFromProject: true));
        Assert.Equal((45000L, Today.AddDays(-1)), (Refund().Cents, Refund().Date));

        // Décocher la reprise : le virement est supprimé, la dépense reste dans le projet.
        _db.Operations.UpdateOperation(expense.Id, ExpenseInput(courant.Id, 45000), Today, new EnvelopeChoice(project.Id, TakeFromProject: false));
        Assert.DoesNotContain(_db.Operations.GetOperations(), o => o.Type == OperationType.Transfer);
        Assert.Equal(project.Id, _db.Operations.GetEnvelopeOf(expense.Id));

        // Recocher, puis changer la dépense en revenu : plus de projet ni de virement.
        _db.Operations.UpdateOperation(expense.Id, ExpenseInput(courant.Id, 45000), Today, new EnvelopeChoice(project.Id, TakeFromProject: true));
        Assert.Single(_db.Operations.GetOperations(), o => o.Type == OperationType.Transfer);
        _db.Operations.UpdateOperation(expense.Id, ExpenseInput(courant.Id, 45000, type: OperationType.Income), Today);
        Assert.DoesNotContain(_db.Operations.GetOperations(), o => o.Type == OperationType.Transfer);

        // Supprimer une dépense reprise supprime aussi son virement.
        var other = _db.Operations.CreateOperation(ExpenseInput(courant.Id, 1000), Today, new EnvelopeChoice(project.Id, TakeFromProject: true)).Operation!;
        Assert.Single(_db.Operations.GetOperations(), o => o.Type == OperationType.Transfer);
        _db.Operations.DeleteOperation(other.Id);
        Assert.DoesNotContain(_db.Operations.GetOperations(), o => o.Type == OperationType.Transfer);
    }

    private sealed record Transfer(long Id, long Source, long Destination, long Cents, DateOnly Date, string Description);

    [Fact]
    public void Payer_depuis_le_compte_du_projet_ou_un_compte_du_projet_archive_ne_cree_pas_de_virement()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 200000);
        var project = NewProject("Vacances", livret);

        _db.Operations.CreateOperation(ExpenseInput(livret, 1000), Today, new EnvelopeChoice(project.Id, TakeFromProject: true));
        Assert.DoesNotContain(_db.Operations.GetOperations(), o => o.Type == OperationType.Transfer);

        _db.Accounts.Archive(livret);
        var refused = _db.Operations.CreateOperation(ExpenseInput(courant.Id, 1000), Today, new EnvelopeChoice(project.Id, TakeFromProject: true));
        Assert.Equal(OperationSaveStatus.ProjectRefundRefused, refused.Status);
        Assert.Single(_db.Operations.GetOperations()); // rien n'est écrit
    }

    [Fact]
    public void Les_objectifs_d_epargne_deviennent_des_projets_une_seule_fois()
    {
        var livret = SavingsAccount("Livret A", 1000000);
        NewProject("Voyage", livret); // un projet porte déjà le nom du premier objectif
        using (var connection = _db.Database.OpenConnection())
        {
            foreach (var (name, target, date) in new[] { ("Voyage", 900000L, "2027-07-01"), ("Coussin", 500000L, (string?)null) })
            {
                using var command = connection.CreateCommand();
                command.CommandText = "INSERT INTO savings_goals (name, account_id, target_cents, target_date, created_on) VALUES ($n, $a, $t, $d, '2026-11-25');";
                command.Parameters.AddWithValue("$n", name);
                command.Parameters.AddWithValue("$a", livret);
                command.Parameters.AddWithValue("$t", target);
                command.Parameters.AddWithValue("$d", (object?)date ?? DBNull.Value);
                command.ExecuteNonQuery();
            }
        }

        Assert.Equal(2, _projects.ConvertSavingsGoals(Today));

        var projects = _projects.GetData().Envelopes;
        var voyage = projects.Single(p => p.Name == "Voyage (objectif)");
        var coussin = projects.Single(p => p.Name == "Coussin");
        Assert.Equal((livret, 900000L, (DateOnly?)D(2027, 7, 1)), (voyage.AccountId!.Value, voyage.Target!.Value.Cents, voyage.TargetDate));
        // 10 000 € sur le livret : le premier objectif réserve 9 000 €, le second ce qui reste (1 000 €) — plus jamais deux fois le même argent.
        Assert.Equal((900000L, 100000L), (StatusOf(voyage.Id).Available.Cents, StatusOf(coussin.Id).Available.Cents));

        Assert.Equal(0, _projects.ConvertSavingsGoals(Today));
        Assert.Equal(3, _projects.GetData().Envelopes.Count);
    }

    // ----- Écrans -----

    [Fact]
    public void La_page_epargne_regroupe_les_projets_par_compte_avec_le_reste_libre()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 1783547);
        var vacances = NewProject("Vacances d'été", livret, 150000);
        _projects.AddMovement(vacances.Id, EnvelopeMovementKind.Contribution, Money.FromCents(110000), null, Today);
        _projects.Create(new EnvelopeInput("Noël", null, null, null, null), Today);
        EnvelopeMovementViewModel? opened = null;
        var page = new SavingsViewModel(_db.Accounts, _db.Operations, _db.Categories, _projects, new FixedClock(Today),
            _ => Task.FromResult(false), form => { opened = form; return Task.FromResult(false); }, _log.ShowMessage, _log.Confirm);

        Assert.Equal(["Livret A", "Projets à rattacher à un compte"], page.ProjectGroups.Select(g => g.Title));
        Assert.Equal("Solde 17 835,47 € · mis de côté pour les projets 1 100,00 € · libre 16 735,47 €", Plain(page.ProjectGroups[0].SummaryText));
        var row = page.ProjectGroups[0].Rows.Single();
        Assert.Equal(("Mis de côté", "Sur « Livret A »"), (row.AmountCaption, row.AccountText));
        Assert.True(page.ProjectGroups[1].Rows.Single().HasNoAccount);

        row.ContributeCommand.Execute(null);

        // Mettre de côté propose par défaut un virement depuis le compte courant, et rappelle le libre du livret.
        Assert.Equal(courant.Id, opened!.SelectedSource!.Id);
        Assert.StartsWith("Un virement de ce montant", opened.Explanation);
        opened.SelectedSource = opened.SourceChoices[0];
        opened.AmountText = "20 000";
        Assert.True(opened.ShowFreeWarning); // plus que le libre du livret, sans virement : prévenu, pas bloqué
    }

    [Fact]
    public void Le_formulaire_propose_de_reprendre_la_depense_sur_le_compte_du_projet()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 200000);
        var project = NewProject("Vacances", livret);
        var form = OperationFormViewModel.ForCreate(_db.Operations, _db.Accounts.GetAccounts(), _db.Categories.GetCategories(), () => Today, _log.ShowMessage, _log.Confirm);
        form.EnableEnvelopes(_projects.GetData().Envelopes);
        form.SelectedAccount = form.AccountChoices.Single(c => c.Id == courant.Id);

        Assert.False(form.ShowTakeFromProject); // aucun projet choisi
        form.SelectedEnvelope = form.EnvelopeChoices.Single(c => c.Id == project.Id);
        Assert.True(form.ShowTakeFromProject);
        Assert.True(form.TakeFromProject); // cochée par défaut
        Assert.Equal("Reprendre ce montant sur « Livret A » (virement automatique vers « Courant »)", form.TakeFromProjectText);

        form.AmountText = "40";
        form.Description = "Hôtel";
        form.SaveCommand.Execute(null);

        var expense = _db.Operations.GetOperations().Single(o => o.Type == OperationType.Expense);
        Assert.True(_db.Operations.HasProjectRefund(expense.Id));

        // Rouvert : la case reflète le virement existant ; payer depuis le livret la masque.
        var edit = OperationFormViewModel.ForEdit(_db.Operations, _db.Accounts.GetAccounts(), _db.Categories.GetCategories(), expense, () => Today, _log.ShowMessage, _log.Confirm);
        edit.EnableEnvelopes(_projects.GetData().Envelopes);
        Assert.True(edit.TakeFromProject);
        edit.SelectedAccount = edit.AccountChoices.Single(c => c.Id == livret);
        Assert.False(edit.ShowTakeFromProject);
    }

    [Fact]
    public void Un_virement_vers_le_compte_d_un_projet_propose_de_mettre_de_cote()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 0);
        var project = NewProject("Vacances", livret);
        var form = OperationFormViewModel.ForCreate(_db.Operations, _db.Accounts.GetAccounts(), _db.Categories.GetCategories(), () => Today, _log.ShowMessage, _log.Confirm);
        form.EnableEnvelopes(_projects.GetData().Envelopes);
        form.TypeOptions.Single(o => o.Type == OperationType.Transfer).SelectCommand.Execute(null);
        form.SelectedAccount = form.AccountChoices.Single(c => c.Id == courant.Id);
        form.SelectedDestination = form.AccountChoices.Single(c => c.Id == courant.Id);
        Assert.False(form.ShowSavingProject); // le compte courant n'a pas de projet

        form.SelectedDestination = form.AccountChoices.Single(c => c.Id == livret);
        Assert.True(form.ShowSavingProject);
        form.SelectedSavingProject = form.SavingProjectChoices.Single(c => c.Id == project.Id);
        form.AmountText = "150";
        form.Description = "Épargne";
        form.SaveCommand.Execute(null);

        Assert.Equal(15000, StatusOf(project.Id).Available.Cents);
    }

    [Fact]
    public void La_liste_des_operations_montre_le_projet_de_chaque_operation()
    {
        var courant = _db.NewAccount("Courant", 300000);
        var livret = SavingsAccount("Livret A", 200000);
        var project = NewProject("Vacances", livret);
        var expense = _db.Operations.CreateOperation(ExpenseInput(courant.Id, 4000), Today, new EnvelopeChoice(project.Id, TakeFromProject: true)).Operation!;
        _projects.AddMovement(project.Id, EnvelopeMovementKind.Contribution, Money.FromCents(1000), null, Today, courant.Id);

        var links = _projects.GetData().ProjectOfOperations();

        Assert.Equal(3, links.Count); // la dépense, son virement de reprise, le virement de mise de côté
        Assert.All(links.Values, id => Assert.Equal(project.Id, id));
        Assert.Contains(expense.Id, links.Keys);
    }
}
