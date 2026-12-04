using System;
using System.Collections.Generic;
using System.IO;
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
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une catégorie d'une répartition : nom, couleur, icône, montant, part écrite et barre (0 à 100).</summary>
public sealed record ShareItem(string Name, string AmountText, string PercentText, double Bar, string ColorKey = "gray", string IconKind = "tag");

/// <summary>Un mois des tendances : revenus, dépenses, différence, et barres relatives au plus grand montant affiché.</summary>
public sealed record MonthItem(string MonthText, string IncomeText, string ExpenseText, string NetText, double IncomeBar, double ExpenseBar, bool IsNegative);

/// <summary>Un point d'évolution d'un solde : mois, date, solde.</summary>
public sealed record BalanceItem(string MonthText, string BalanceText, bool IsNegative);

/// <summary>Une catégorie comparée à la période précédente : montants, écart et variation écrits, sens de l'évolution.</summary>
public sealed record ComparisonItem(
    string Name, string ColorKey, string IconKind, string CurrentText, string PreviousText, string DifferenceText, string ChangeText, bool IsUp, bool IsDown);

/// <summary>
/// Page « Statistiques » (§16) : indicateurs de la période (revenus, dépenses, différence, taux d'épargne, évolution par rapport à la période
/// précédente), anneaux des dépenses et des revenus par catégorie, barres revenus/dépenses mois par mois, courbes des soldes et de l'épargne,
/// budgets comparés aux dépenses, et comparaison catégorie par catégorie avec la période précédente. Données réelles seulement ; virements et
/// ajustements exclus des revenus et dépenses. Tous les calculs viennent de <c>Core</c> (<see cref="Statistics"/>, <see cref="BudgetOverview"/>,
/// <see cref="SavingsOverview"/>) ; les graphiques reçoivent des montants déjà formatés.
/// </summary>
public partial class StatisticsViewModel : ViewModelBase, IRefreshablePage
{
    private const int TrendMonths = 6;
    private const int DonutCategories = 6;

    private readonly OperationRepository _operations;
    private readonly AccountRepository _accounts;
    private readonly CategoryRepository _categories;
    private readonly BudgetRepository _budgets;
    private readonly TimeProvider _clock;

    private IReadOnlyList<Operation> _operationList = [];
    private IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> _splits = new Dictionary<long, IReadOnlyList<SplitPart>>();
    private IReadOnlyList<Account> _accountList = [];
    private IReadOnlyList<AccountType> _typeList = [];
    private IReadOnlyList<Category> _categoryList = [];
    private IReadOnlyDictionary<long, Category> _categoryById = new Dictionary<long, Category>();
    private IReadOnlyList<Budget> _budgetList = [];
    private IReadOnlyList<SpendingLine> _lines = [];
    private DatePeriod _period;
    private bool _ready;
    private IReadOnlyList<Series> _seriesList = [];

    // Ce que montrent les graphiques : les opérations réelles (mode Réel) ou l'avenir connu de la période (mode Prévision), et le jour qui sert
    // d'« aujourd'hui » (la fin de la période en Prévision).
    private IReadOnlyList<Operation> _viewOps = [];
    private IReadOnlyList<SpendingLine> _viewLines = [];
    private DateOnly _asOf;

