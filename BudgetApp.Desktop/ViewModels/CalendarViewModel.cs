using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Core.Reports;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Recurrences;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une case du calendrier : jour, dépenses, revenus, virements et solde de fin de journée, tout écrit.</summary>
public sealed partial class CalendarCellItem
{
    private readonly Action<CalendarCellItem> _open;

    public CalendarCellItem(DaySummary day, bool inMonth, bool isToday, bool singleAccount, Action<CalendarCellItem> open)
    {
        Day = day;
        _open = open;
        DayText = day.Date.Day.ToString(System.Globalization.CultureInfo.InvariantCulture);
        InMonth = inMonth;
        IsToday = isToday;
        IsFuture = day.IsFuture;
        IncomeText = day.Income.Sign == 0 ? string.Empty : "+" + MoneyFormatter.Format(day.Income);
        ExpenseText = day.Expenses.Sign == 0 ? string.Empty : "−" + MoneyFormatter.Format(day.Expenses);
        TransferText = CalendarViewModel.TransferText(day, singleAccount);
        BalanceText = MoneyFormatter.Format(day.Balance);
        IsNegativeBalance = day.Balance.Sign < 0;
        OperationCount = day.Operations.Count;
    }

    public DaySummary Day { get; }

    public string DayText { get; }

    public bool InMonth { get; }

    public bool IsToday { get; }

    public bool IsFuture { get; }

    public double Opacity => InMonth ? 1 : 0.38;

    public string IncomeText { get; }

    public string ExpenseText { get; }

    public string TransferText { get; }

    public bool HasIncome => IncomeText.Length > 0;

    public bool HasExpense => ExpenseText.Length > 0;

    public bool HasTransfer => TransferText.Length > 0;

    public string BalanceText { get; }

    public bool IsNegativeBalance { get; }

    public int OperationCount { get; }

    public string ToolTipText => OperationCount == 0
        ? "Aucune opération ce jour-là"
        : $"{OperationCount} opération{(OperationCount > 1 ? "s" : string.Empty)} : cliquez pour le détail";

    [RelayCommand]
    private void Open() => _open(this);
}

/// <summary>
/// Page « Calendrier » (demande de l'utilisateur du 2026-11-29) : pour un compte ou tous les comptes actifs, chaque jour du mois avec ses dépenses,
/// ses revenus, ses virements et le solde en fin de journée (réel jusqu'à aujourd'hui, prévu ensuite). Un clic sur un jour ouvre le détail des
/// opérations par-dessus l'application. Les calculs viennent de <see cref="DailyCalendar"/> (Core).
/// </summary>
public partial class CalendarViewModel : ViewModelBase, IRefreshablePage
{
    public static readonly IReadOnlyList<string> WeekDayNames = ["Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi", "Dimanche"];

    private readonly AccountRepository _accounts;
    private readonly OperationRepository _operations;
    private readonly SeriesRepository _series;
    private readonly CategoryRepository _categories;
    private readonly TimeProvider _clock;
    private IReadOnlyList<Account> _accountList = [];
    private IReadOnlyList<Operation> _operationList = [];
    private IReadOnlyList<Series> _seriesList = [];
    private IReadOnlyDictionary<long, Category> _categoryById = new Dictionary<long, Category>();
    private DatePeriod _month;
    private bool _ready;

    public CalendarViewModel(AccountRepository accounts, OperationRepository operations, SeriesRepository series, CategoryRepository categories, TimeProvider clock)
    {
        _accounts = accounts;
        _operations = operations;
        _series = series;
        _categories = categories;
        _clock = clock;
        _month = CalendarPeriods.MonthContaining(Today());
        Refresh();
    }

    /// <summary>Ouvre une fenêtre par-dessus l'application (donnée par la composition) ; sans elle, le détail n'est pas proposé.</summary>
    public Action<ViewModelBase>? ShowOverlay { get; set; }

    public Action? CloseOverlay { get; set; }

