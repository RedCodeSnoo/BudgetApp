using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Savings;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Envelopes;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Savings;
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
/// Page « Épargne » (§7.1, §7.5, phase 12) : comptes d'épargne et total, évolution sur douze mois, versements et retraits du mois choisi, puis
/// enveloppes virtuelles (réservé, couverture, disponible ou déficit, objectif, contributions, retraits, historique). Aucune règle ici : elles
/// viennent de <c>Core</c> (<see cref="SavingsOverview"/>, <see cref="EnvelopeRules"/>). L'épargne réelle, les enveloppes et les économies
/// budgétaires restent séparées (§7.1).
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

    /// <summary>Objectifs d'épargne liés à un compte (demande de l'utilisateur du 2026-11-25) ; donnés par la composition.</summary>
    public SavingsGoalRepository? GoalStore { get; set; }

    public Func<SavingsGoalFormViewModel, Task<bool>>? OpenGoalForm { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<SavingsGoalRowViewModel> Goals { get; set; } = [];

    [ObservableProperty]
    public partial bool HasGoals { get; set; }

    public bool CanManageGoals => GoalStore is not null && OpenGoalForm is not null;

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    public void Refresh()
    {
        IReadOnlyList<Account> accounts;
        IReadOnlyList<AccountType> types;
        EnvelopeData data;
        IReadOnlyList<SavingsGoal> goals;
        try
        {
            accounts = _accounts.GetAccounts();
            goals = GoalStore?.GetGoals() ?? [];
            types = _accounts.GetTypes();
            _operationList = _operations.GetOperations();
            _categoryList = _categories.GetCategories();
            data = _envelopes.GetData();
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
            BuildGoals(accounts, goals, today);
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
    }

    [RelayCommand]
    private void NextMonth()
    {
        _month = CalendarPeriods.MonthContaining(_month.End.AddDays(1));
        SafeBuildFlows();
    }

    [RelayCommand]
    private void CurrentMonth()
    {
        _month = CalendarPeriods.MonthContaining(Today());
        SafeBuildFlows();
    }

    [RelayCommand]
    private async Task NewEnvelopeAsync()
    {
        if (await _openEnvelopeForm(new EnvelopeFormViewModel(_envelopes, _categoryList, null, Today, _showMessage)))
            Refresh();
    }

    [RelayCommand]
    private async Task NewGoalAsync()
    {
        if (GoalStore is null || OpenGoalForm is null)
            return;
        if (await OpenGoalForm(new SavingsGoalFormViewModel(GoalStore, _accountList, _savingsIds, null, Today, _showMessage)))
            Refresh();
    }

    private void BuildGoals(IReadOnlyList<Account> accounts, IReadOnlyList<SavingsGoal> goals, DateOnly today)
    {
        var byId = accounts.ToDictionary(a => a.Id);
        Goals = goals
            .Where(g => byId.ContainsKey(g.AccountId))
            .Select(g => new SavingsGoalRowViewModel(
                g, byId[g.AccountId].Name, byId[g.AccountId].ColorKey, SavingsGoalRules.Evaluate(g, byId[g.AccountId], _operationList, today), EditGoalAsync, DeleteGoalAsync))
            .ToList();
        HasGoals = Goals.Count > 0;
        OnPropertyChanged(nameof(CanManageGoals));
    }

    private async Task EditGoalAsync(SavingsGoalRowViewModel row)
    {
        if (GoalStore is null || OpenGoalForm is null)
            return;
        if (await OpenGoalForm(new SavingsGoalFormViewModel(GoalStore, _accountList, _savingsIds, row.Goal, Today, _showMessage)))
            Refresh();
    }

    private async Task DeleteGoalAsync(SavingsGoalRowViewModel row)
    {
        if (GoalStore is null || !await _confirm("Supprimer l'objectif", $"Supprimer l'objectif « {row.Name} » ? Le compte et ses opérations ne changent pas."))
            return;
        try
        {
            GoalStore.Delete(row.Goal.Id);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Objectif non supprimé", "L'objectif n'a pas pu être supprimé. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    private void BuildSavings(IReadOnlyList<Account> accounts, DateOnly today)
    {
        var balances = SavingsOverview.Balances(accounts, _savingsIds, _operationList, today);
        SavingsAccounts = balances
            .OrderBy(b => b.Account.Name, Comparer<string>.Create(NameRules.CompareForSort))
            .Select(b => new SavingsAccountItem(b.Account.Name, MoneyFormatter.Format(b.Balance), b.Balance.Sign < 0, b.Account.ColorKey, b.Account.IconKey ?? "piggy-bank"))
            .ToList();
        HasSavingsAccounts = SavingsAccounts.Count > 0;
        SavingsTotalText = MoneyFormatter.Format(SavingsOverview.Split(accounts, _savingsIds, _operationList, today).Savings);

        var points = SavingsOverview.Evolution(accounts, _savingsIds, _operationList, today, EvolutionMonths);
        EvolutionLabels = points.Select(p => FrenchDate.ShortMonth(p.Month.Start)).ToList();
        EvolutionSeries =
        [
            new ChartSeries("Épargne totale", "IncomeBrush", points.Select(p => (double?)p.Total.Cents / 100).ToList(), points.Select(p => MoneyFormatter.Format(p.Total)).ToList(), Area: true),
        ];
        var max = points.Select(p => Math.Abs((decimal)p.Total.Cents)).DefaultIfEmpty(0).Max();
        Evolution = points
            .Select(p => new SavingsPointItem(
                FrenchDate.MonthYearTitle(p.Month.Start),
                MoneyFormatter.Format(p.Total),
                max == 0 ? 0 : (double)(Math.Abs((decimal)p.Total.Cents) * 100 / max)))
            .ToList();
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

    private void BuildFlows()
    {
        var today = Today();
        MonthText = FrenchDate.MonthYearTitle(_month.Start);
        IsCurrentMonth = _month.Contains(today);
        var flows = SavingsOverview.Flows(_operationList, _savingsIds, _month, today);
        DepositsText = MoneyFormatter.Format(flows.Deposits);
        WithdrawalsText = MoneyFormatter.Format(flows.Withdrawals);
        IncomeText = MoneyFormatter.Format(flows.Income);
        ExpensesText = MoneyFormatter.Format(flows.Expenses);
        NetText = (flows.Net.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(flows.Net);
    }

    private void BuildEnvelopes(IReadOnlyList<Account> accounts, EnvelopeData data, DateOnly today)
    {
        var categoryNames = _categoryList.ToDictionary(c => c.Id, c => c.Name);
        var rows = new List<EnvelopeRowViewModel>();
        foreach (var envelope in data.Envelopes)
        {
            var expenses = EnvelopeRules.AssignedExpenses(envelope.Id, _operationList, data.Assignments, today);
            var movements = data.Movements.Where(m => m.EnvelopeId == envelope.Id).ToList();
            var status = EnvelopeRules.Status(envelope, movements, expenses);
            rows.Add(new EnvelopeRowViewModel(
                envelope,
                status,
                EnvelopeRules.History(movements, expenses),
                envelope.RuleCategoryId is { } rule ? categoryNames.GetValueOrDefault(rule) : null,
                MoveAsync,
                EditEnvelopeAsync,
                DeleteEnvelopeAsync,
                DeleteMovementAsync));
        }

        Envelopes = rows;
        HasEnvelopes = rows.Count > 0;

        var active = Patrimony.Total(accounts.Select(a => (a.State, BalanceCalculator.RealBalance(a.InitialBalance, a.Id, _operationList, today))));
        var coverage = EnvelopeRules.Coverage(rows.Select(r => r.Status), active);
        ReservedText = MoneyFormatter.Format(coverage.Reserved);
        ActiveBalancesText = MoneyFormatter.Format(coverage.ActiveBalances);
        FreeFundsText = MoneyFormatter.Format(coverage.FreeFunds);
        IsCoverageExceeded = coverage.IsExceeded;
    }

    private async Task MoveAsync(EnvelopeRowViewModel row, EnvelopeMovementKind kind)
    {
        if (await _openMovementForm(new EnvelopeMovementViewModel(_envelopes, row.Envelope, row.Status, kind, Today, _showMessage)))
            Refresh();
    }

    private async Task EditEnvelopeAsync(EnvelopeRowViewModel row)
    {
        if (await _openEnvelopeForm(new EnvelopeFormViewModel(_envelopes, _categoryList, row.Envelope, Today, _showMessage)))
            Refresh();
    }

    private async Task DeleteEnvelopeAsync(EnvelopeRowViewModel row)
    {
        var message = $"Supprimer l'enveloppe « {row.Name} » et son historique ? Les dépenses affectées sont conservées dans vos comptes ; elles ne sont plus rattachées à aucune enveloppe. Cette action est définitive.";
        if (!await _confirm("Supprimer l'enveloppe", message))
            return;

        try
        {
            _envelopes.Delete(row.Envelope.Id);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Enveloppe non supprimée", "L'enveloppe n'a pas pu être supprimée. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    private async Task DeleteMovementAsync(EnvelopeHistoryItem item)
    {
        if (item.Line.MovementId is not { } id
            || !await _confirm("Supprimer le mouvement", $"Supprimer « {item.Label} » du {item.DateText} ({item.AmountText}) de l'historique de l'enveloppe ?"))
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
