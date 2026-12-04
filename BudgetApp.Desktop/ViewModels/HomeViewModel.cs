using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Core.Reports;
using BudgetApp.Core.Savings;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un compte signalé sur le tableau de bord : solde réel négatif ou découvert autorisé dépassé (§7.2).</summary>
public sealed record AccountAlertItem(string Name, string BalanceText, string AlertText);

/// <summary>
/// Tableau de bord (§14 ; refonte demandée par l'utilisateur le 2026-12-04) : patrimoine (ou solde du compte choisi), revenus, dépenses et différence
/// du mois choisi, comptes en alerte, dépenses par catégorie, cash flow sur six mois navigable, épargne avec sa projection, prochaines opérations et
/// opérations récentes. Deux modes : <b>Réel</b> (ce qui est fait, soldes réels d'aujourd'hui) et <b>Prévision</b> (tout le mois choisi, avec les
/// opérations prévues et les opérations récurrentes : patrimoine prévu en fin de mois). Le solde réel et le solde prévu ne sont jamais mélangés :
/// le mode est toujours écrit. Les calculs viennent de <c>Core</c> (<see cref="KnownFuture"/> pour l'avenir connu).
/// </summary>
public partial class HomeViewModel : ViewModelBase, IRefreshablePage
{
    private const int RecentCount = 5;
    internal const int UpcomingDays = 30;

    private readonly AccountRepository _accounts;
    private readonly OperationRepository _operations;
    private readonly CategoryRepository _categories;
    private readonly TimeProvider _clock;
    private readonly Func<OperationFormViewModel, Task<bool>> _openOperationForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;
    private readonly Func<DateOnly, IReadOnlyList<UpcomingItem>>? _upcomingSeries;

    private IReadOnlyList<Account> _accountList = [];
    private IReadOnlyList<Category> _categoryList = [];
    private IReadOnlyList<Operation> _operationList = [];
    private IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> _splits = new Dictionary<long, IReadOnlyList<SplitPart>>();
    private IReadOnlyList<Series> _seriesList = [];
    private IReadOnlySet<long> _savingsIds = new HashSet<long>();
    private DatePeriod _month;
    private DatePeriod _flowEnd;
    private bool _ready;

    /// <summary>Nombre de mois du graphique de cash flow.</summary>
    public const int FlowMonths = 6;

