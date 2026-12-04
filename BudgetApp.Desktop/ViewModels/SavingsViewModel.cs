using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Core.Savings;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Envelopes;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un compte d'épargne affiché : nom et solde réel.</summary>
public sealed record SavingsAccountItem(string Name, string BalanceText, bool IsNegative, string ColorKey = "green", string IconKind = "piggy-bank");

/// <summary>Un mois de l'évolution de l'épargne : libellé, total et longueur de la barre (0 à 100).</summary>
public sealed record SavingsPointItem(string MonthText, string TotalText, double Bar);

/// <summary>
/// Les projets d'un compte (refonte du 2026-11-29) : solde du compte, part réservée pour ses projets et reste libre ; ou les projets sans compte.
/// </summary>
public sealed record ProjectGroupViewModel(
    string Title, string SummaryText, bool IsExceeded, bool IsUnassigned, IReadOnlyList<EnvelopeRowViewModel> Rows);

/// <summary>
/// Page « Épargne » (§7.1, §7.5, phase 12) : comptes d'épargne et total, évolution sur douze mois, versements et retraits du mois choisi, puis
/// projets regroupés par compte (refonte des enveloppes et des objectifs d'épargne du 2026-11-29 : argent mis de côté, reste libre du compte,
/// objectif, rythme, historique). Aucune règle ici : elles viennent de <c>Core</c> (<see cref="SavingsOverview"/>, <see cref="EnvelopeRules"/>,
/// <see cref="ProjectRules"/>). L'épargne réelle, les projets et les économies budgétaires restent séparés (§7.1).
/// </summary>
public partial class SavingsViewModel : ViewModelBase, IRefreshablePage
{
    private const int EvolutionMonths = 12;

    private readonly AccountRepository _accounts;
    private readonly OperationRepository _operations;
    private readonly CategoryRepository _categories;
    private readonly EnvelopeRepository _envelopes;
    private readonly TimeProvider _clock;
    private readonly Func<EnvelopeFormViewModel, Task<bool>> _openEnvelopeForm;
    private readonly Func<EnvelopeMovementViewModel, Task<bool>> _openMovementForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;

    private IReadOnlyList<Operation> _operationList = [];
    private IReadOnlySet<long> _savingsIds = new HashSet<long>();
    private IReadOnlyList<Category> _categoryList = [];
    private DatePeriod _month;
    private IReadOnlyList<Account> _accountList = [];
    private readonly Dictionary<long, AccountReservation> _reservations = [];

    public SavingsViewModel(
        AccountRepository accounts,
        OperationRepository operations,
        CategoryRepository categories,
        EnvelopeRepository envelopes,
        TimeProvider clock,
        Func<EnvelopeFormViewModel, Task<bool>> openEnvelopeForm,
        Func<EnvelopeMovementViewModel, Task<bool>> openMovementForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm)
    {
        _accounts = accounts;
        _operations = operations;
        _categories = categories;
        _envelopes = envelopes;
        _clock = clock;
        _openEnvelopeForm = openEnvelopeForm;
        _openMovementForm = openMovementForm;
        _showMessage = showMessage;
        _confirm = confirm;
        _month = CalendarPeriods.MonthContaining(Today());
        Refresh();
    }

    [ObservableProperty]
    public partial bool HasSavingsType { get; set; }

    [ObservableProperty]
    public partial string SavingsTotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<SavingsAccountItem> SavingsAccounts { get; set; } = [];

