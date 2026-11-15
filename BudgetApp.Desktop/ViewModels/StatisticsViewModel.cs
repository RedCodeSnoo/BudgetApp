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
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une catégorie de la répartition des dépenses : nom, montant, part écrite et barre (0 à 100).</summary>
public sealed record ShareItem(string Name, string AmountText, string PercentText, double Bar);

/// <summary>Un mois des tendances : revenus, dépenses, différence, et barres relatives au plus grand montant affiché.</summary>
public sealed record MonthItem(string MonthText, string IncomeText, string ExpenseText, string NetText, double IncomeBar, double ExpenseBar, bool IsNegative);

/// <summary>Un point d'évolution d'un solde : mois, date, solde.</summary>
public sealed record BalanceItem(string MonthText, string BalanceText, bool IsNegative);

/// <summary>
/// Page « Statistiques » (§16) : revenus, dépenses et différence de la période (mois ou année), répartition des dépenses par catégorie (sous-opérations
/// comprises, de la plus coûteuse à la moins coûteuse), tendances mois par mois (six derniers mois, ou les mois de l'année), évolution du solde des
/// comptes et de l'épargne, comparaison budgets/dépenses du mois. Données réelles seulement ; virements et ajustements exclus des revenus et dépenses.
/// Les calculs viennent de <c>Core</c> (<see cref="Statistics"/>, <see cref="BudgetOverview"/>, <see cref="SavingsOverview"/>).
/// </summary>
public partial class StatisticsViewModel : ViewModelBase, IRefreshablePage
{
    private const int TrendMonths = 6;

    private readonly OperationRepository _operations;
    private readonly AccountRepository _accounts;
    private readonly CategoryRepository _categories;
    private readonly BudgetRepository _budgets;
    private readonly TimeProvider _clock;

    private IReadOnlyList<Operation> _operationList = [];
    private IReadOnlyList<Account> _accountList = [];
    private IReadOnlyList<AccountType> _typeList = [];
    private IReadOnlyList<Category> _categoryList = [];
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
    public partial PeriodKindChoice? SelectedKind { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial string PeriodText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IncomeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExpenseText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string NetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsNetNegative { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ShareItem> Shares { get; set; } = [];

    [ObservableProperty]
    public partial bool HasShares { get; set; }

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

    [ObservableProperty]
    public partial bool HasBudgetComparison { get; set; }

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
            _lines = SpendingLines.From(_operationList, Today(), _operations.GetSplits());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Les statistiques n'ont pas pu être lues. Aucune donnée n'a été modifiée.";
            HasLoadError = true;
            return;
        }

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
        PeriodText = kind == ReportPeriodKind.Year ? "Année " + _period.Start.Year : FrenchDate.MonthYearTitle(_period.Start);
        try
        {
            var flow = CashFlow.Summarize(_operationList, _period, today, accountId);
            IncomeText = MoneyFormatter.Format(flow.Income);
            ExpenseText = MoneyFormatter.Format(flow.Expense);
            NetText = (flow.Net.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(flow.Net);
            IsNetNegative = flow.Net.Sign < 0;

            BuildShares(accountId);
            var months = BuildMonths(kind, today, accountId);
            BuildBalances(months, today, accountId);
            BuildSavings(months, today);
            BuildBudgets(kind, accountId);
            LoadError = string.Empty;
            HasLoadError = false;
        }
        catch (OverflowException)
        {
            LoadError = "Un total dépasse la capacité de calcul de l'application.";
            HasLoadError = true;
        }
    }

    private void BuildShares(long? accountId)
    {
        var names = _categoryList.ToDictionary(c => c.Id, c => c.Name);
        var shares = Statistics.CategoryBreakdown(_lines, _period, accountId);
        Shares = shares
            .Select(s => new ShareItem(
                s.CategoryId is { } id ? names.GetValueOrDefault(id, "Catégorie inconnue") : "Sans catégorie",
                MoneyFormatter.Format(s.Amount),
                s.PercentTenths is { } tenths ? PercentFormatter.FormatTenths(tenths) : "—",
                s.PercentTenths is { } value ? Math.Clamp(value / 10.0, 0, 100) : 0))
            .ToList();
        HasShares = Shares.Count > 0;
    }

    private IReadOnlyList<DatePeriod> BuildMonths(ReportPeriodKind kind, DateOnly today, long? accountId)
    {
        var count = kind == ReportPeriodKind.Year ? 12 : TrendMonths;
        var figures = Statistics.Months(_operationList, _period.End, count, today, accountId)
            .Where(m => m.Month.Start <= today)
            .ToList();
        TrendTitle = kind == ReportPeriodKind.Year
            ? $"Mois de l'année {_period.Start.Year}"
            : "Tendances sur les six derniers mois";
        Months = ToMonthItems(figures.Select(f => (f.Month, f.Income, f.Expense, f.Net)).ToList());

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
        BalanceTitle = accountId is null
            ? "Évolution du solde des comptes actifs (fin de mois, aujourd'hui pour le mois en cours)"
            : "Évolution du solde du compte (fin de mois, aujourd'hui pour le mois en cours)";
        Balances = Statistics.BalanceEvolution(_accountList, _operationList, months, today, accountId)
            .Select(p => new BalanceItem(FrenchDate.MonthYearTitle(p.Month.Start), MoneyFormatter.Format(p.Balance), p.Balance.Sign < 0))
            .ToList();
    }

    // Épargne : versements et retraits du mois (présentés à part des revenus et dépenses, §16) et total de l'épargne en fin de mois.
    private void BuildSavings(IReadOnlyList<DatePeriod> months, DateOnly today)
    {
        var ids = SavingsOverview.SavingsAccountIds(_accountList, _typeList);
        HasSavings = _typeList.Any(t => t.IsSavings);
        if (!HasSavings)
        {
            SavingsMonths = [];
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
    }

    private void BuildBudgets(ReportPeriodKind kind, long? accountId)
    {
        HasBudgetComparison = kind == ReportPeriodKind.Month && accountId is null && _budgetList.Count > 0;
        BudgetNote = kind == ReportPeriodKind.Year
            ? "La comparaison budgets/dépenses se fait par mois : choisissez « Mois »."
            : accountId is not null
                ? "Un budget couvre tous les comptes : la comparaison n'est pas affichée quand un compte est choisi."
                : _budgetList.Count == 0 ? "Aucun budget défini (page Budgets)." : "Comparaison aux budgets mensuels du mois.";
        if (!HasBudgetComparison)
            return;

        var totals = BudgetOverview.Build(BudgetPeriodKind.Monthly, _period, _categoryList, _budgetList, _lines).Totals;
        BudgetedText = MoneyFormatter.Format(totals.Budgeted);
        SpentWithBudgetText = MoneyFormatter.Format(totals.SpentWithBudget);
        BudgetRemainingText = (totals.Remaining.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(totals.Remaining);
        SpentWithoutBudgetText = MoneyFormatter.Format(totals.SpentWithoutBudget);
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

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
