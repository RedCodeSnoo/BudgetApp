using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un compte signalé sur le tableau de bord : solde réel négatif ou découvert autorisé dépassé (§7.2).</summary>
public sealed record AccountAlertItem(string Name, string BalanceText, string AlertText);

/// <summary>
/// Tableau de bord (§14) : patrimoine total (ou solde réel du compte choisi), revenus, dépenses et différence du mois choisi, comptes en alerte,
/// budgets mensuels du mois, opérations récentes et prochaines opérations prévues, raccourci « Nouvelle opération ». Le solde affiché est
/// toujours le <b>solde réel</b> ; le reste des budgets est une notion distincte, affichée à part. Les calculs viennent de <c>Core</c>.
/// </summary>
public partial class HomeViewModel : ViewModelBase, IRefreshablePage
{
    private const int RecentCount = 5;
    internal const int UpcomingDays = 30;

    private readonly AccountRepository _accounts;
    private readonly OperationRepository _operations;
    private readonly CategoryRepository _categories;
    private readonly BudgetRepository _budgets;
    private readonly TimeProvider _clock;
    private readonly Func<OperationFormViewModel, Task<bool>> _openOperationForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;
    private readonly Func<DateOnly, IReadOnlyList<UpcomingItem>>? _upcomingSeries;

    private IReadOnlyList<Account> _accountList = [];
    private IReadOnlyList<Category> _categoryList = [];
    private IReadOnlyList<Operation> _operationList = [];
    private IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> _splits = new Dictionary<long, IReadOnlyList<SplitPart>>();
    private IReadOnlyList<Budget> _budgetList = [];
    private DatePeriod _month;
    private bool _ready;

    /// <param name="upcomingSeries">Prochaines occurrences des opérations récurrentes (phase 11), ou <c>null</c>.</param>
    public HomeViewModel(
        AccountRepository accounts,
        OperationRepository operations,
        CategoryRepository categories,
        BudgetRepository budgets,
        TimeProvider clock,
        Func<OperationFormViewModel, Task<bool>> openOperationForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm,
        Func<DateOnly, IReadOnlyList<UpcomingItem>>? upcomingSeries = null)
    {
        _accounts = accounts;
        _operations = operations;
        _categories = categories;
        _budgets = budgets;
        _clock = clock;
        _openOperationForm = openOperationForm;
        _showMessage = showMessage;
        _confirm = confirm;
        _upcomingSeries = upcomingSeries;
        _month = CalendarPeriods.MonthContaining(Today());
        AccountChoices = [FilterChoiceViewModel.All("Tous les comptes")];
        SelectedAccount = AccountChoices[0];
    }

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial string MonthText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCurrentMonth { get; set; }

    [ObservableProperty]
    public partial string BalanceLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBalanceNegative { get; set; }