    [ObservableProperty]
    public partial bool HasSavingsAccounts { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<SavingsPointItem> Evolution { get; set; } = [];

    /// <summary>Courbe de l'épargne totale sur douze mois.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> EvolutionLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> EvolutionSeries { get; set; } = [];

    /// <summary>Le mois choisi dans le graphique de l'épargne (mis en valeur), ou −1.</summary>
    [ObservableProperty]
    public partial int EvolutionHighlight { get; set; } = -1;

    /// <summary>« Total de l'épargne », « Épargne prévue fin janvier 2027 » ou « Épargne fin octobre 2026 », selon le mois choisi.</summary>
    [ObservableProperty]
    public partial string SavingsTotalLabel { get; set; } = "Total de l'épargne (comptes actifs)";

    /// <summary>Le mois choisi est dans le futur : total, comptes et mouvements sont prévus.</summary>
    [ObservableProperty]
    public partial bool IsProjectedMonth { get; set; }

    /// <summary>Ce que montrent les mouvements du mois (réel jusqu'à aujourd'hui, ou prévu).</summary>
    [ObservableProperty]
    public partial string FlowsCaption { get; set; } = string.Empty;

    /// <summary>« Depuis décembre 2021, projection jusqu'en décembre 2027 » : suit le mois choisi.</summary>
    [ObservableProperty]
    public partial string EvolutionTitle { get; set; } = string.Empty;

    /// <summary>Séries récurrentes, pour la projection de l'épargne ; données par la composition (aucune projection récurrente sans elles).</summary>
    public Func<IReadOnlyList<Series>>? SeriesSource { get; set; }

    private IReadOnlyList<Series> _seriesList = [];

    /// <summary>Durée de la projection après le mois choisi (demande de l'utilisateur du 2026-12-04).</summary>
    public const int ProjectionMonths = 12;

    [ObservableProperty]
    public partial string MonthText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCurrentMonth { get; set; }

    [ObservableProperty]
    public partial string DepositsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WithdrawalsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IncomeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExpensesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<EnvelopeRowViewModel> Envelopes { get; set; } = [];

    /// <summary>Les projets regroupés par compte ; les projets sans compte en dernier.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ProjectGroupViewModel> ProjectGroups { get; set; } = [];

    [ObservableProperty]
    public partial bool HasEnvelopes { get; set; }

    [ObservableProperty]
    public partial string ReservedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ActiveBalancesText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string FreeFundsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCoverageExceeded { get; set; }

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    public void Refresh()
    {
        IReadOnlyList<Account> accounts;
        IReadOnlyList<AccountType> types;
        EnvelopeData data;
        try
        {
            accounts = _accounts.GetAccounts();
            types = _accounts.GetTypes();
            _operationList = _operations.GetOperations();
            _categoryList = _categories.GetCategories();
            data = _envelopes.GetData();
            _seriesList = SeriesSource?.Invoke() ?? [];
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            ShowError("L'épargne n'a pas pu être lue. Aucune donnée n'a été modifiée.");
            return;
        }

        var today = Today();
        _accountList = accounts;
        _savingsIds = SavingsOverview.SavingsAccountIds(accounts, types);
        HasSavingsType = types.Any(type => type.IsSavings);
        try
        {
            BuildSavings(accounts, today);
            BuildFlows();
            BuildEnvelopes(accounts, data, today);
        }
        catch (OverflowException)
        {
            ShowError("Un total dépasse la capacité de calcul de l'application.");
            return;
        }

        LoadError = string.Empty;
        HasLoadError = false;
    }

    [RelayCommand]
    private void PreviousMonth()
    {
        _month = CalendarPeriods.MonthContaining(_month.Start.AddDays(-1));
        SafeBuildFlows();
        SafeBuildEvolution();
    }

    [RelayCommand]
    private void NextMonth()
    {
        _month = CalendarPeriods.MonthContaining(_month.End.AddDays(1));
        SafeBuildFlows();
        SafeBuildEvolution();
    }

    [RelayCommand]
    private void CurrentMonth()
    {
        _month = CalendarPeriods.MonthContaining(Today());
        SafeBuildFlows();
        SafeBuildEvolution();
    }

    [RelayCommand]
    private async Task NewEnvelopeAsync()
    {
        if (await _openEnvelopeForm(new EnvelopeFormViewModel(_envelopes, _categoryList, null, Today, _showMessage, _accountList, _savingsIds)))
            Refresh();
    }

    private void BuildSavings(IReadOnlyList<Account> accounts, DateOnly today)
    {
        BuildEvolution(today);
        var points = SavingsOverview.Evolution(accounts, _savingsIds, _operationList, today, EvolutionMonths);
        var max = points.Select(p => Math.Abs((decimal)p.Total.Cents)).DefaultIfEmpty(0).Max();
        Evolution = points
            .Select(p => new SavingsPointItem(
                FrenchDate.MonthYearTitle(p.Month.Start),
                MoneyFormatter.Format(p.Total),
                max == 0 ? 0 : (double)(Math.Abs((decimal)p.Total.Cents) * 100 / max)))
            .ToList();
    }

    /// <summary>
    /// Courbe de l'épargne (demande de l'utilisateur du 2026-12-04) : depuis le mois de la première opération d'épargne jusqu'à un an après le mois
    /// choisi ; la partie future est projetée avec les opérations prévues et les opérations récurrentes (sans estimation des habitudes).
    /// </summary>
    private void BuildEvolution(DateOnly today)
    {
        var first = KnownFuture.FirstSavingsActivity(_accountList, _savingsIds, _operationList, today)
            ?? CalendarPeriods.MonthContaining(today).Start.AddMonths(-(EvolutionMonths - 1));
        var end = CalendarPeriods.MonthContaining(_month.Start.AddMonths(ProjectionMonths)).End;
        var states = _accountList.ToDictionary(a => a.Id, a => a.State);
        var known = KnownFuture.WithUpcomingSeries(_operationList, _seriesList, states, today, end);
        var points = KnownFuture.SavingsByMonth(_accountList, _savingsIds, known, first, end, today);
        var chart = SavingsChartData.From(points, _month.Start);
        EvolutionLabels = chart.Labels;
        EvolutionSeries = chart.Series;
        EvolutionHighlight = chart.HighlightIndex;
        EvolutionTitle = points.Count == 0
            ? string.Empty
            : $"Depuis {FrenchDate.MonthYearTitle(points[0].Month.Start).ToLowerInvariant()}, projection jusqu'en {FrenchDate.MonthYearTitle(points[^1].Month.Start).ToLowerInvariant()}";
    }

    private void SafeBuildEvolution()
    {
        try
        {
            BuildEvolution(Today());
        }
        catch (OverflowException)
        {
            ShowError("Un total dépasse la capacité de calcul de l'application.");
        }
    }

    private void SafeBuildFlows()
    {
        try
        {
            BuildFlows();
        }
        catch (OverflowException)
        {
            ShowError("Un total dépasse la capacité de calcul de l'application.");
        }
    }

    /// <summary>
    /// Le mois choisi (demande de l'utilisateur du 2026-12-04) : total et comptes d'épargne à la fin du mois (aujourd'hui pour le mois en cours),
    /// mouvements du mois. Pour un mois futur, tout est prévu avec les opérations prévues et récurrentes.
    /// </summary>
    private void BuildFlows()
    {
        var today = Today();
        MonthText = FrenchDate.MonthYearTitle(_month.Start);
        IsCurrentMonth = _month.Contains(today);
        IsProjectedMonth = _month.Start > today;
        var operations = IsProjectedMonth
            ? KnownFuture.WithUpcomingSeries(_operationList, _seriesList, _accountList.ToDictionary(a => a.Id, a => a.State), today, _month.End)
            : _operationList;
        var date = IsCurrentMonth ? today : _month.End;
        var monthName = FrenchDate.MonthYearTitle(_month.Start).ToLowerInvariant();

        var balances = SavingsOverview.Balances(_accountList, _savingsIds, operations, date);
        SavingsAccounts = balances
            .OrderBy(b => b.Account.Name, Comparer<string>.Create(NameRules.CompareForSort))
            .Select(b => new SavingsAccountItem(b.Account.Name, MoneyFormatter.Format(b.Balance), b.Balance.Sign < 0, b.Account.ColorKey, b.Account.IconKey ?? "piggy-bank"))
            .ToList();
        HasSavingsAccounts = SavingsAccounts.Count > 0;
        SavingsTotalText = MoneyFormatter.Format(SavingsOverview.Split(_accountList, _savingsIds, operations, date).Savings);
        SavingsTotalLabel = IsCurrentMonth ? "Total de l'épargne (comptes actifs)"
            : IsProjectedMonth ? $"Épargne prévue fin {monthName}"
            : $"Épargne fin {monthName}";
        FlowsCaption = IsCurrentMonth ? "Ce mois-ci, jusqu'à aujourd'hui"
            : IsProjectedMonth ? $"Prévu en {monthName} : opérations prévues et opérations récurrentes"
            : $"En {monthName}";

        var flows = SavingsOverview.Flows(operations, _savingsIds, _month, IsProjectedMonth ? _month.End : today);
        DepositsText = MoneyFormatter.Format(flows.Deposits);
        WithdrawalsText = MoneyFormatter.Format(flows.Withdrawals);
        IncomeText = MoneyFormatter.Format(flows.Income);
        ExpensesText = MoneyFormatter.Format(flows.Expenses);
        NetText = (flows.Net.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(flows.Net);
    }

    private void BuildEnvelopes(IReadOnlyList<Account> accounts, EnvelopeData data, DateOnly today)
    {
        var categoryNames = _categoryList.ToDictionary(c => c.Id, c => c.Name);
        var accountsById = accounts.ToDictionary(a => a.Id);
        var rows = new List<EnvelopeRowViewModel>();
        foreach (var envelope in data.Envelopes)
        {
            var expenses = EnvelopeRules.AssignedExpenses(envelope.Id, _operationList, data.Assignments, today);
            var allMovements = data.Movements.Where(m => m.EnvelopeId == envelope.Id).ToList();
            var movements = ProjectRules.MovementsUntil(allMovements, today);
            var status = EnvelopeRules.Status(envelope, movements, expenses);
            var accountName = envelope.AccountId is { } accountId && accountsById.TryGetValue(accountId, out var account)
                ? account.State == AccountState.Archived ? account.Name + " (archivé)" : account.Name
                : null;
            rows.Add(new EnvelopeRowViewModel(
                envelope,
                status,
                EnvelopeRules.History(allMovements, expenses),
                envelope.RuleCategoryId is { } rule ? categoryNames.GetValueOrDefault(rule) : null,
                MoveAsync,
                EditEnvelopeAsync,
                DeleteEnvelopeAsync,
                DeleteMovementAsync,
                ProjectRules.Pace(envelope, status, movements, expenses, today),
                ProjectRules.Evolution(movements, expenses, today),
                accountName));
        }

        Envelopes = rows;
        HasEnvelopes = rows.Count > 0;

        // Regroupement par compte : solde réel du compte, réservé pour ses projets, reste libre.
        _reservations.Clear();
        var groups = new List<ProjectGroupViewModel>();
        foreach (var byAccount in rows.Where(r => r.Envelope.AccountId is { } id && accountsById.ContainsKey(id))
                     .GroupBy(r => r.Envelope.AccountId!.Value)
                     .OrderBy(g => accountsById[g.Key].Name, Comparer<string>.Create(NameRules.CompareForSort)))
        {
            var account = accountsById[byAccount.Key];
            var balance = BalanceCalculator.RealBalance(account.InitialBalance, account.Id, _operationList, today);
            var reservation = ProjectRules.Reservation(account.Id, balance, byAccount.Select(r => r.Status));
            _reservations[account.Id] = reservation;
            groups.Add(new ProjectGroupViewModel(
                account.State == AccountState.Archived ? account.Name + " (archivé)" : account.Name,
                $"Solde {MoneyFormatter.Format(reservation.Balance)} · mis de côté pour les projets {MoneyFormatter.Format(reservation.Reserved)} · libre {MoneyFormatter.Format(reservation.Free)}",
                reservation.IsExceeded,
                false,
                byAccount.ToList()));
        }

        var unassigned = rows.Where(r => r.Envelope.AccountId is not { } id || !accountsById.ContainsKey(id)).ToList();
        if (unassigned.Count > 0)
        {
            groups.Add(new ProjectGroupViewModel(
                "Projets à rattacher à un compte",
                "Ces projets datent d'avant le rattachement à un compte : choisissez leur compte avec le bouton Modifier pour savoir où est l'argent.",
                false,
                true,
                unassigned));
        }

        ProjectGroups = groups;

        var active = Patrimony.Total(accounts.Select(a => (a.State, BalanceCalculator.RealBalance(a.InitialBalance, a.Id, _operationList, today))));
        var coverage = EnvelopeRules.Coverage(rows.Select(r => r.Status), active);
        ReservedText = MoneyFormatter.Format(coverage.Reserved);
        ActiveBalancesText = MoneyFormatter.Format(coverage.ActiveBalances);
        FreeFundsText = MoneyFormatter.Format(coverage.FreeFunds);
        IsCoverageExceeded = coverage.IsExceeded;
    }

    private async Task MoveAsync(EnvelopeRowViewModel row, EnvelopeMovementKind kind)
    {
        var reservation = row.Envelope.AccountId is { } accountId ? _reservations.GetValueOrDefault(accountId) : null;
        if (await _openMovementForm(new EnvelopeMovementViewModel(
                _envelopes, row.Envelope, row.Status, kind, Today, _showMessage, _accountList, _savingsIds, reservation)))
            Refresh();
    }

    private async Task EditEnvelopeAsync(EnvelopeRowViewModel row)
    {
        if (await _openEnvelopeForm(new EnvelopeFormViewModel(_envelopes, _categoryList, row.Envelope, Today, _showMessage, _accountList, _savingsIds)))
            Refresh();
    }

    private async Task DeleteEnvelopeAsync(EnvelopeRowViewModel row)
    {
        var message = $"Supprimer le projet « {row.Name} » et son historique ? Les dépenses et les virements restent dans vos comptes ; ils ne sont plus rattachés à aucun projet. Cette action est définitive.";
        if (!await _confirm("Supprimer le projet", message))
            return;

        try
        {
            _envelopes.Delete(row.Envelope.Id);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Projet non supprimé", "Le projet n'a pas pu être supprimé. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    private async Task DeleteMovementAsync(EnvelopeHistoryItem item)
    {
        if (item.Line.MovementId is not { } id
            || !await _confirm("Supprimer le mouvement", $"Supprimer « {item.Label} » du {item.DateText} ({item.AmountText}) de l'historique du projet ? Un virement éventuel reste dans vos opérations."))
        {
            return;
        }

        try
        {
            _envelopes.DeleteMovement(id);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Mouvement non supprimé", "Le mouvement n'a pas pu être supprimé. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    private void ShowError(string message)
    {
        LoadError = message;
        HasLoadError = true;
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
