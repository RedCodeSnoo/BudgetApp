using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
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
        var flow = CashFlow.Summarize(_operationList, _period, today, accountId);
        var before = CashFlow.Summarize(_operationList, previous, today, accountId);
        IncomeText = MoneyFormatter.Format(flow.Income);
        ExpenseText = MoneyFormatter.Format(flow.Expense);
        NetText = Signed(flow.Net);
        IsNetNegative = flow.Net.Sign < 0;
        SavingsRateText = Statistics.SavingsRateTenths(flow.Income, flow.Expense) is { } rate ? PercentFormatter.FormatTenths(rate) : "—";
        (IncomeChangeText, IsIncomeUp) = Change(flow.Income, before.Income);
        (ExpenseChangeText, IsExpenseUp) = Change(flow.Expense, before.Expense);
    }

    private static (string Text, bool IsUp) Change(Money now, Money before)
    {
        var difference = now - before;
        return (Signed(difference), difference.Sign > 0);
    }

    private void BuildShares(long? accountId, DateOnly today)
    {
        var expenses = Statistics.CategoryBreakdown(_lines, _period, accountId);
        (ExpenseSlices, Shares) = Donut(expenses);
        HasShares = Shares.Count > 0;
        var income = Statistics.IncomeBreakdown(_operationList, _period, today, accountId);
        (IncomeSlices, IncomeShares) = Donut(income);
        HasIncomeShares = IncomeShares.Count > 0;
    }

    /// <summary>Diagramme de flux de l'argent (demande de l'utilisateur du 2026-11-25) : d'où vient l'argent de la période et où il va.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartSlice> FlowSources { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSlice> FlowUses { get; set; } = [];

    [ObservableProperty]
    public partial string FlowTotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasFlow { get; set; }

    [ObservableProperty]
    public partial string FlowNote { get; set; } = string.Empty;

    /// <summary>Index de la première destination qui n'est pas une dépense (épargne, non dépensé) : le diagramme les sépare en deux groupes.</summary>
    [ObservableProperty]
    public partial int FlowUseBreak { get; set; } = -1;

    private void BuildFlow(long? accountId, DateOnly today)
    {
        var savingsIds = SavingsOverview.SavingsAccountIds(_accountList, _typeList);
        var flow = MoneyFlow.Build(_operationList, _splits, _period, today, savingsIds, accountId);
        HasFlow = !flow.IsEmpty;
        FlowTotalText = MoneyFormatter.Format(flow.Total);
        FlowSources = flow.Sources.Select((n, rank) => FlowSlice(n, rank, flow.Total)).ToList();
        FlowUses = flow.Uses.Select((n, rank) => FlowSlice(n, rank + 3, flow.Total)).ToList();
        var expenseNodes = flow.Uses.Count(n => n.Kind is FlowNodeKind.Expense or FlowNodeKind.OtherExpenses);
        FlowUseBreak = expenseNodes > 0 && expenseNodes < flow.Uses.Count ? expenseNodes : -1;
        FlowNote = accountId is null
            ? "Les virements entre vos comptes courants ne figurent pas ici ; les virements nets vers vos comptes d'épargne apparaissent comme « Épargne »."
            : "Vue d'un seul compte : les virements ne figurent pas dans ce diagramme.";
    }

    private ChartSlice FlowSlice(FlowNode node, int rank, Money total)
    {
        var (label, color) = node.Kind switch
        {
            FlowNodeKind.Income => (CategoryLooks.Name(node.CategoryId, _categoryById), CategoryLooks.ChartColor(node.CategoryId, _categoryById, rank)),
            FlowNodeKind.Expense => (CategoryLooks.Name(node.CategoryId, _categoryById), CategoryLooks.ChartColor(node.CategoryId, _categoryById, rank)),
            FlowNodeKind.OtherExpenses => ($"Autres ({node.GroupedCount} catégories)", "gray"),
            FlowNodeKind.SavingsWithdrawal => ("Retraits d'épargne", "yellow"),
            FlowNodeKind.Shortfall => ("Pris sur vos soldes", "red"),
            FlowNodeKind.Savings => ("Épargne (virements)", "green"),
            _ => ("Non dépensé", "teal"),
        };
        var share = MoneyFlow.ShareTenths(node.Amount, total) is { } tenths ? PercentFormatter.FormatTenths(tenths) : null;
        return new ChartSlice(label, node.Amount.Cents, color, MoneyFormatter.Format(node.Amount), share);
    }

    // Un anneau garde les six premières catégories et regroupe les autres ; la légende détaille toutes les catégories.
    private (IReadOnlyList<ChartSlice> Slices, IReadOnlyList<ShareItem> Legend) Donut(IReadOnlyList<CategoryShare> shares)
    {
        var legend = shares.Select((s, rank) =>
        {
            var look = CategoryLooks.For(s.CategoryId, _categoryById);
            return new ShareItem(
                CategoryLooks.Name(s.CategoryId, _categoryById),
                MoneyFormatter.Format(s.Amount),
                s.PercentTenths is { } tenths ? PercentFormatter.FormatTenths(tenths) : "—",
                s.PercentTenths is { } value ? Math.Clamp(value / 10.0, 0, 100) : 0,
                CategoryLooks.ChartColor(s.CategoryId, _categoryById, rank),
                look.IconKind);
        }).ToList();

        var groups = Statistics.Group(shares, DonutCategories);
        var slices = groups.Top.Select((s, rank) => new ChartSlice(
                legend[rank].Name, s.Amount.Cents, legend[rank].ColorKey, legend[rank].AmountText, legend[rank].PercentText + " du total"))
            .ToList();
        if (groups.OthersCount > 0)
        {
            slices.Add(new ChartSlice(
                $"Autres ({groups.OthersCount} catégories)", groups.Others.Cents, "gray", MoneyFormatter.Format(groups.Others),
                groups.OthersPercentTenths is { } tenths ? PercentFormatter.FormatTenths(tenths) + " du total" : null));
        }

        return (slices, legend);
    }

    private IReadOnlyList<DatePeriod> BuildMonths(ReportPeriodKind kind, DateOnly today, long? accountId)
    {
        var count = kind == ReportPeriodKind.Year ? 12 : TrendMonths;
        var figures = Statistics.Months(_operationList, _period.End, count, today, accountId)
            .Where(m => m.Month.Start <= today)
            .ToList();
        TrendTitle = kind == ReportPeriodKind.Year ? $"Cash flow mois par mois ({_period.Start.Year})" : "Cash flow sur six mois";
        Months = ToMonthItems(figures.Select(f => (f.Month, f.Income, f.Expense, f.Net)).ToList());
        MonthLabels = figures.Select(f => ShortMonth(f.Month)).ToList();
        var cashFlow = CashFlowChartData.From(figures.Select(f => new CashFlowMonth(ShortMonth(f.Month), f.Income, f.Expense, null, f.Net)).ToList());
        FlowSeries = cashFlow.Series;
        FlowOverlays = cashFlow.Overlays;

        if (figures.Count == 0)
        {
            AverageText = "Aucun mois écoulé dans cette période.";
            return [];
        }

        Int128 income = 0, expense = 0;
        foreach (var f in figures)
        {
            income += f.Income.Cents;
            expense += f.Expense.Cents;
        }

        var averageIncome = Money.FromCents((long)RoundedDivision.Divide(income, figures.Count));
        var averageExpense = Money.FromCents((long)RoundedDivision.Divide(expense, figures.Count));
        AverageText = $"Moyenne mensuelle sur {figures.Count} mois : revenus {MoneyFormatter.Format(averageIncome)}, dépenses {MoneyFormatter.Format(averageExpense)}.";
        return figures.Select(f => f.Month).ToList();
    }

    private void BuildBalances(IReadOnlyList<DatePeriod> months, DateOnly today, long? accountId)
    {
        BalanceTitle = accountId is null ? "Solde des comptes actifs et de l'épargne" : "Solde du compte";
        var points = Statistics.BalanceEvolution(_accountList, _operationList, months, today, accountId);
        Balances = points.Select(p => new BalanceItem(FrenchDate.MonthYearTitle(p.Month.Start), MoneyFormatter.Format(p.Balance), p.Balance.Sign < 0)).ToList();
        var series = new List<ChartSeries>
        {
            new(accountId is null ? "Tous les comptes actifs" : "Solde du compte", "AccentBrush",
                AlignTo(months, points, p => p.Balance), AlignTexts(months, points, p => p.Balance), Area: true),
        };

        var ids = SavingsOverview.SavingsAccountIds(_accountList, _typeList);
        if (accountId is null && _typeList.Any(t => t.IsSavings))
        {
            var savings = Statistics.BalanceEvolution(_accountList.Where(a => ids.Contains(a.Id) && a.State == AccountState.Active), _operationList, months, today);
            series.Add(new ChartSeries("Épargne", "IncomeBrush", AlignTo(months, savings, p => p.Balance), AlignTexts(months, savings, p => p.Balance), Area: true));
        }

        BalanceSeries = series;
    }

    private static List<double?> AlignTo(IReadOnlyList<DatePeriod> months, IReadOnlyList<BalancePoint> points, Func<BalancePoint, Money> value) =>
        months.Select(m => points.FirstOrDefault(p => p.Month == m) is { } p ? (double?)value(p).Cents / 100 : null).ToList();

    private static List<string> AlignTexts(IReadOnlyList<DatePeriod> months, IReadOnlyList<BalancePoint> points, Func<BalancePoint, Money> value) =>
        months.Select(m => points.FirstOrDefault(p => p.Month == m) is { } p ? MoneyFormatter.Format(value(p)) : "—").ToList();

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
        var totals = Statistics.BalanceEvolution(savingsAccounts, _operationList, months, today).ToDictionary(p => p.Month);
        var rows = months.Select(month =>
        {
            var flows = SavingsOverview.Flows(_operationList, ids, month, today);
            return (month, flows.Deposits, flows.Withdrawals, totals.TryGetValue(month, out var point) ? point.Balance : Money.Zero);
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

        var overview = BudgetOverview.Build(BudgetPeriodKind.Monthly, _period, _categoryList, _budgetList, _lines);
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
        Comparison = Statistics.Compare(_lines, _period, previous, accountId)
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
