using System;
using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Core.Reports;
using BudgetApp.Core.Savings;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Les graphiques de la page Statistiques qui peuvent s'ouvrir en grand.</summary>
public enum ChartKind
{
    Flow,
    Expenses,
    Income,
    CashFlow,
    Balances,
}

/// <summary>Les données lues par la page Statistiques, transmises telles quelles à la vue agrandie (aucune nouvelle lecture).</summary>
public sealed record StatisticsData(
    IReadOnlyList<Operation> Operations,
    IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> Splits,
    IReadOnlyList<Account> Accounts,
    IReadOnlyList<AccountType> Types,
    IReadOnlyList<Category> Categories,
    IReadOnlyList<Series> Series);

/// <summary>
/// Un graphique de la page Statistiques ouvert en grand, par-dessus l'application (demande de l'utilisateur du 2026-12-04) : chacun choisit sa
/// propre période — pas du jour, de la semaine, du mois ou de l'année, flèches pour avancer ou reculer, retour à aujourd'hui — et son compte.
/// Flux et anneaux : une période. Cash flow et soldes : une suite de périodes qui finit par la période choisie ; les périodes futures sont
/// prévues avec les opérations prévues et récurrentes (barres estompées, pointillés). Tous les calculs viennent de Core.
/// </summary>
public partial class ChartExplorerViewModel : ViewModelBase
{
    private readonly StatisticsData _data;
    private readonly Func<DateOnly> _today;
    private readonly Action _close;
    private readonly IReadOnlyDictionary<long, Category> _categories;
    private DatePeriod _period;

    public ChartExplorerViewModel(
        ChartKind kind, StatisticsData data, long? accountId, ChartGranularity granularity, DateOnly anchor, Func<DateOnly> today, Action close,
        bool forecast = false)
    {
        _isForecast = forecast;
        Kind = kind;
        _data = data;
        _today = today;
        _close = close;
        _categories = data.Categories.ToDictionary(c => c.Id);
        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes") }
            .Concat(data.Accounts.Select(a => FilterChoiceViewModel.ForId(a.State == AccountState.Archived ? a.Name + " (archivé)" : a.Name, a.Id)))
            .ToList();
        _selectedAccount = AccountChoices.FirstOrDefault(c => c.Id is not null && c.Id == accountId) ?? AccountChoices[0];
        _granularity = granularity;
        _period = ChartPeriods.Containing(granularity, anchor);
        Title = kind switch
        {
            ChartKind.Flow => "Flux de l'argent",
            ChartKind.Expenses => "Où va votre argent",
            ChartKind.Income => "D'où vient votre argent",
            ChartKind.CashFlow => "Cash flow",
            _ => "Solde des comptes",
        };
        Build();
    }

    public ChartKind Kind { get; }

    public string Title { get; }

    public bool IsFlow => Kind == ChartKind.Flow;

    public bool IsDonut => Kind is ChartKind.Expenses or ChartKind.Income;

    public bool IsCashFlow => Kind == ChartKind.CashFlow;

    public bool IsBalances => Kind == ChartKind.Balances;

    /// <summary>Cash flow et soldes montrent une suite de périodes ; les autres, une seule.</summary>
    public bool IsSeries => Kind is ChartKind.CashFlow or ChartKind.Balances;

