using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Recurrences;
using BudgetApp.Core.Reports;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un horizon proposé : 6 mois, 12 mois ou personnalisé (<see cref="Months"/> <c>null</c>).</summary>
public sealed record HorizonChoice(string Label, int? Months);

/// <summary>
/// Un mois de la prévision, tout écrit : revenus et dépenses (avec la part estimée), virements nets (reçus − envoyés), variation du solde et
/// solde de fin de mois ; la barre du solde va de 0 à 100.
/// </summary>
public sealed record ForecastMonthItem(
    string MonthText, string IncomeText, string IncomeDetail, string ExpenseText, string ExpenseDetail, string TransfersText, string TransfersDetail,
    string ChangeText, string BalanceText, double BalanceBar, bool IsNegativeBalance, bool IsNegativeChange)
{
    public bool HasIncomeDetail => IncomeDetail.Length > 0;

    public bool HasExpenseDetail => ExpenseDetail.Length > 0;

    public bool HasTransfersDetail => TransfersDetail.Length > 0;
}

/// <summary>Une série à venir : description, compte(s), prochaine date, nombre d'occurrences et total sur l'horizon.</summary>
public sealed record RecurringItem(string Description, string Detail, string NextText, string TotalText);

/// <summary>Une catégorie de dépense prévue (§13.1, §13.2).</summary>
public sealed record CategoryForecastItem(string Name, string AverageText, string BudgetText, string SavingText, string ForecastText, string BudgetFullText, string SavingFullText);

/// <summary>Un mois passé : réel et estimation a posteriori (décision D14.7).</summary>
public sealed record CheckItem(string MonthText, string RealExpenseText, string EstimatedExpenseText, string RealIncomeText, string EstimatedIncomeText);

/// <summary>
/// Page « Prévisions et cash flow » (§13.5) : solde réel actuel et solde prévisionnel (toujours séparés et libellés), revenus et dépenses prévus,
/// cash flow prévisionnel, mois par mois (connu, estimé, virements, solde de fin de mois), avertissements de solde négatif ou de découvert dépassé,
/// opérations récurrentes à venir (dépenses, revenus, virements à part), prévisions par catégorie avec budget et économie prévue, comparaison réel /
/// prévision. Tous les comptes ou un compte ; horizon 6 mois, 12 mois ou personnalisé. Les calculs viennent de <see cref="ForecastEngine"/> (Core).
/// </summary>
public partial class ForecastsViewModel : ViewModelBase, IRefreshablePage
{
    private readonly AccountRepository _accounts;
    private readonly OperationRepository _operations;
    private readonly CategoryRepository _categories;
    private readonly BudgetRepository _budgets;
    private readonly SeriesRepository _series;
    private readonly TimeProvider _clock;

    private ForecastInput? _input;
    private IReadOnlyDictionary<long, string> _accountNames = new Dictionary<long, string>();
    private bool _ready;

    public ForecastsViewModel(
        AccountRepository accounts, OperationRepository operations, CategoryRepository categories, BudgetRepository budgets, SeriesRepository series, TimeProvider clock)
    {
        _accounts = accounts;
        _operations = operations;
        _categories = categories;
        _budgets = budgets;
        _series = series;
        _clock = clock;
        HorizonChoices = [new("6 mois", 6), new("12 mois", 12), new("Personnalisé", null)];
        SelectedHorizon = HorizonChoices[0];
        Refresh();
    }

    public IReadOnlyList<HorizonChoice> HorizonChoices { get; }

    [ObservableProperty]
    public partial HorizonChoice? SelectedHorizon { get; set; }

    [ObservableProperty]
    public partial string CustomEndText { get; set; } = string.Empty;

    public bool IsCustom => SelectedHorizon?.Months is null;

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    public bool IsSingleAccount => SelectedAccount?.Id is not null;

    [ObservableProperty]
    public partial string HorizonText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RealBalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ForecastBalanceLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ForecastBalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string IncomeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ExpenseText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string CashFlowText { get; set; } = string.Empty;