    /// <param name="upcomingSeries">Prochaines occurrences des opérations récurrentes (phase 11), ou <c>null</c>.</param>
    public HomeViewModel(
        AccountRepository accounts,
        OperationRepository operations,
        CategoryRepository categories,
        TimeProvider clock,
        Func<OperationFormViewModel, Task<bool>> openOperationForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm,
        Func<DateOnly, IReadOnlyList<UpcomingItem>>? upcomingSeries = null)
    {
        _accounts = accounts;
        _operations = operations;
        _categories = categories;
        _clock = clock;
        _openOperationForm = openOperationForm;
        _showMessage = showMessage;
        _confirm = confirm;
        _upcomingSeries = upcomingSeries;
        _month = CalendarPeriods.MonthContaining(Today());
        _flowEnd = _month;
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

    /// <summary>Mode Prévision : tout le mois choisi, opérations prévues et récurrentes comprises ; sinon mode Réel (ce qui est fait).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRealMode), nameof(ShowUpcoming), nameof(RecentColumnSpan), nameof(RecentColumnStart), nameof(IncomeLabel), nameof(ExpenseLabel),
        nameof(NetLabel), nameof(ExpensesTitle))]
    public partial bool IsForecast { get; set; }

    public bool IsRealMode => !IsForecast;

    /// <summary>Les prochaines opérations ne sont montrées qu'en mode Réel (demande de l'utilisateur du 2026-12-04).</summary>
    public bool ShowUpcoming => !IsForecast;

    /// <summary>Sans la carte des prochaines opérations, les opérations récentes prennent toute la largeur.</summary>
    public int RecentColumnSpan => IsForecast ? 2 : 1;

    public int RecentColumnStart => IsForecast ? 0 : 1;

    public string IncomeLabel => IsForecast ? "Revenus prévus du mois" : "Revenus du mois";

    public string ExpenseLabel => IsForecast ? "Dépenses prévues du mois" : "Dépenses du mois";

    public string NetLabel => IsForecast ? "Revenus − dépenses prévus" : "Revenus − dépenses";

    public string ExpensesTitle => IsForecast ? "Dépenses prévues du mois par catégorie" : "Dépenses du mois par catégorie";

    /// <summary>« Soldes réels, aujourd'hui » ou « Avec les opérations prévues et récurrentes ».</summary>
    [ObservableProperty]
    public partial string BalanceCaption { get; set; } = string.Empty;

    partial void OnIsForecastChanged(bool value) => Build();

    [RelayCommand]
    private void ShowReal() => IsForecast = false;

    [RelayCommand]
    private void ShowForecast() => IsForecast = true;

    /// <summary>« Juil. 2026 – décembre 2026 » : les six mois du graphique de cash flow, déplaçables avec ses flèches.</summary>
    [ObservableProperty]
    public partial string FlowTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasPredictedFlow { get; set; }

    [RelayCommand]
    private void PreviousFlow()
    {
        _flowEnd = CalendarPeriods.MonthContaining(_flowEnd.Start.AddDays(-1));
        SafeBuild(BuildCashFlow);
    }

    [RelayCommand]
    private void NextFlow()
    {
        _flowEnd = CalendarPeriods.MonthContaining(_flowEnd.End.AddDays(1));
        SafeBuild(BuildCashFlow);
    }

    /// <summary>Carte « Épargne » : épargne d'aujourd'hui, prévue à l'horizon choisi (1 an ou 5 ans), et sa courbe.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOneYear), nameof(IsFiveYears))]
    public partial int SavingsHorizonYears { get; set; } = 1;

    public bool IsOneYear => SavingsHorizonYears == 1;

    public bool IsFiveYears => SavingsHorizonYears == 5;

    partial void OnSavingsHorizonYearsChanged(int value) => Build();

    [RelayCommand]
    private void ShowOneYear() => SavingsHorizonYears = 1;

    [RelayCommand]
    private void ShowFiveYears() => SavingsHorizonYears = 5;

    [ObservableProperty]
    public partial bool HasSavings { get; set; }

    [ObservableProperty]
    public partial string SavingsNowText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SavingsProjectedLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SavingsProjectedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SavingsPerMonthText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> SavingsLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> SavingsSeries { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<SavingsAccountItem> SavingsAccounts { get; set; } = [];

    /// <summary>Le mois en cours, mis en valeur dans le graphique de l'épargne.</summary>
    [ObservableProperty]
    public partial int SavingsHighlight { get; set; } = -1;

    /// <summary>Séries récurrentes, pour le mode Prévision et la projection de l'épargne ; données par la composition.</summary>
    public Func<IReadOnlyList<Series>>? SeriesSource { get; set; }

    /// <summary>Dépenses du mois affiché par catégorie (anneau) et les principales catégories (légende).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartSlice> ExpenseSlices { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareItem> TopCategories { get; set; } = [];

    [ObservableProperty]
    public partial bool HasExpenses { get; set; }

    /// <summary>Revenus et dépenses des six mois qui finissent par le mois affiché.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> MonthLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> FlowSeries { get; set; } = [];

    /// <summary>Courbe du solde de chaque mois, par-dessus les barres de cash flow.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> FlowOverlays { get; set; } = [];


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
            _seriesList = SeriesSource?.Invoke() ?? [];
            _savingsIds = SavingsOverview.SavingsAccountIds(_accountList, _accounts.GetTypes());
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

    // Changer le mois du tableau de bord place aussi le graphique de cash flow sur les six mois qui finissent par ce mois.
    [RelayCommand]
    private void PreviousMonth()
    {
        _month = CalendarPeriods.MonthContaining(_month.Start.AddDays(-1));
        _flowEnd = _month;
        Build();
    }

    [RelayCommand]
    private void NextMonth()
    {
        _month = CalendarPeriods.MonthContaining(_month.End.AddDays(1));
        _flowEnd = _month;
        Build();
    }

    [RelayCommand]
    private void CurrentMonth()
    {
        _month = CalendarPeriods.MonthContaining(Today());
        _flowEnd = _month;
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
            // En mode Prévision, les calculs habituels tournent sur l'avenir connu, « aujourd'hui » devenant la fin du mois choisi.
            var asOf = IsForecast ? KnownFuture.AsOf(_month, today) : today;
            var operations = IsForecast ? KnownOperations(today, asOf) : _operationList;
            BuildBalances(today, accountId, operations, asOf);
            var flow = CashFlow.Summarize(operations, _month, asOf, accountId);
            IncomeText = MoneyFormatter.Format(flow.Income);
            ExpenseText = MoneyFormatter.Format(flow.Expense);
            NetText = (flow.Net.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(flow.Net);
            IsNetNegative = flow.Net.Sign < 0;
            BuildCharts(asOf, accountId, operations);
            BuildCashFlow();
            BuildSavings(today);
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
            .Select(operation => new OperationRowViewModel(
                operation, today, names, categoryNames, states, _ => Task.CompletedTask, _ => Task.CompletedTask, categories: _categoryList.ToDictionary(c => c.Id)))
            .ToList();
        HasRecent = RecentRows.Count > 0;

        var upcoming = OperationSelections.Upcoming(_operationList, today, UpcomingDays, accountId)
            .Select(operation => UpcomingItem.From(operation, names, categoryNames, _categoryList.ToDictionary(c => c.Id)))
            .ToList();
        if (_upcomingSeries is not null)
            upcoming.AddRange(_upcomingSeries(today).Where(item => accountId is null || item.AccountIds.Contains(accountId.Value)));
        UpcomingRows = upcoming.OrderBy(item => item.Date).ToList();
        HasUpcoming = UpcomingRows.Count > 0;
    }

    /// <summary>Les opérations réelles et l'avenir connu (prévues, occurrences des séries) jusqu'à <paramref name="until"/>.</summary>
    private IReadOnlyList<Operation> KnownOperations(DateOnly today, DateOnly until) =>
        KnownFuture.WithUpcomingSeries(_operationList, _seriesList, _accountList.ToDictionary(a => a.Id, a => a.State), today, until);

    /// <summary>
    /// Patrimoine ou solde du compte choisi : soldes réels d'aujourd'hui en mode Réel ; soldes prévus à la fin du mois choisi en mode Prévision
    /// (soldes réels à la fin d'un mois passé). Les alertes portent toujours sur les soldes réels d'aujourd'hui.
    /// </summary>
    private void BuildBalances(DateOnly today, long? accountId, IReadOnlyList<Operation> operations, DateOnly asOf)
    {
        var balances = _accountList.ToDictionary(
            account => account.Id,
            account => BalanceCalculator.RealBalance(account.InitialBalance, account.Id, _operationList, today));
        var shown = IsForecast
            ? _accountList.ToDictionary(account => account.Id, account => BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, operations, _month.End))
            : balances;
        var monthEnd = FrenchDate.Format(_month.End);

        if (accountId is { } id && _accountList.FirstOrDefault(account => account.Id == id) is { } selected)
        {
            BalanceLabel = IsForecast ? $"Solde prévu de « {selected.Name} » au {monthEnd}" : $"Solde réel de « {selected.Name} »";
            BalanceText = MoneyFormatter.Format(shown[id]);
            IsBalanceNegative = shown[id].Sign < 0;
        }
        else
        {
            var total = Patrimony.Total(_accountList.Select(account => (account.State, shown[account.Id])));
            BalanceLabel = IsForecast ? $"Patrimoine prévu au {monthEnd}" : "Patrimoine total (soldes réels des comptes actifs)";
            BalanceText = MoneyFormatter.Format(total);
            IsBalanceNegative = total.Sign < 0;
        }

        BalanceCaption = !IsForecast
            ? "Soldes réels, aujourd'hui"
            : _month.End <= today ? "Soldes réels à la fin de ce mois passé" : "Avec les opérations prévues et récurrentes";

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

    private void BuildCharts(DateOnly asOf, long? accountId, IReadOnlyList<Operation> operations)
    {
        var categories = _categoryList.ToDictionary(c => c.Id);
        var lines = SpendingLines.From(operations, asOf, _splits);
        var shares = Statistics.CategoryBreakdown(lines, _month, accountId);
        var groups = Statistics.Group(shares, 5);
        var slices = groups.Top.Select((s, rank) => new ChartSlice(
                CategoryLooks.Name(s.CategoryId, categories), s.Amount.Cents, CategoryLooks.ChartColor(s.CategoryId, categories, rank),
                MoneyFormatter.Format(s.Amount), s.PercentTenths is { } t ? PercentFormatter.FormatTenths(t) + " des dépenses" : null))
            .ToList();
        if (groups.OthersCount > 0)
            slices.Add(new ChartSlice("Autres", groups.Others.Cents, "gray", MoneyFormatter.Format(groups.Others)));
        ExpenseSlices = slices;
        TopCategories = groups.Top.Select((s, rank) => new ShareItem(
                CategoryLooks.Name(s.CategoryId, categories),
                MoneyFormatter.Format(s.Amount),
                s.PercentTenths is { } t ? PercentFormatter.FormatTenths(t) : "—",
                s.PercentTenths is { } v ? Math.Clamp(v / 10.0, 0, 100) : 0,
                CategoryLooks.ChartColor(s.CategoryId, categories, rank),
                CategoryLooks.For(s.CategoryId, categories).IconKind))
            .ToList();
        HasExpenses = slices.Count > 0;
    }

    /// <summary>
    /// Cash flow des six mois qui finissent par le mois du graphique : réel pour les mois passés (et le mois en cours en mode Réel), prévu (opérations
    /// prévues et récurrentes) pour les mois futurs (et le mois en cours en mode Prévision), en barres estompées.
    /// </summary>
    private void BuildCashFlow()
    {
        var today = Today();
        var accountId = SelectedAccount?.Id;
        var known = KnownOperations(today, _flowEnd.End);
        var real = Statistics.Months(_operationList, _flowEnd.End, FlowMonths, today, accountId);
        var forecast = Statistics.Months(known, _flowEnd.End, FlowMonths, KnownFuture.AsOf(_flowEnd, today), accountId);
        var months = real.Select((m, i) =>
        {
            var predicted = m.Month.Start > today || (IsForecast && m.Month.Contains(today));
            var figures = predicted ? forecast[i] : m;
            return new CashFlowMonth(FrenchDate.ShortMonth(m.Month.Start) + (predicted ? " (prévu)" : string.Empty), figures.Income, figures.Expense, null, figures.Net,
                predicted);
        }).ToList();
        MonthLabels = months.Select(m => m.Label).ToList();
        var cashFlow = CashFlowChartData.SideBySide(months);
        FlowSeries = cashFlow.Series;
        FlowOverlays = cashFlow.Overlays;
        HasPredictedFlow = months.Any(m => m.Predicted);
        FlowTitle = $"{FrenchDate.MonthYearTitle(real[0].Month.Start)} – {FrenchDate.MonthYearTitle(real[^1].Month.Start).ToLowerInvariant()}";
    }

    /// <summary>
    /// Carte « Épargne » : comptes d'épargne actifs (tous, quel que soit le compte choisi), douze mois passés puis la projection sur un ou cinq ans,
    /// avec les opérations prévues et récurrentes (sans estimation des habitudes).
    /// </summary>
    private void BuildSavings(DateOnly today)
    {
        var current = CalendarPeriods.MonthContaining(today);
        var end = CalendarPeriods.MonthContaining(current.Start.AddMonths(12 * SavingsHorizonYears));
        var savings = _accountList.Where(a => a.State == AccountState.Active && _savingsIds.Contains(a.Id)).ToList();
        HasSavings = savings.Count > 0;
        if (!HasSavings)
        {
            SavingsSeries = [];
            SavingsLabels = [];
            SavingsAccounts = [];
            return;
        }

        var known = KnownOperations(today, end.End);
        var points = KnownFuture.SavingsByMonth(_accountList, _savingsIds, known, current.Start.AddMonths(-11), end.Start, today);
        var chart = SavingsChartData.From(points, today);
        SavingsLabels = chart.Labels;
        SavingsSeries = chart.Series;
        SavingsHighlight = chart.HighlightIndex;
        var now = points.Single(p => p.Month.Start == current.Start).Total;
        var projected = points[^1].Total;
        SavingsNowText = MoneyFormatter.Format(now);
        SavingsProjectedLabel = $"Prévue fin {FrenchDate.MonthYearTitle(end.Start).ToLowerInvariant()}";
        SavingsProjectedText = MoneyFormatter.Format(projected);
        var perMonth = Money.FromCents((long)RoundedDivision.Divide((Int128)projected.Cents - now.Cents, 12 * SavingsHorizonYears));
        SavingsPerMonthText = (perMonth.Sign > 0 ? "+" : perMonth.Sign < 0 ? "−" : string.Empty) + MoneyFormatter.Format(perMonth.Sign < 0 ? -perMonth : perMonth) + " par mois";
        SavingsAccounts = savings
            .OrderBy(a => a.Name, Comparer<string>.Create(NameRules.CompareForSort))
            .Select(a =>
            {
                var balance = BalanceCalculator.RealBalance(a.InitialBalance, a.Id, _operationList, today);
                return new SavingsAccountItem(a.Name, MoneyFormatter.Format(balance), balance.Sign < 0, a.ColorKey, a.IconKey ?? "piggy-bank");
            })
            .ToList();
    }

    private void SafeBuild(Action build)
    {
        try
        {
            build();
        }
        catch (OverflowException)
        {
            LoadError = "Un total dépasse la capacité de calcul de l'application.";
            HasLoadError = true;
        }
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