    /// <summary>
    /// Mode Prévision (demande de l'utilisateur du 2026-12-04, comme au tableau de bord) : toute la période choisie, avec les opérations prévues et
    /// les opérations récurrentes à venir ; sinon mode Réel (ce qui est fait).
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRealMode), nameof(IncomeLabel), nameof(ExpenseLabel), nameof(NetLabel), nameof(ModeNote))]
    public partial bool IsForecast { get; set; }

    public bool IsRealMode => !IsForecast;

    // Un compte choisi compte aussi ses virements (demande de l'utilisateur du 2026-12-04 : un livret ne reçoit que des virements) :
    // on parle alors d'entrées et de sorties, et de variation de son solde.
    private bool IsSingleAccount => SelectedAccount?.Id is not null;

    public string IncomeLabel => IsSingleAccount ? (IsForecast ? "Entrées prévues" : "Entrées") : (IsForecast ? "Revenus prévus" : "Revenus");

    public string ExpenseLabel => IsSingleAccount ? (IsForecast ? "Sorties prévues" : "Sorties") : (IsForecast ? "Dépenses prévues" : "Dépenses");

    public string NetLabel => IsSingleAccount
        ? IsForecast ? "Variation prévue du solde" : "Variation du solde"
        : IsForecast ? "Solde prévu de la période" : "Solde de la période";

    /// <summary>Seconde ligne de la carte principale : taux d'épargne (tous les comptes) ou solde du compte en fin de période.</summary>
    [ObservableProperty]
    public partial string HeroDetail { get; set; } = string.Empty;

    public string ModeNote => IsForecast
        ? "Prévision : toute la période, avec vos opérations prévues et vos opérations récurrentes à venir (vos habitudes ne sont pas estimées). Barres estompées et pointillés : à venir."
        : "Réel : seulement ce qui est déjà fait.";

    partial void OnIsForecastChanged(bool value) => Build();

    [RelayCommand]
    private void ShowReal() => IsForecast = false;

    [RelayCommand]
    private void ShowForecast() => IsForecast = true;

    /// <summary>Le jour qui sert d'« aujourd'hui » pour une période : sa fin en mode Prévision si elle est à venir, sinon aujourd'hui.</summary>
    private DateOnly AsOf(DatePeriod period) => IsForecast ? KnownFuture.AsOf(period, Today()) : Today();

    /// <summary>Séries récurrentes, pour les périodes futures des graphiques agrandis ; données par la composition.</summary>
    public Func<IReadOnlyList<Series>>? SeriesSource { get; set; }

    /// <summary>Ouvre un graphique en grand par-dessus l'application (demande de l'utilisateur du 2026-12-04) ; donné par la composition.</summary>
    public Action<ViewModelBase>? ShowOverlay { get; set; }

    public Action? CloseOverlay { get; set; }

    public StatisticsViewModel(OperationRepository operations, AccountRepository accounts, CategoryRepository categories, BudgetRepository budgets, TimeProvider clock)
    {
        _operations = operations;
        _accounts = accounts;
        _categories = categories;
        _budgets = budgets;
        _clock = clock;
        KindChoices = [new("Mois", ReportPeriodKind.Month), new("Année", ReportPeriodKind.Year)];
        SelectedKind = KindChoices[0];
        _period = ReportPeriods.Containing(ReportPeriodKind.Month, Today());
        Refresh();
    }

    public IReadOnlyList<PeriodKindChoice> KindChoices { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsMonth))]
    [NotifyPropertyChangedFor(nameof(IsYear))]
    public partial PeriodKindChoice? SelectedKind { get; set; }

    public bool IsMonth => SelectedKind?.Kind == ReportPeriodKind.Month;

    public bool IsYear => SelectedKind?.Kind == ReportPeriodKind.Year;

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial string PeriodText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string PreviousPeriodText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IncomeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExpenseText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsNetNegative { get; set; }

    [ObservableProperty]
    public partial string SavingsRateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IncomeChangeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsIncomeUp { get; set; }

    [ObservableProperty]
    public partial string ExpenseChangeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsExpenseUp { get; set; }

    // Anneau des dépenses et sa légende.
    [ObservableProperty]
    public partial IReadOnlyList<ChartSlice> ExpenseSlices { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareItem> Shares { get; set; } = [];

    [ObservableProperty]
    public partial bool HasShares { get; set; }

    // Anneau des revenus et sa légende.
    [ObservableProperty]
    public partial IReadOnlyList<ChartSlice> IncomeSlices { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ShareItem> IncomeShares { get; set; } = [];

    [ObservableProperty]
    public partial bool HasIncomeShares { get; set; }

    // Barres revenus / dépenses par mois et courbes des soldes.
    [ObservableProperty]
    public partial IReadOnlyList<string> MonthLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> FlowSeries { get; set; } = [];

    /// <summary>Courbe du solde de chaque mois, par-dessus les barres de cash flow.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> FlowOverlays { get; set; } = [];


    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> BalanceSeries { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> SavingsFlowSeries { get; set; } = [];

    [ObservableProperty]
    public partial string TrendTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<MonthItem> Months { get; set; } = [];

    [ObservableProperty]
    public partial string AverageText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BalanceTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<BalanceItem> Balances { get; set; } = [];

    [ObservableProperty]
    public partial bool HasSavings { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<MonthItem> SavingsMonths { get; set; } = [];

    // Budgets.
    [ObservableProperty]
    public partial bool HasBudgetComparison { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> BudgetLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> BudgetSeries { get; set; } = [];

    [ObservableProperty]
    public partial string BudgetedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpentWithBudgetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BudgetRemainingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpentWithoutBudgetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BudgetNote { get; set; } = string.Empty;

    // Comparaison avec la période précédente.
    [ObservableProperty]
    public partial IReadOnlyList<ComparisonItem> Comparison { get; set; } = [];

    [ObservableProperty]
    public partial bool HasComparison { get; set; }

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    public void Refresh()
    {
        try
        {
            _operationList = _operations.GetOperations();
            _accountList = _accounts.GetAccounts();
            _typeList = _accounts.GetTypes();
            _categoryList = _categories.GetCategories();
            _budgetList = _budgets.GetBudgets();
            _splits = _operations.GetSplits();
            _seriesList = SeriesSource?.Invoke() ?? [];
            _lines = SpendingLines.From(_operationList, Today(), _splits);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Les statistiques n'ont pas pu être lues. Aucune donnée n'a été modifiée.";
            HasLoadError = true;
            return;
        }

        _categoryById = _categoryList.ToDictionary(c => c.Id);
        _ready = false;
        var accountId = SelectedAccount?.Id;
        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes") }
            .Concat(_accountList.Select(a => FilterChoiceViewModel.ForId(a.State == AccountState.Archived ? a.Name + " (archivé)" : a.Name, a.Id)))
            .ToList();
        SelectedAccount = AccountChoices.FirstOrDefault(c => c.Id is not null && c.Id == accountId) ?? AccountChoices[0];
        _ready = true;
        Build();
    }

    partial void OnSelectedKindChanged(PeriodKindChoice? value)
    {
        if (value is not null)
            _period = ReportPeriods.Containing(value.Kind, Today());
        Build();
    }

    partial void OnSelectedAccountChanged(FilterChoiceViewModel? value) => Build();

    [RelayCommand]
    private void ShowMonth() => SelectedKind = KindChoices[0];

    [RelayCommand]
    private void ShowYear() => SelectedKind = KindChoices[1];

    [RelayCommand]
    private void PreviousPeriod()
    {
        if (SelectedKind is null || ReportPeriods.Previous(SelectedKind.Kind, _period) is not { } previous)
            return;
        _period = previous;
        Build();
    }

    [RelayCommand]
    private void NextPeriod()
    {
        if (SelectedKind is null || ReportPeriods.Next(SelectedKind.Kind, _period) is not { } next)
            return;
        _period = next;
        Build();
    }

    [RelayCommand]
    private void CurrentPeriod()
    {
        if (SelectedKind is null)
            return;
        _period = ReportPeriods.Containing(SelectedKind.Kind, Today());
        Build();
    }

    /// <summary>
    /// Ouvre un graphique en grand (« flow », « expenses », « income », « cashflow », « balances ») : il démarre sur la période et le compte de la
    /// page, puis chacun se règle à part.
    /// </summary>
    [RelayCommand]
    private void OpenChart(string? name)
    {
        if (ShowOverlay is null || SelectedKind is null)
            return;
        var kind = name switch
        {
            "flow" => ChartKind.Flow,
            "expenses" => ChartKind.Expenses,
            "income" => ChartKind.Income,
            "cashflow" => ChartKind.CashFlow,
            _ => ChartKind.Balances,
        };
        var granularity = SelectedKind.Kind == ReportPeriodKind.Year ? ChartGranularity.Year : ChartGranularity.Month;
        if (kind is ChartKind.CashFlow or ChartKind.Balances)
            granularity = ChartGranularity.Month;
        var anchor = kind is ChartKind.CashFlow or ChartKind.Balances ? _period.End : _period.Start;
        var data = new StatisticsData(_operationList, _splits, _accountList, _typeList, _categoryList, _seriesList);
        ShowOverlay(new ChartExplorerViewModel(kind, data, SelectedAccount?.Id, granularity, anchor, Today, () => CloseOverlay?.Invoke(), IsForecast));
    }

    private void Build()
    {
        if (!_ready || SelectedKind is null)
            return;

        var today = Today();
        var kind = SelectedKind.Kind;
        var accountId = SelectedAccount?.Id;
        var previous = ReportPeriods.Previous(kind, _period) ?? _period;
        PeriodText = kind == ReportPeriodKind.Year ? "Année " + _period.Start.Year : FrenchDate.MonthYearTitle(_period.Start);
        PreviousPeriodText = kind == ReportPeriodKind.Year ? "par rapport à " + previous.Start.Year : "par rapport à " + FrenchDate.MonthYear(previous.Start);
        try
        {
            _asOf = AsOf(_period);
            _viewOps = IsForecast
                ? KnownFuture.WithUpcomingSeries(_operationList, _seriesList, _accountList.ToDictionary(a => a.Id, a => a.State), today, _asOf)
                : _operationList;
            _viewLines = IsForecast ? SpendingLines.From(_viewOps, _asOf, _splits) : _lines;
            BuildKpis(previous, today, accountId);
            BuildShares(accountId, today);
            BuildFlow(accountId, today);
            var months = BuildMonths(kind, today, accountId);
            BuildBalances(months, today, accountId);
            BuildSavings(months, today);
            BuildBudgets(kind, accountId);
            BuildComparison(previous, accountId);
            LoadError = string.Empty;
            HasLoadError = false;
        }
        catch (OverflowException)
        {
            LoadError = "Un total dépasse la capacité de calcul de l'application.";
            HasLoadError = true;
        }
    }

    private void BuildKpis(DatePeriod previous, DateOnly today, long? accountId)
    {
        // Tous les comptes : revenus et dépenses ; un compte : entrées et sorties, virements compris.
        var flow = CashFlow.AccountFlows(_viewOps, _period, _asOf, accountId);
        var before = CashFlow.AccountFlows(_viewOps, previous, AsOf(previous), accountId);
        IncomeText = MoneyFormatter.Format(flow.In);
        ExpenseText = MoneyFormatter.Format(flow.Out);
        NetText = Signed(flow.Net);
        IsNetNegative = flow.Net.Sign < 0;
        SavingsRateText = Statistics.SavingsRateTenths(flow.In, flow.Out) is { } rate ? PercentFormatter.FormatTenths(rate) : "—";
        (IncomeChangeText, IsIncomeUp) = Change(flow.In, before.In);
        (ExpenseChangeText, IsExpenseUp) = Change(flow.Out, before.Out);
        OnPropertyChanged(nameof(IncomeLabel));
        OnPropertyChanged(nameof(ExpenseLabel));
        OnPropertyChanged(nameof(NetLabel));
        if (accountId is { } id && _accountList.FirstOrDefault(a => a.Id == id) is { } account)
        {
            var end = _period.Contains(today) && !IsForecast ? today : _period.End;
            var balance = BalanceCalculator.BalanceAt(account.InitialBalance, account.Id, _viewOps, end);
            HeroDetail = (end == today ? "Solde aujourd'hui : " : (end > today ? "Solde prévu au " : "Solde au ") + FrenchDate.Format(end) + " : ")
                + MoneyFormatter.Format(balance);
        }
        else
        {
            HeroDetail = "Taux d'épargne : " + SavingsRateText;
        }
    }

    private static (string Text, bool IsUp) Change(Money now, Money before)
    {
        var difference = now - before;
        return (Signed(difference), difference.Sign > 0);
    }

    private void BuildShares(long? accountId, DateOnly today)
    {
        if (accountId is not null)
        {
            // Un compte : les virements reçus et envoyés comptent, comme dans le flux de l'argent.
            var flow = MoneyFlowTree.Build(_viewOps, _splits, _period, _asOf, accountId, maxBranches: DonutCategories + 1, maxLeaves: 1);
            var names = _accountList.ToDictionary(a => a.Id, a => a.Name);
            (IncomeSlices, IncomeShares) = StatisticsChartData.SourceDonut(flow, _categoryById, names);
            (ExpenseSlices, Shares) = StatisticsChartData.UseDonut(flow, _categoryById, names);
        }
        else
        {
            (ExpenseSlices, Shares) = Donut(Statistics.CategoryBreakdown(_viewLines, _period, accountId));
            (IncomeSlices, IncomeShares) = Donut(Statistics.IncomeBreakdown(_viewOps, _period, _asOf, accountId));
        }

        HasShares = Shares.Count > 0;
        HasIncomeShares = IncomeShares.Count > 0;
    }

    /// <summary>
    /// Flux de l'argent (refonte demandée par l'utilisateur le 2026-12-04) : sources → budget → catégories → détail des opérations. Sur un seul
    /// compte, les virements reçus et envoyés en font partie ; sur tous les comptes, ils n'y figurent pas.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<FlowChartNode> FlowNodes { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<FlowChartLink> FlowLinks { get; set; } = [];

    [ObservableProperty]
    public partial double FlowHeight { get; set; } = 360;

    [ObservableProperty]
    public partial bool HasFlow { get; set; }

    [ObservableProperty]
    public partial string FlowNote { get; set; } = string.Empty;

    /// <summary>Nombre d'opérations détaillées par catégorie dans l'aperçu de la page (la vue agrandie en montre davantage).</summary>
    public const int PreviewLeaves = 6;

    private void BuildFlow(long? accountId, DateOnly today)
    {
        var flow = MoneyFlowTree.Build(_viewOps, _splits, _period, _asOf, accountId, maxBranches: 8, maxLeaves: PreviewLeaves);
        var chart = StatisticsChartData.Flow(flow, _categoryById, _accountList.ToDictionary(a => a.Id, a => a.Name));
        HasFlow = !flow.IsEmpty;
        FlowNodes = chart.Nodes;
        FlowLinks = chart.Links;
        FlowHeight = chart.Height;
        FlowNote = accountId is null
            ? "Tous les comptes : les virements entre vos comptes ne font ni entrer ni sortir d'argent, ils ne figurent pas ici."
            : "Un seul compte : l'argent reçu par virement est à gauche, l'argent envoyé par virement à droite.";
    }

    // Un anneau garde les six premières catégories et regroupe les autres ; la légende détaille toutes les catégories.
    private (IReadOnlyList<ChartSlice> Slices, IReadOnlyList<ShareItem> Legend) Donut(IReadOnlyList<CategoryShare> shares) =>
        StatisticsChartData.Donut(shares, _categoryById, DonutCategories);

    private IReadOnlyList<DatePeriod> BuildMonths(ReportPeriodKind kind, DateOnly today, long? accountId)
    {
        var count = kind == ReportPeriodKind.Year ? 12 : TrendMonths;
        // Réel : les mois écoulés seulement ; Prévision : tous les mois de la période, les mois à venir étant prévus.
        var figures = Statistics.Months(_viewOps, _period.End, count, _asOf, accountId)
            .Where(m => IsForecast || m.Month.Start <= today)
            .ToList();
        bool Predicted(DatePeriod month) => IsForecast && (month.Start > today || month.Contains(today));
        TrendTitle = kind == ReportPeriodKind.Year ? $"Cash flow mois par mois ({_period.Start.Year})" : "Cash flow sur six mois";
        // Un compte : entrées et sorties, virements compris (un livret ne reçoit que des virements).
        var flows = figures.Select(f =>
        {
            var a = CashFlow.AccountFlows(_viewOps, f.Month, _asOf, accountId);
            return (f.Month, In: a.In, Out: a.Out, Net: a.Net);
        }).ToList();
        Months = ToMonthItems(flows.Select(f => (f.Month, f.In, f.Out, f.Net)).ToList());
        MonthLabels = figures.Select(f => ShortMonth(f.Month) + (Predicted(f.Month) ? " (prévu)" : string.Empty)).ToList();
        var cashFlow = CashFlowChartData.SideBySide(
            flows.Select(f => new CashFlowMonth(ShortMonth(f.Month), f.In, f.Out, null, f.Net, Predicted(f.Month))).ToList(),
            accountId is null ? "Revenus" : "Entrées", accountId is null ? "Dépenses" : "Sorties");
        FlowSeries = cashFlow.Series;
        FlowOverlays = cashFlow.Overlays;

        if (figures.Count == 0)
        {
            AverageText = "Aucun mois écoulé dans cette période.";
            return [];
        }

        Int128 income = 0, expense = 0;
        foreach (var f in flows)
        {
            income += f.In.Cents;
            expense += f.Out.Cents;
        }

        var averageIncome = Money.FromCents((long)RoundedDivision.Divide(income, figures.Count));
        var averageExpense = Money.FromCents((long)RoundedDivision.Divide(expense, figures.Count));
        AverageText = $"Moyenne mensuelle sur {figures.Count} mois : {(accountId is null ? "revenus" : "entrées")} {MoneyFormatter.Format(averageIncome)}, "
            + $"{(accountId is null ? "dépenses" : "sorties")} {MoneyFormatter.Format(averageExpense)}.";
        return figures.Select(f => f.Month).ToList();
    }

    private void BuildBalances(IReadOnlyList<DatePeriod> months, DateOnly today, long? accountId)
    {
        BalanceTitle = accountId is null ? "Solde des comptes actifs et de l'épargne" : "Solde du compte";
        // Solde en fin de mois (aujourd'hui pour le mois en cours) ; en Prévision, les mois à venir sont projetés (pointillés).
        var points = KnownFuture.BalancesByPeriod(_accountList, _viewOps, months, today, accountId);
        Balances = points.Select(p => new BalanceItem(FrenchDate.MonthYearTitle(p.Month.Start), MoneyFormatter.Format(p.Total), p.Total.Sign < 0)).ToList();
        var series = new List<ChartSeries>(StatisticsChartData.ProjectedLine(points, accountId is null ? "Tous les comptes actifs" : "Solde du compte", "AccentBrush"));

        var ids = SavingsOverview.SavingsAccountIds(_accountList, _typeList);
        if (accountId is null && _typeList.Any(t => t.IsSavings))
        {
            var savings = KnownFuture.BalancesByPeriod(_accountList.Where(a => ids.Contains(a.Id)), _viewOps, months, today);
            series.AddRange(StatisticsChartData.ProjectedLine(savings, "Épargne", "IncomeBrush"));
        }

        BalanceSeries = series;
    }


    // Épargne : versements et retraits du mois (présentés à part des revenus et dépenses, §16) et total de l'épargne en fin de mois.
    private void BuildSavings(IReadOnlyList<DatePeriod> months, DateOnly today)
    {
        var ids = SavingsOverview.SavingsAccountIds(_accountList, _typeList);
        HasSavings = _typeList.Any(t => t.IsSavings);
        if (!HasSavings)
        {
            SavingsMonths = [];
            SavingsFlowSeries = [];
            return;
        }

        var savingsAccounts = _accountList.Where(a => ids.Contains(a.Id) && a.State == AccountState.Active).ToList();
        var totals = KnownFuture.BalancesByPeriod(savingsAccounts, _viewOps, months, today).ToDictionary(p => p.Month);
        var rows = months.Select(month =>
        {
            var flows = SavingsOverview.Flows(_viewOps, ids, month, AsOf(month));
            return (month, flows.Deposits, flows.Withdrawals, totals.TryGetValue(month, out var point) ? point.Total : Money.Zero);
        }).ToList();
        SavingsMonths = ToMonthItems(rows);
        SavingsFlowSeries =
        [
            new ChartSeries("Versements", "Accent2Brush", rows.Select(r => (double?)r.Deposits.Cents / 100).ToList(), rows.Select(r => MoneyFormatter.Format(r.Deposits)).ToList()),
            new ChartSeries("Retraits", "WarningBrush", rows.Select(r => (double?)r.Withdrawals.Cents / 100).ToList(), rows.Select(r => MoneyFormatter.Format(r.Withdrawals)).ToList()),
        ];
    }

    private void BuildBudgets(ReportPeriodKind kind, long? accountId)
    {
        HasBudgetComparison = kind == ReportPeriodKind.Month && accountId is null && _budgetList.Count > 0;
        BudgetNote = kind == ReportPeriodKind.Year
            ? "La comparaison budgets/dépenses se fait par mois : choisissez « Mois »."
            : accountId is not null
                ? "Un budget couvre tous les comptes : la comparaison n'est pas affichée quand un compte est choisi."
                : _budgetList.Count == 0 ? "Aucun budget défini (page Budgets)." : "Budgets mensuels comparés aux dépenses du mois.";
        if (!HasBudgetComparison)
        {
            BudgetLabels = [];
            BudgetSeries = [];
            return;
        }

        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, _period, _categoryList, _budgetList, _viewLines);
        var totals = overview.Totals;
        BudgetedText = MoneyFormatter.Format(totals.Budgeted);
        SpentWithBudgetText = MoneyFormatter.Format(totals.SpentWithBudget);
        BudgetRemainingText = Signed(totals.Remaining);
        SpentWithoutBudgetText = MoneyFormatter.Format(totals.SpentWithoutBudget);
        var withBudget = overview.Lines.Where(l => l.Status is not null).ToList();
        BudgetLabels = withBudget.Select(l => l.Category.Name).ToList();
        BudgetSeries =
        [
            new ChartSeries("Budget", "AccentBrush", withBudget.Select(l => (double?)l.Status!.Budget.Cents / 100).ToList(), withBudget.Select(l => MoneyFormatter.Format(l.Status!.Budget)).ToList()),
            new ChartSeries("Dépensé", "ExpenseBrush", withBudget.Select(l => (double?)l.Spent.Cents / 100).ToList(), withBudget.Select(l => MoneyFormatter.Format(l.Spent)).ToList()),
        ];
    }

    private void BuildComparison(DatePeriod previous, long? accountId)
    {
        Comparison = Statistics.Compare(_viewLines, _period, previous, accountId)
            .Select(c =>
            {
                var look = CategoryLooks.For(c.CategoryId, _categoryById);
                return new ComparisonItem(
                    CategoryLooks.Name(c.CategoryId, _categoryById),
                    look.ColorKey,
                    look.IconKind,
                    MoneyFormatter.Format(c.Current),
                    MoneyFormatter.Format(c.Previous),
                    Signed(c.Difference),
                    c.ChangeTenths is { } tenths ? (tenths > 0 ? "+" : string.Empty) + PercentFormatter.FormatTenths(tenths) : "nouveau",
                    c.Difference.Sign > 0,
                    c.Difference.Sign < 0);
            })
            .ToList();
        HasComparison = Comparison.Count > 0;
    }

    // Les colonnes « revenus » et « dépenses » sont réutilisées pour l'épargne (versements, retraits) ; la troisième est la différence ou le total.
    private static IReadOnlyList<MonthItem> ToMonthItems(IReadOnlyList<(DatePeriod Month, Money First, Money Second, Money Third)> rows)
    {
        var max = rows.SelectMany(r => new[] { r.First.Cents, r.Second.Cents }).DefaultIfEmpty(0).Max();
        double Bar(Money amount) => max <= 0 ? 0 : (double)((decimal)amount.Cents * 100 / max);
        return rows
            .Select(r => new MonthItem(
                FrenchDate.MonthYearTitle(r.Month.Start),
                MoneyFormatter.Format(r.First),
                MoneyFormatter.Format(r.Second),
                MoneyFormatter.Format(r.Third),
                Bar(r.First),
                Bar(r.Second),
                r.Third.Sign < 0))
            .ToList();
    }

    internal static string ShortMonth(DatePeriod month) => FrenchDate.ShortMonth(month.Start);

    private static string Signed(Money amount) => (amount.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(amount);

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