    /// <summary>Phrase de synthèse en tête de page : solde actuel, solde prévu, variation.</summary>
    [ObservableProperty]
    public partial string SummaryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TransfersText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TransfersDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ChangeText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsChangeNegative { get; set; }

    [ObservableProperty]
    public partial string FullMonthsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCashFlowNegative { get; set; }

    [ObservableProperty]
    public partial string HistoryText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> Alerts { get; set; } = [];

    [ObservableProperty]
    public partial bool HasAlerts { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ForecastMonthItem> Months { get; set; } = [];

    /// <summary>Solde : six mois réels (trait plein) puis la prévision mois par mois (pointillés), raccordés au mois en cours.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> BalanceLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> BalanceSeries { get; set; } = [];

    /// <summary>Revenus et dépenses prévus par mois (connus + estimés).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> FlowLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> FlowSeries { get; set; } = []; 

    [ObservableProperty]
    public partial IReadOnlyList<RecurringItem> RecurringExpenses { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<RecurringItem> RecurringIncomes { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<RecurringItem> RecurringTransfers { get; set; } = [];

    [ObservableProperty]
    public partial bool HasRecurring { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<CategoryForecastItem> Categories { get; set; } = [];

    [ObservableProperty]
    public partial bool HasCategories { get; set; }

    [ObservableProperty]
    public partial string CategoriesTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<CheckItem> Checks { get; set; } = [];

    [ObservableProperty]
    public partial bool HasChecks { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool HasResult { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasMessage { get; set; }

    public void Refresh()
    {
        IReadOnlyList<Account> accounts;
        try
        {
            accounts = _accounts.GetAccounts();
            _input = new ForecastInput(
                accounts,
                _operations.GetOperations(),
                _operations.GetSplits(),
                _series.GetSeries(),
                _series.GetGeneratedOperationIds(),
                _categories.GetCategories(),
                _budgets.GetBudgets(),
                Today(),
                6);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            _input = null;
            HasResult = false;
            ShowMessage("Les prévisions n'ont pas pu être calculées : les données n'ont pas pu être lues. Aucune donnée n'a été modifiée.");
            return;
        }

        _ready = false;
        _accountNames = accounts.ToDictionary(a => a.Id, a => a.Name);
        var accountId = SelectedAccount?.Id;
        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes actifs") }
            .Concat(accounts.Where(a => a.State == AccountState.Active).Select(a => FilterChoiceViewModel.ForId(a.Name, a.Id)))
            .ToList();
        SelectedAccount = AccountChoices.FirstOrDefault(c => c.Id is not null && c.Id == accountId) ?? AccountChoices[0];
        if (CustomEndText.Length == 0)
            CustomEndText = FrenchDate.Format(CalendarPeriods.MonthContaining(Today()).End.AddMonths(3));
        _ready = true;
        Build();
    }

    partial void OnSelectedHorizonChanged(HorizonChoice? value)
    {
        OnPropertyChanged(nameof(IsCustom));
        Build();
    }

    partial void OnCustomEndTextChanged(string value) => Build();

    partial void OnSelectedAccountChanged(FilterChoiceViewModel? value)
    {
        OnPropertyChanged(nameof(IsSingleAccount));
        Build();
    }

    private void Build()
    {
        if (!_ready || _input is null || SelectedHorizon is null)
            return;

        var today = Today();
        int months;
        if (SelectedHorizon.Months is { } fixedMonths)
        {
            months = fixedMonths;
        }
        else
        {
            if (!FrenchDate.TryParse(CustomEndText, out var end) || end <= today)
            {
                HasResult = false;
                ShowMessage("Saisissez une date de fin future au format jj/mm/aaaa : la prévision va jusqu'à la fin de son mois.");
                return;
            }

            months = (end.Year - today.Year) * 12 + end.Month - today.Month;
            if (months > ForecastEngine.MaxHorizonMonths)
            {
                HasResult = false;
                ShowMessage($"L'horizon est limité à {ForecastEngine.MaxHorizonMonths / 12} ans.");
                return;
            }
        }

        ForecastResult result;
        try
        {
            result = ForecastEngine.Compute(_input with { Today = today, HorizonMonths = months, AccountId = SelectedAccount?.Id });
        }
        catch (OverflowException)
        {
            HasResult = false;
            ShowMessage("Un montant prévu dépasse la capacité de calcul de l'application.");
            return;
        }

        HasMessage = false;
        Message = string.Empty;
        HasResult = true;
        IsEmpty = result.IsEmpty;
        HorizonText = $"Du {FrenchDate.Format(result.Horizon.Start)} au {FrenchDate.Format(result.Horizon.End)}";
        RealBalanceText = MoneyFormatter.Format(result.RealBalance);
        ForecastBalanceLabel = $"Solde prévisionnel au {FrenchDate.Format(result.Horizon.End)}";
        ForecastBalanceText = MoneyFormatter.Format(result.ForecastBalance);
        IncomeText = MoneyFormatter.Format(result.TotalIncome);
        ExpenseText = MoneyFormatter.Format(result.TotalExpense);
        var transfersNet = result.TotalTransfersIn - result.TotalTransfersOut;
        var change = result.ForecastBalance - result.RealBalance;
        TransfersText = Signed(transfersNet);
        TransfersDetail = TransfersDetailOf(result.TotalTransfersIn, result.TotalTransfersOut);
        ChangeText = Signed(change);
        IsChangeNegative = change.Sign < 0;
        var scopeName = SelectedAccount?.Id is { } scopeId ? $"du compte « {AccountName(scopeId)} »" : "de vos comptes actifs";
        SummaryText = change.Sign == 0
            ? $"D'ici le {FrenchDate.Format(result.Horizon.End)}, le solde {scopeName} resterait à {MoneyFormatter.Format(result.RealBalance)}."
            : $"D'ici le {FrenchDate.Format(result.Horizon.End)}, le solde {scopeName} passerait de {MoneyFormatter.Format(result.RealBalance)} à {MoneyFormatter.Format(result.ForecastBalance)} ({Signed(change)}).";
        CashFlowText = Signed(result.CashFlow);
        IsCashFlowNegative = result.CashFlow.Sign < 0;
        HistoryText = result.HistoryMonths == 0
            ? "Historique insuffisant : aucun mois complet n'est encore écoulé. Seules les opérations prévues et récurrentes sont comptées (étapes 1 et 2)."
            : $"Vos habitudes sont calculées sur les {result.HistoryMonths} dernier{(result.HistoryMonths > 1 ? "s" : string.Empty)} mois complet{(result.HistoryMonths > 1 ? "s" : string.Empty)} (six au plus), sans compter les opérations récurrentes, déjà prévues à l'étape 2.";

        Alerts = result.Alerts
            .Select(a => (a.OverdraftExceeded
                    ? $"{AccountName(a.AccountId)} : solde prévisionnel sous la limite de découvert le {FrenchDate.Format(a.Date)} ({MoneyFormatter.Format(a.Balance)})."
                    : $"{AccountName(a.AccountId)} : solde prévisionnel négatif le {FrenchDate.Format(a.Date)} ({MoneyFormatter.Format(a.Balance)})."))
            .ToList();
        HasAlerts = Alerts.Count > 0;

        BuildCharts(result, today);
        var maxBalance = result.Months.Select(m => Math.Abs((decimal)m.EndBalance.Cents)).DefaultIfEmpty(0).Max();
        Months = result.Months.Select(m => new ForecastMonthItem(
            m.IsPartial ? FrenchDate.MonthYearTitle(m.Month.Start) + " (reste du mois)" : FrenchDate.MonthYearTitle(m.Month.Start),
            "+" + MoneyFormatter.Format(m.KnownIncome + m.EstimatedIncome),
            m.EstimatedIncome.Sign == 0 ? string.Empty : $"dont estimé {MoneyFormatter.Format(m.EstimatedIncome)}",
            "\u2212" + MoneyFormatter.Format(m.KnownExpense + m.EstimatedExpense),
            m.EstimatedExpense.Sign == 0 ? string.Empty : $"dont estimé {MoneyFormatter.Format(m.EstimatedExpense)}",
            Signed(m.TransfersIn - m.TransfersOut),
            TransfersDetailOf(m.TransfersIn, m.TransfersOut),
            Signed(m.BalanceChange),
            MoneyFormatter.Format(m.EndBalance),
            maxBalance == 0 ? 0 : (double)(Math.Abs((decimal)m.EndBalance.Cents) * 100 / maxBalance),
            m.EndBalance.Sign < 0,
            m.BalanceChange.Sign < 0)).ToList();

        RecurringExpenses = result.RecurringExpenses.Select(ToRecurring).ToList();
        RecurringIncomes = result.RecurringIncomes.Select(ToRecurring).ToList();
        RecurringTransfers = result.RecurringTransfers.Select(ToRecurring).ToList();
        HasRecurring = RecurringExpenses.Count + RecurringIncomes.Count + RecurringTransfers.Count > 0;

        var full = result.Months.Count - 1;
        CategoriesTitle = "Vos dépenses habituelles par catégorie";
        FullMonthsText = $"Sur les {full} prochain{(full > 1 ? "s" : string.Empty)} mois complet{(full > 1 ? "s" : string.Empty)}";
        Categories = result.Categories.Select(c => new CategoryForecastItem(
            c.Category is null ? "Sans catégorie" : c.Category.Name,
            c.MonthlyAverage is { } average ? MoneyFormatter.Format(average) : "—",
            c.MonthlyBudget is { } budget ? MoneyFormatter.Format(budget) : "Aucun budget",
            c.MonthlySaving is { } saving ? Signed(saving) : "—",
            MoneyFormatter.Format(c.ForecastFullMonths),
            c.BudgetFullMonths is { } budgetFull ? MoneyFormatter.Format(budgetFull) : "—",
            c.SavingFullMonths is { } savingFull ? Signed(savingFull) : "—")).ToList();
        HasCategories = Categories.Count > 0 && full > 0;

        Checks = result.Checks.Select(c => new CheckItem(
            FrenchDate.MonthYearTitle(c.Month.Start),
            MoneyFormatter.Format(c.RealExpense),
            c.EstimatedExpense is { } e ? MoneyFormatter.Format(e) : "—",
            MoneyFormatter.Format(c.RealIncome),
            c.EstimatedIncome is { } i ? MoneyFormatter.Format(i) : "—")).ToList();
        HasChecks = Checks.Count > 0;
    }

    private void BuildCharts(ForecastResult result, DateOnly today)
    {
        var input = _input!;
        var currentMonth = CalendarPeriods.MonthContaining(today);
        var pastMonths = new List<DatePeriod>();
        var month = currentMonth;
        for (var i = 0; i < 6; i++)
        {
            month = CalendarPeriods.MonthContaining(month.Start.AddDays(-1));
            pastMonths.Insert(0, month);
        }

        var scope = SelectedAccount?.Id;
        var past = Statistics.BalanceEvolution(input.Accounts, input.Operations, pastMonths, today, scope);
        var future = result.Months.ToList();
        var labels = pastMonths.Select(m => FrenchDate.ShortMonth(m.Start)).ToList();
        labels.Add("auj.");
        labels.AddRange(future.Select(m => FrenchDate.ShortMonth(m.Month.Start)));

        // Six fins de mois réelles, puis « aujourd'hui » (commun aux deux courbes : la prévision part du solde réel actuel), puis les fins de mois prévues.
        var real = new List<double?>();
        var realTexts = new List<string>();
        var forecast = new List<double?>();
        var forecastTexts = new List<string>();
        foreach (var p in pastMonths)
        {
            var point = past.FirstOrDefault(x => x.Month == p);
            real.Add(point is null ? null : point.Balance.Cents / 100.0);
            realTexts.Add(point is null ? "—" : MoneyFormatter.Format(point.Balance));
            forecast.Add(null);
            forecastTexts.Add("—");
        }

        real.Add(result.RealBalance.Cents / 100.0);
        realTexts.Add(MoneyFormatter.Format(result.RealBalance) + " (aujourd'hui)");
        forecast.Add(result.RealBalance.Cents / 100.0);
        forecastTexts.Add(MoneyFormatter.Format(result.RealBalance) + " (aujourd'hui)");

        foreach (var m in future)
        {
            real.Add(null);
            realTexts.Add("—");
            forecast.Add(m.EndBalance.Cents / 100.0);
            forecastTexts.Add(MoneyFormatter.Format(m.EndBalance) + " fin de mois");
        }

        BalanceLabels = labels;
        BalanceSeries =
        [
            new ChartSeries("Solde réel", "AccentBrush", real, realTexts, Area: true),
            new ChartSeries("Solde prévu", "Accent2Brush", forecast, forecastTexts, Dashed: true),
        ];

        FlowLabels = future.Select(m => FrenchDate.ShortMonth(m.Month.Start)).ToList();
        FlowSeries =
        [
            new ChartSeries("Revenus", "IncomeBrush", future.Select(m => (double?)(m.KnownIncome.Cents + m.EstimatedIncome.Cents) / 100).ToList(),
                future.Select(m => $"{MoneyFormatter.Format(m.KnownIncome + m.EstimatedIncome)} (dont estimé {MoneyFormatter.Format(m.EstimatedIncome)})").ToList(), Dashed: true),
            new ChartSeries("Dépenses", "ExpenseBrush", future.Select(m => (double?)(m.KnownExpense.Cents + m.EstimatedExpense.Cents) / 100).ToList(),
                future.Select(m => $"{MoneyFormatter.Format(m.KnownExpense + m.EstimatedExpense)} (dont estimé {MoneyFormatter.Format(m.EstimatedExpense)})").ToList(), Dashed: true),
        ];
        // Un compte alimenté par virements (porte-monnaie, livret) : les virements nets sont montrés à côté des revenus et des dépenses.
        if (future.Any(m => m.TransfersIn.Sign != 0 || m.TransfersOut.Sign != 0))
        {
            FlowSeries =
            [
                .. FlowSeries,
                new ChartSeries("Virements (reçus − envoyés)", "Accent2Brush", future.Select(m => (double?)(m.TransfersIn.Cents - m.TransfersOut.Cents) / 100).ToList(),
                    future.Select(m => $"{Signed(m.TransfersIn - m.TransfersOut)} (reçus {MoneyFormatter.Format(m.TransfersIn)}, envoyés {MoneyFormatter.Format(m.TransfersOut)})").ToList(), Dashed: true),
            ];
        }
    }

    private RecurringItem ToRecurring(RecurringForecast r)
    {
        var accounts = r.Series.DestinationAccountId is { } destination
            ? $"{AccountName(r.Series.AccountId)} → {AccountName(destination)}"
            : AccountName(r.Series.AccountId);
        return new RecurringItem(
            r.Series.Description,
            accounts,
            $"Prochaine : {FrenchDate.Format(r.NextDate)} · {r.Count} fois",
            MoneyFormatter.Format(r.Total));
    }

    private string AccountName(long id) => _accountNames.TryGetValue(id, out var name) ? name : "Compte inconnu";

    // « reçus 120,00 € », « envoyés 150,00 € » ou les deux ; rien quand aucun virement ne concerne le périmètre.
    private static string TransfersDetailOf(Money received, Money sent) =>
        string.Join(" · ", new[] { received.Sign == 0 ? null : "reçus " + MoneyFormatter.Format(received), sent.Sign == 0 ? null : "envoyés " + MoneyFormatter.Format(sent) }
            .Where(part => part is not null));

    private static string Signed(Money amount) => (amount.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(amount);

    private void ShowMessage(string message)
    {
        Message = message;
        HasMessage = true;
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