    public IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; }

    private FilterChoiceViewModel? _selectedAccount;

    public FilterChoiceViewModel? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (SetProperty(ref _selectedAccount, value))
                Build();
        }
    }

    private ChartGranularity _granularity;

    public ChartGranularity Granularity
    {
        get => _granularity;
        private set
        {
            if (!SetProperty(ref _granularity, value))
                return;
            // Le nouveau pas reprend la date affichée (le jour d'aujourd'hui s'il est dans la période, sinon son début).
            var anchor = _period.Contains(_today()) ? _today() : _period.Start;
            _period = ChartPeriods.Containing(value, anchor);
            OnPropertyChanged(nameof(IsDay));
            OnPropertyChanged(nameof(IsWeek));
            OnPropertyChanged(nameof(IsMonth));
            OnPropertyChanged(nameof(IsYear));
            Build();
        }
    }

    private bool _isForecast;

    /// <summary>Mode Prévision : la période entière, opérations prévues et récurrentes à venir comprises (la période en cours devient prévue).</summary>
    public bool IsForecast
    {
        get => _isForecast;
        private set
        {
            if (!SetProperty(ref _isForecast, value))
                return;
            OnPropertyChanged(nameof(IsRealMode));
            Build();
        }
    }

    public bool IsRealMode => !IsForecast;

    [RelayCommand]
    private void ShowReal() => IsForecast = false;

    [RelayCommand]
    private void ShowForecast() => IsForecast = true;

    /// <summary>Opérations et « aujourd'hui » d'une période : réelles, ou avenir connu jusqu'à sa fin en mode Prévision.</summary>
    private (IReadOnlyList<Operation> Operations, DateOnly AsOf) View(DatePeriod period, DateOnly today)
    {
        if (!IsForecast)
            return (_data.Operations, today);
        var asOf = KnownFuture.AsOf(period, today);
        return (KnownFuture.WithUpcomingSeries(_data.Operations, _data.Series, _data.Accounts.ToDictionary(a => a.Id, a => a.State), today, asOf), asOf);
    }

    public bool IsDay => Granularity == ChartGranularity.Day;

    public bool IsWeek => Granularity == ChartGranularity.Week;

    public bool IsMonth => Granularity == ChartGranularity.Month;

    public bool IsYear => Granularity == ChartGranularity.Year;

    [ObservableProperty]
    public partial string PeriodText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    // Flux.
    [ObservableProperty]
    public partial IReadOnlyList<FlowChartNode> FlowNodes { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<FlowChartLink> FlowLinks { get; set; } = [];

    [ObservableProperty]
    public partial double FlowHeight { get; set; } = 360;

    // Anneaux.
    [ObservableProperty]
    public partial IReadOnlyList<ChartSlice> Slices { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareItem> Legend { get; set; } = [];

    [ObservableProperty]
    public partial string TotalText { get; set; } = string.Empty;

    // Cash flow et soldes.
    [ObservableProperty]
    public partial IReadOnlyList<string> Labels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> Series { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> Overlays { get; set; } = [];

    [RelayCommand]
    private void ShowDay() => Granularity = ChartGranularity.Day;

    [RelayCommand]
    private void ShowWeek() => Granularity = ChartGranularity.Week;

    [RelayCommand]
    private void ShowMonth() => Granularity = ChartGranularity.Month;

    [RelayCommand]
    private void ShowYear() => Granularity = ChartGranularity.Year;

    [RelayCommand]
    private void Previous()
    {
        _period = ChartPeriods.Shift(Granularity, _period, -1);
        Build();
    }

    [RelayCommand]
    private void Next()
    {
        _period = ChartPeriods.Shift(Granularity, _period, 1);
        Build();
    }

    [RelayCommand]
    private void Today()
    {
        _period = ChartPeriods.Containing(Granularity, _today());
        Build();
    }

    [RelayCommand]
    private void Close() => _close();

    private void Build()
    {
        var today = _today();
        var accountId = SelectedAccount?.Id;
        try
        {
            switch (Kind)
            {
                case ChartKind.Flow:
                    BuildFlow(today, accountId);
                    break;
                case ChartKind.Expenses:
                case ChartKind.Income:
                    BuildDonut(today, accountId);
                    break;
                case ChartKind.CashFlow:
                    BuildCashFlow(today, accountId);
                    break;
                default:
                    BuildBalances(today, accountId);
                    break;
            }
        }
        catch (OverflowException)
        {
            Note = "Un total dépasse la capacité de calcul de l'application.";
            IsEmpty = true;
        }
    }

    private void BuildFlow(DateOnly today, long? accountId)
    {
        PeriodText = StatisticsChartData.Title(Granularity, _period);
        var (operations, asOf) = View(_period, today);
        var flow = MoneyFlowTree.Build(operations, _data.Splits, _period, asOf, accountId, maxBranches: 12, maxLeaves: 10);
        var chart = StatisticsChartData.Flow(flow, _categories, _data.Accounts.ToDictionary(a => a.Id, a => a.Name));
        FlowNodes = chart.Nodes;
        FlowLinks = chart.Links;
        FlowHeight = Math.Max(560, chart.Height);
        IsEmpty = flow.IsEmpty;
        Note = accountId is null
            ? "Tous les comptes : les virements entre vos comptes ne font ni entrer ni sortir d'argent, ils ne figurent pas ici."
            : "Un seul compte : l'argent reçu par virement est à gauche, l'argent envoyé par virement à droite.";
    }

    private void BuildDonut(DateOnly today, long? accountId)
    {
        PeriodText = StatisticsChartData.Title(Granularity, _period);
        var (operations, asOf) = View(_period, today);
        var shares = Kind == ChartKind.Expenses
            ? Statistics.CategoryBreakdown(SpendingLines.From(operations, asOf, _data.Splits), _period, accountId)
            : Statistics.IncomeBreakdown(operations, _period, asOf, accountId);
        (Slices, Legend) = StatisticsChartData.Donut(shares, _categories, 8);
        var total = Money.Zero;
        foreach (var share in shares)
            total += share.Amount;
        TotalText = MoneyFormatter.Format(total);
        IsEmpty = shares.Count == 0;
        Note = Kind == ChartKind.Expenses ? "Dépenses par catégorie, sous-opérations comprises." : "Revenus par catégorie.";
    }

    private IReadOnlyList<DatePeriod> Window(out IReadOnlyList<Operation> known, DateOnly today)
    {
        var periods = ChartPeriods.Window(Granularity, _period.Start, ChartPeriods.DefaultCount(Granularity));
        known = KnownFuture.WithUpcomingSeries(_data.Operations, _data.Series, _data.Accounts.ToDictionary(a => a.Id, a => a.State), today, periods[^1].End);
        PeriodText = $"{StatisticsChartData.Title(Granularity, periods[0])} → {StatisticsChartData.Title(Granularity, periods[^1])}";
        Labels = periods.Select(p => StatisticsChartData.ShortLabel(Granularity, p)).ToList();
        return periods;
    }

    private void BuildCashFlow(DateOnly today, long? accountId)
    {
        var periods = Window(out var known, today);
        var months = periods.Select(p =>
        {
            var predicted = p.Start > today || (IsForecast && p.Contains(today));
            var figures = CashFlow.Summarize(predicted ? known : _data.Operations, p, predicted ? p.End : today, accountId);
            return new CashFlowMonth(StatisticsChartData.ShortLabel(Granularity, p), figures.Income, figures.Expense, null, figures.Net, predicted);
        }).ToList();
        var chart = CashFlowChartData.SideBySide(months);
        Series = chart.Series;
        Overlays = chart.Overlays;
        IsEmpty = false;
        Note = months.Any(m => m.Predicted)
            ? "Barres estompées : périodes à venir, avec les opérations prévues et récurrentes ; vos habitudes ne sont pas estimées."
            : "Revenus et dépenses de chaque période ; la courbe donne leur différence.";
    }

    private void BuildBalances(DateOnly today, long? accountId)
    {
        var periods = Window(out var known, today);
        var series = new List<ChartSeries>();
        var points = KnownFuture.BalancesByPeriod(_data.Accounts, known, periods, today, accountId);
        series.AddRange(StatisticsChartData.ProjectedLine(points, accountId is null ? "Tous les comptes actifs" : "Solde du compte", "AccentBrush"));
        var savingsIds = SavingsOverview.SavingsAccountIds(_data.Accounts, _data.Types);
        if (accountId is null && savingsIds.Count > 0)
        {
            var savings = KnownFuture.BalancesByPeriod(_data.Accounts.Where(a => savingsIds.Contains(a.Id)), known, periods, today);
            series.AddRange(StatisticsChartData.ProjectedLine(savings, "Épargne", "IncomeBrush"));
        }

        Series = series;
        Overlays = [];
        IsEmpty = false;
        Note = "Solde en fin de période (aujourd'hui pour la période en cours). Pointillés : projection avec les opérations prévues et récurrentes.";
    }
}
