using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un choix de période de la page « Économies budgétaires » ou « Statistiques ».</summary>
public sealed record PeriodKindChoice(string Label, ReportPeriodKind Kind);

/// <summary>Une ligne du suivi : dépenses, moyenne, budget et différence écrits ; l'état est toujours écrit (jamais la couleur seule, §12.3).</summary>
public sealed record SpendingRowItem(
    string Name, string SpentText, string AverageText, string BudgetText, string DifferenceText, string StateText, bool IsExceeded, bool HasBudget,
    string ColorKey = "gray", string IconKind = "tag")
{
    public bool IsRespected => HasBudget && !IsExceeded;
}

/// <summary>Une barre d'évolution : période, montant écrit et longueur de la barre (0 à 100).</summary>
public sealed record EvolutionItem(string PeriodText, string AmountText, double Bar);

/// <summary>
/// Page « Économies budgétaires » (§12) : dépenses réelles par catégorie (sous-opérations comprises), moyenne historique, budget et différence pour la
/// semaine ou le mois, catégories sans budget suivies sans « économie », filtres de catégorie, de compte et de période (semaine, mois, année,
/// période personnalisée), et évolution sur six périodes. Les calculs viennent de <see cref="SpendingReport"/> (Core). Cette page ne parle ni de
/// l'épargne réelle ni des enveloppes (§12).
/// </summary>
public partial class BudgetSavingsViewModel : ViewModelBase, IRefreshablePage
{
    private const int EvolutionPeriods = 6;
    private const int EvolutionGroups = 5;

    private readonly OperationRepository _operations;
    private readonly AccountRepository _accounts;
    private readonly CategoryRepository _categories;
    private readonly BudgetRepository _budgets;
    private readonly TimeProvider _clock;

    private IReadOnlyList<Category> _categoryList = [];
    private IReadOnlyList<Budget> _budgetList = [];
    private IReadOnlyList<SpendingLine> _lines = [];
    private DatePeriod _period;
    private bool _ready;

    public BudgetSavingsViewModel(OperationRepository operations, AccountRepository accounts, CategoryRepository categories, BudgetRepository budgets, TimeProvider clock)
    {
        _operations = operations;
        _accounts = accounts;
        _categories = categories;
        _budgets = budgets;
        _clock = clock;
        KindChoices =
        [
            new("Mois", ReportPeriodKind.Month),
            new("Semaine", ReportPeriodKind.Week),
            new("Année", ReportPeriodKind.Year),
            new("Période personnalisée", ReportPeriodKind.Custom),
        ];
        SelectedKind = KindChoices[0];
        _period = ReportPeriods.Containing(ReportPeriodKind.Month, Today());
        Refresh();
    }

    public IReadOnlyList<PeriodKindChoice> KindChoices { get; }