    [ObservableProperty]
    public partial string IncomeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExpenseText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsNetNegative { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<AccountAlertItem> Alerts { get; set; } = [];

    [ObservableProperty]
    public partial bool HasAlerts { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<BudgetRowViewModel> BudgetRows { get; set; } = [];

    [ObservableProperty]
    public partial bool HasBudgets { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<OperationRowViewModel> RecentRows { get; set; } = [];

    [ObservableProperty]
    public partial bool HasRecent { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<UpcomingItem> UpcomingRows { get; set; } = [];

    [ObservableProperty]
    public partial bool HasUpcoming { get; set; }

    /// <summary>Aucun compte : un état vide invite à en créer un.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool HasData { get; set; }

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    /// <summary>
    /// Enveloppes proposées dans le formulaire d'opération (phase 12) ; <c>null</c> : aucun choix d'enveloppe. Une panne de lecture n'empêche pas
    /// de saisir l'opération : le choix d'enveloppe est alors simplement absent.
    /// </summary>
    public Func<IReadOnlyList<Envelope>>? EnvelopeSource { get; set; }

    public void Refresh()
    {
        try
        {
            _accountList = _accounts.GetAccounts();
            _categoryList = _categories.GetCategories();
            _operationList = _operations.GetOperations();
            _splits = _operations.GetSplits();
            _budgetList = _budgets.GetBudgets();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Les données n'ont pas pu être lues. Aucune donnée n'a été modifiée.";
            HasLoadError = true;
            HasData = false;
            IsEmpty = false;
            return;
        }

        LoadError = string.Empty;
        HasLoadError = false;

        _ready = false;
        var selected = SelectedAccount?.Id;
        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes") }
            .Concat(_accountList.Select(account => FilterChoiceViewModel.ForId(
                account.State == AccountState.Archived ? account.Name + " (archivé)" : account.Name, account.Id)))
            .ToList();
        SelectedAccount = AccountChoices.FirstOrDefault(choice => choice.Id is not null && choice.Id == selected) ?? AccountChoices[0];
        _ready = true;
        Build();
    }

    partial void OnSelectedAccountChanged(FilterChoiceViewModel? value) => Build();

    [RelayCommand]
    private void PreviousMonth()
    {
        _month = CalendarPeriods.MonthContaining(_month.Start.AddDays(-1));
        Build();
    }

    [RelayCommand]
    private void NextMonth()
    {
        _month = CalendarPeriods.MonthContaining(_month.End.AddDays(1));
        Build();
    }

    [RelayCommand]
    private void CurrentMonth()
    {
        _month = CalendarPeriods.MonthContaining(Today());
        Build();
    }

    [RelayCommand]
    private async Task NewOperationAsync()
    {
        if (!_accountList.Any(account => account.State == AccountState.Active))
        {
            await _showMessage("Aucun compte actif", OperationMessages.NoActiveAccount);
            return;
        }

        var form = OperationFormViewModel.ForCreate(_operations, _accountList, _categoryList, Today, _showMessage, _confirm);
        if (EnvelopeSource is not null)
        {
            try
            {
                form.EnableEnvelopes(EnvelopeSource());
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
            {
                // Sans enveloppes lisibles, le formulaire reste utilisable sans ce choix.
            }
        }
        if (await _openOperationForm(form))
            Refresh();
    }

    private void Build()
    {
        if (!_ready)
            return;

        var today = Today();
        IsEmpty = _accountList.Count == 0;
        HasData = !IsEmpty;
        MonthText = FrenchDate.MonthYearTitle(_month.Start);
        IsCurrentMonth = _month.Contains(today);
        var accountId = SelectedAccount?.Id;

        try
        {
            BuildBalances(today, accountId);
            var flow = CashFlow.Summarize(_operationList, _month, today, accountId);
            IncomeText = MoneyFormatter.Format(flow.Income);
            ExpenseText = MoneyFormatter.Format(flow.Expense);
            NetText = (flow.Net.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(flow.Net);
            IsNetNegative = flow.Net.Sign < 0;
            BuildBudgets(today, accountId);
        }
        catch (OverflowException)
        {
            LoadError = "Un total dépasse la capacité de calcul de l'application.";
            HasLoadError = true;
        }

        var names = _accountList.ToDictionary(account => account.Id, account => account.Name);
        var categoryNames = _categoryList.ToDictionary(category => category.Id, category => category.Name);
        var states = _accountList.ToDictionary(account => account.Id, account => account.State);
        RecentRows = OperationSelections.Recent(_operationList, today, RecentCount, accountId)
            .Select(operation => new OperationRowViewModel(operation, today, names, categoryNames, states, _ => Task.CompletedTask, _ => Task.CompletedTask))
            .ToList();
        HasRecent = RecentRows.Count > 0;

        var upcoming = OperationSelections.Upcoming(_operationList, today, UpcomingDays, accountId)
            .Select(operation => UpcomingItem.From(operation, names, categoryNames))
            .ToList();
        if (_upcomingSeries is not null)
            upcoming.AddRange(_upcomingSeries(today).Where(item => accountId is null || item.AccountIds.Contains(accountId.Value)));
        UpcomingRows = upcoming.OrderBy(item => item.Date).ToList();
        HasUpcoming = UpcomingRows.Count > 0;
    }

    private void BuildBalances(DateOnly today, long? accountId)
    {
        var balances = _accountList.ToDictionary(
            account => account.Id,
            account => BalanceCalculator.RealBalance(account.InitialBalance, account.Id, _operationList, today));

        if (accountId is { } id && _accountList.FirstOrDefault(account => account.Id == id) is { } selected)
        {
            BalanceLabel = $"Solde réel de « {selected.Name} »";
            BalanceText = MoneyFormatter.Format(balances[id]);
            IsBalanceNegative = balances[id].Sign < 0;
        }
        else
        {
            var total = Patrimony.Total(_accountList.Select(account => (account.State, balances[account.Id])));
            BalanceLabel = "Patrimoine total (soldes réels des comptes actifs)";
            BalanceText = MoneyFormatter.Format(total);
            IsBalanceNegative = total.Sign < 0;
        }

        Alerts = _accountList
            .Where(account => account.State == AccountState.Active)
            .Select(account => (account, alert: AccountAlerts.Evaluate(balances[account.Id], account.OverdraftLimit)))
            .Where(item => item.alert != AccountAlert.None)
            .Select(item => new AccountAlertItem(
                item.account.Name,
                MoneyFormatter.Format(balances[item.account.Id]),
                item.alert == AccountAlert.OverdraftExceeded ? "Découvert autorisé dépassé" : "Solde négatif"))
            .ToList();
        HasAlerts = Alerts.Count > 0;
    }

    private void BuildBudgets(DateOnly today, long? accountId)
    {
        // Les budgets se comparent sur toutes les dépenses de la catégorie (§11) : le filtre de compte ne s'y applique pas.
        _ = accountId;
        var lines = SpendingLines.From(_operationList, today, _splits);
        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, _month, _categoryList, _budgetList, lines);
        BudgetRows = overview.Lines
            .Where(line => line.Status is not null)
            .Select(line => new BudgetRowViewModel(line, false, _ => Task.CompletedTask, _ => Task.CompletedTask))
            .ToList();
        HasBudgets = BudgetRows.Count > 0;
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