    public IReadOnlyList<string> WeekDays => WeekDayNames;

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial string MonthText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCurrentMonth { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<CalendarCellItem> Days { get; set; } = [];

    [ObservableProperty]
    public partial string MonthIncomeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MonthExpenseText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MonthTransfersText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EndBalanceLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EndBalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    public void Refresh()
    {
        try
        {
            _accountList = _accounts.GetAccounts();
            _operationList = _operations.GetOperations();
            _seriesList = _series.GetSeries();
            _categoryById = _categories.GetCategories().ToDictionary(c => c.Id);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            LoadError = "Le calendrier n'a pas pu être lu. Aucune donnée n'a été modifiée.";
            HasLoadError = true;
            return;
        }

        var selected = SelectedAccount?.Id;
        _ready = false;
        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes") }
            .Concat(_accountList.Where(a => a.State == AccountState.Active)
                .OrderBy(a => a.Name, Comparer<string>.Create(NameRules.CompareForSort))
                .Select(a => FilterChoiceViewModel.ForId(a.Name, a.Id)))
            .ToList();
        SelectedAccount = AccountChoices.FirstOrDefault(c => c.Id == selected) ?? AccountChoices[0];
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

    private void Build()
    {
        if (!_ready)
            return;
        var today = Today();
        var accountId = SelectedAccount?.Id;
        MonthText = FrenchDate.MonthYearTitle(_month.Start);
        IsCurrentMonth = _month.Contains(today);
        var grid = new DatePeriod(CalendarPeriods.WeekContaining(_month.Start).Start, CalendarPeriods.WeekContaining(_month.End).End);
        IReadOnlyList<DaySummary> days;
        try
        {
            days = DailyCalendar.Build(grid, _accountList, _operationList, _seriesList, today, accountId);
        }
        catch (OverflowException)
        {
            LoadError = "Un montant dépasse la capacité de calcul de l'application.";
            HasLoadError = true;
            return;
        }

        LoadError = string.Empty;
        HasLoadError = false;
        Days = days.Select(d => new CalendarCellItem(d, _month.Contains(d.Date), d.Date == today, accountId is not null, Open)).ToList();

        var inMonth = days.Where(d => _month.Contains(d.Date)).ToList();
        var totals = DailyCalendar.Totals(inMonth);
        MonthIncomeText = "+" + MoneyFormatter.Format(totals.Income);
        MonthExpenseText = "−" + MoneyFormatter.Format(totals.Expenses);
        MonthTransfersText = accountId is null
            ? "entre vos comptes : sans effet sur le total"
            : $"reçus {MoneyFormatter.Format(totals.TransfersIn)} · envoyés {MoneyFormatter.Format(totals.TransfersOut)}";
        var last = inMonth[^1];
        EndBalanceLabel = last.IsFuture ? $"Solde prévu le {FrenchDate.Format(last.Date)}" : $"Solde le {FrenchDate.Format(last.Date)}";
        EndBalanceText = MoneyFormatter.Format(last.Balance);
    }

    private void Open(CalendarCellItem cell)
    {
        if (ShowOverlay is null)
            return;
        var names = _accountList.ToDictionary(a => a.Id, a => a.Name);
        ShowOverlay(new DayDetailViewModel(cell.Day, SelectedAccount?.Id, SelectedAccount?.Label ?? "Tous les comptes", names, _categoryById, () => CloseOverlay?.Invoke()));
    }

    /// <summary>Virements d'une journée : reçus et envoyés pour un compte ; pour tous les comptes, ceux entre vos comptes (sans effet sur le total).</summary>
    public static string TransferText(DaySummary day, bool singleAccount)
    {
        var parts = new List<string>();
        if (day.TransfersIn.Sign != 0)
            parts.Add("+" + MoneyFormatter.Format(day.TransfersIn));
        if (day.TransfersOut.Sign != 0)
            parts.Add("−" + MoneyFormatter.Format(day.TransfersOut));
        if (!singleAccount && day.InternalTransfers.Sign != 0)
            parts.Add(MoneyFormatter.Format(day.InternalTransfers));
        return parts.Count == 0 ? string.Empty : string.Join(" / ", parts);
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