    [ObservableProperty]
    public partial PeriodKindChoice? SelectedKind { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> CategoryChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedCategory { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial string FromText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ToText { get; set; } = string.Empty;

    public bool IsCustom => SelectedKind?.Kind == ReportPeriodKind.Custom;

    public bool IsNavigable => !IsCustom;

    [ObservableProperty]
    public partial string PeriodText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<SpendingRowItem> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string TotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string DifferenceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasDifference { get; set; }

    [ObservableProperty]
    public partial string ComparisonNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<EvolutionItem> Evolution { get; set; } = [];

    [ObservableProperty]
    public partial bool HasEvolution { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<string> EvolutionLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> EvolutionSeries { get; set; } = [];

    /// <summary>Courbes par-dessus les barres empilées : budget disponible total et moyenne des périodes affichées.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> EvolutionOverlays { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> EvolutionTotals { get; set; } = [];

    [ObservableProperty]
    public partial string EvolutionSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasMessage { get; set; }

    public void Refresh()
    {
        IReadOnlyList<Account> accounts;
        try
        {
            _categoryList = _categories.GetCategories();
            _budgetList = _budgets.GetBudgets();
            accounts = _accounts.GetAccounts();
            _lines = SpendingLines.From(_operations.GetOperations(), Today(), _operations.GetSplits());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            Rows = [];
            ShowMessage("Les dépenses n'ont pas pu être lues. Aucune donnée n'a été modifiée.");
            return;
        }

        _ready = false;
        var categoryId = SelectedCategory?.Id;
        var accountId = SelectedAccount?.Id;
        CategoryChoices = new[] { FilterChoiceViewModel.All("Toutes les catégories") }
            .Concat(_categoryList.Where(c => c.Kind == CategoryKind.Expense).OrderBy(c => c, CategoryOrdering.Instance)
                .Select(c => FilterChoiceViewModel.ForId(c.State == CategoryState.Inactive ? c.Name + " (inactive)" : c.Name, c.Id)))
            .ToList();
        SelectedCategory = CategoryChoices.FirstOrDefault(c => c.Id is not null && c.Id == categoryId) ?? CategoryChoices[0];
        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes") }
            .Concat(accounts.Select(a => FilterChoiceViewModel.ForId(a.State == AccountState.Archived ? a.Name + " (archivé)" : a.Name, a.Id)))
            .ToList();
        SelectedAccount = AccountChoices.FirstOrDefault(c => c.Id is not null && c.Id == accountId) ?? AccountChoices[0];
        _ready = true;
        Build();
    }

    partial void OnSelectedKindChanged(PeriodKindChoice? value)
    {
        OnPropertyChanged(nameof(IsCustom));
        OnPropertyChanged(nameof(IsNavigable));
        if (value is { Kind: not ReportPeriodKind.Custom } choice)
            _period = ReportPeriods.Containing(choice.Kind, Today());
        else if (value is not null)
        {
            if (FromText.Length == 0 && ToText.Length == 0)
            {
                FromText = FrenchDate.Format(_period.Start);
                ToText = FrenchDate.Format(_period.End);
            }
        }

        Build();
    }

    partial void OnSelectedCategoryChanged(FilterChoiceViewModel? value) => Build();

    partial void OnSelectedAccountChanged(FilterChoiceViewModel? value) => Build();

    partial void OnFromTextChanged(string value) => Build();

    partial void OnToTextChanged(string value) => Build();

    [RelayCommand]
    private void PreviousPeriod()
    {
        if (IsCustom || ReportPeriods.Previous(SelectedKind!.Kind, _period) is not { } previous)
            return;
        _period = previous;
        Build();
    }

    [RelayCommand]
    private void NextPeriod()
    {
        if (IsCustom || ReportPeriods.Next(SelectedKind!.Kind, _period) is not { } next)
            return;
        _period = next;
        Build();
    }

    [RelayCommand]
    private void CurrentPeriod()
    {
        if (IsCustom)
            return;
        _period = ReportPeriods.Containing(SelectedKind!.Kind, Today());
        Build();
    }

    private void Build()
    {
        if (!_ready || SelectedKind is null)
            return;

        var kind = SelectedKind.Kind;
        var period = _period;
        if (kind == ReportPeriodKind.Custom)
        {
            if (!FrenchDate.TryParse(FromText, out var from) || !FrenchDate.TryParse(ToText, out var to))
            {
                Rows = [];
                Evolution = [];
                HasEvolution = false;
                HasDifference = false;
                TotalText = string.Empty;
                PeriodText = "Période personnalisée";
                ShowMessage("Saisissez les deux dates de la période au format jj/mm/aaaa.");
                return;
            }

            if (to < from)
            {
                Rows = [];
                ShowMessage("La date de fin précède la date de début.");
                return;
            }

            period = new DatePeriod(from, to);
        }

        HasMessage = false;
        Message = string.Empty;
        PeriodText = kind switch
        {
            ReportPeriodKind.Week => "Semaine " + FrenchDate.Range(period.Start, period.End),
            ReportPeriodKind.Month => FrenchDate.MonthYearTitle(period.Start),
            ReportPeriodKind.Year => "Année " + period.Start.Year,
            _ => "Du " + FrenchDate.Format(period.Start) + " au " + FrenchDate.Format(period.End),
        };

        var categoryId = SelectedCategory?.Id;
        var accountId = SelectedAccount?.Id;
        SpendingReportResult report;
        IReadOnlyList<(DatePeriod Period, Money Spent)> evolution;
        CategoryEvolution byCategory;
        try
        {
            report = SpendingReport.Build(kind, period, _categoryList, _budgetList, _lines, categoryId, accountId, Today());
            evolution = SpendingReport.Evolution(kind, period, _lines, EvolutionPeriods, categoryId, accountId);
            byCategory = SpendingReport.EvolutionByCategory(kind, period, _budgetList, _lines, EvolutionPeriods, EvolutionGroups, categoryId, accountId, Today());
        }
        catch (OverflowException)
        {
            Rows = [];
            ShowMessage("Un total dépasse la capacité de calcul de l'application.");
            return;
        }

        // Période personnalisée : la moyenne porte sur les périodes de même durée qui la précèdent.
        var unit = kind == ReportPeriodKind.Custom ? $"{period.DayCount} j" : string.Empty;
        Rows = report.Lines.Select(line => ToRow(line, unit)).ToList();
        TotalText = MoneyFormatter.Format(report.TotalSpent);
        HasDifference = report.BudgetDifference is not null;
        DifferenceText = report.BudgetDifference is { } difference ? Signed(difference) : string.Empty;
        // Même règle de budget que les sections du haut : jusqu'à aujourd'hui pour une période en cours, au prorata des jours, sans report.
        var budgetRule = kind == ReportPeriodKind.Week
            ? "Budget : les budgets hebdomadaires (à défaut, mensuels au prorata des jours)"
            : "Budget : les budgets mensuels des mois couverts (à défaut, hebdomadaires), au prorata des jours pour un mois incomplet";
        var cutNote = period.End > Today() && period.Start <= Today()
            ? ", jusqu'à aujourd'hui puisque la période n'est pas terminée"
            : string.Empty;
        ComparisonNote = accountId is not null
            ? "Un budget couvre tous les comptes : la comparaison au budget n'est pas affichée quand un compte est choisi."
            : $"{budgetRule}{cutNote} ; les reports de budget ne sont pas comptés sur cette page. "
              + (kind != ReportPeriodKind.Custom
                  ? string.Empty
                  : report.Lines.Any(l => l.AveragePeriods > 0)
                      ? $"Moyenne : les périodes de {period.DayCount} jours juste avant celle-ci, entièrement couvertes par votre historique."
                      : $"Pas de moyenne : votre historique ne contient pas encore une période complète de {period.DayCount} jours avant le {FrenchDate.Format(period.Start)}.");

        var max = evolution.Select(e => e.Spent.Cents).DefaultIfEmpty(0).Max();
        Evolution = evolution
            .Select(e => new EvolutionItem(ShortPeriod(kind, e.Period), MoneyFormatter.Format(e.Spent), max == 0 ? 0 : (double)((decimal)e.Spent.Cents * 100 / max)))
            .ToList();
        HasEvolution = Evolution.Count > 0;
        BuildEvolutionChart(kind, byCategory);
        BuildHistory(kind, period, categoryId, accountId);
    }

    // Barres empilées par catégorie (couleur et nom de chaque catégorie), courbe du budget disponible, moyenne en pointillés.
    private void BuildEvolutionChart(ReportPeriodKind kind, CategoryEvolution evolution)
    {
        var categories = _categoryList.ToDictionary(c => c.Id);
        EvolutionLabels = evolution.Periods.Select(p => ShortPeriod(kind, p)).ToList();
        EvolutionSeries = evolution.Groups
            .Select((g, rank) => new ChartSeries(
                g.IsOthers ? $"Autres ({g.OthersCount} catégories)" : CategoryLooks.Name(g.CategoryId, categories),
                g.IsOthers ? "gray" : CategoryLooks.ChartColor(g.CategoryId, categories, rank),
                g.Amounts.Select(a => (double?)a.Cents / 100).ToList(),
                g.Amounts.Select(MoneyFormatter.Format).ToList()))
            .ToList();
        EvolutionTotals = evolution.Totals.Select(MoneyFormatter.Format).ToList();

        var overlays = new List<ChartSeries>();
        if (evolution.Budgets.Any(b => b is not null))
        {
            overlays.Add(new ChartSeries("Budget disponible", "AccentBrush",
                evolution.Budgets.Select(b => b is { } v ? (double?)v.Cents / 100 : null).ToList(),
                evolution.Budgets.Select(b => b is { } v ? MoneyFormatter.Format(v) : "aucun budget").ToList()));
        }

        if (evolution.Periods.Count > 1)
        {
            overlays.Add(new ChartSeries($"Moyenne ({MoneyFormatter.Format(evolution.Average)})", "WarningBrush",
                evolution.Periods.Select(_ => (double?)evolution.Average.Cents / 100).ToList(),
                evolution.Periods.Select(_ => MoneyFormatter.Format(evolution.Average)).ToList(), Dashed: true));
        }

        EvolutionOverlays = overlays;
        if (evolution.Totals.Count == 0)
        {
            EvolutionSummary = string.Empty;
            return;
        }

        var last = evolution.Totals[^1];
        var gap = last - evolution.Average;
        EvolutionSummary = gap.Sign == 0
            ? $"Période affichée : {MoneyFormatter.Format(last)}, exactement la moyenne des {evolution.Periods.Count} périodes."
            : $"Période affichée : {MoneyFormatter.Format(last)}, soit {MoneyFormatter.Format(gap.Sign > 0 ? gap : -gap)} {(gap.Sign > 0 ? "de plus" : "de moins")} que la moyenne des {evolution.Periods.Count} périodes ({MoneyFormatter.Format(evolution.Average)}).";
    }

    private static SpendingRowItem ToRow(CategorySpendingLine line, string unit)
    {
        var look = CategoryLooks.For(line.Category);
        return Row(line, unit) with { ColorKey = look.ColorKey, IconKind = look.IconKind };
    }

    private static SpendingRowItem Row(CategorySpendingLine line, string unit)
    {
        var name = line.Category is null ? "Sans catégorie" : line.Category.State == CategoryState.Inactive ? line.Category.Name + " (inactive)" : line.Category.Name;
        var average = line.Average is { } value ? $"{MoneyFormatter.Format(value)} {(unit.Length == 0 ? $"(sur {line.AveragePeriods} période{(line.AveragePeriods > 1 ? "s" : string.Empty)})" : line.AveragePeriods == 1 ? $"(1 période de {unit})" : $"({line.AveragePeriods} périodes de {unit})")}" : "—";
        if (line.Comparison is { } comparison)
        {
            var exceeded = comparison.State == BudgetState.Exceeded;
            return new SpendingRowItem(name, MoneyFormatter.Format(line.Spent), average, MoneyFormatter.Format(comparison.Budget),
                Signed(comparison.Remaining), exceeded ? "Dépassé" : "Respecté", exceeded, true);
        }

        return new SpendingRowItem(name, MoneyFormatter.Format(line.Spent), average, "Aucun budget", "—", "Sans budget", false, false);
    }

    private static string Signed(Money amount) => (amount.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(amount);

    private static string ShortPeriod(ReportPeriodKind kind, DatePeriod period) => kind switch
    {
        ReportPeriodKind.Week or ReportPeriodKind.Custom => FrenchDate.Format(period.Start)[..5],
        ReportPeriodKind.Year => period.Start.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => FrenchDate.ShortMonth(period.Start),
    };

    private void ShowMessage(string message)
    {
        ClearHistory("Choisissez une période valide pour voir vos économies.");
        Message = message;
        HasMessage = true;
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
