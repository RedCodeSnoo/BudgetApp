using System;
using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une catégorie du classement des économies sur douze mois ; un clic la choisit comme filtre de la page.</summary>
public sealed partial class CategorySavingsItem
{
    private readonly Action<CategorySavingsItem> _select;

    public CategorySavingsItem(long categoryId, string name, string colorKey, string iconKind, CategorySavings savings, bool isSelected, Action<CategorySavingsItem> select)
    {
        CategoryId = categoryId;
        Name = name;
        ColorKey = colorKey;
        IconKind = iconKind;
        IsSelected = isSelected;
        _select = select;
        IsOver = savings.Saved.Sign < 0;
        SavedText = (savings.Saved.Sign > 0 ? "+" : savings.Saved.Sign < 0 ? "−" : string.Empty) + MoneyFormatter.Format(savings.Saved.Sign < 0 ? -savings.Saved : savings.Saved);
        SavedCaption = IsOver ? "dépassé" : "économisé";
        DetailText = $"{MoneyFormatter.Format(savings.Spent)} dépensés sur {MoneyFormatter.Format(savings.Budget)} de budget";
        RespectedText = $"{savings.MonthsRespected} mois sur {savings.MonthsWithBudget} dans le budget";
        var status = BudgetRules.Evaluate(savings.Budget, savings.Spent);
        Progress = status.PercentTenths is { } tenths ? Math.Clamp(tenths / 10.0, 0, 100) : (IsOver ? 100 : 0);
        IsWarn = !IsOver && status.PercentTenths is >= 900;
        IsOk = !IsOver && !IsWarn;
    }

    public long CategoryId { get; }

    public string Name { get; }

    public string ColorKey { get; }

    public string IconKind { get; }

    public bool IsSelected { get; }

    public bool IsOver { get; }

    public bool IsWarn { get; }

    public bool IsOk { get; }

    public string SavedText { get; }

    public string SavedCaption { get; }

    public string DetailText { get; }

    public string RespectedText { get; }

    public double Progress { get; }

    [RelayCommand]
    private void Select() => _select(this);
}

/// <summary>
/// Historique des économies (demande de l'utilisateur du 2026-11-29) : sur les douze mois qui finissent par la période affichée, combien a été
/// économisé (budget − dépenses des catégories budgétées) chaque mois, le cumul, et le classement des catégories. Les calculs viennent de
/// <see cref="BudgetSavings"/> (Core).
/// </summary>
public partial class BudgetSavingsViewModel
{
    public const int HistoryMonths = 12;

    [ObservableProperty]
    public partial bool HasHistory { get; set; }

    [ObservableProperty]
    public partial string HistoryNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MonthSavedLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MonthSavedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsMonthSavedNegative { get; set; }

    [ObservableProperty]
    public partial string TotalSavedLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalSavedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsTotalSavedNegative { get; set; }

    [ObservableProperty]
    public partial string RespectedMonthsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AverageSavedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HistorySummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<string> SavingsLabels { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> SavingsSeries { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSeries> SavingsOverlays { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<string> SavingsTotals { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CategorySavingsItem> CategorySavings { get; set; } = [];

    [ObservableProperty]
    public partial string EvolutionTitle { get; set; } = "Évolution des dépenses par catégorie";

    private void BuildHistory(DatePeriod period, long? categoryId, long? accountId)
    {
        var categories = _categoryList.ToDictionary(c => c.Id);
        EvolutionTitle = categoryId is { } selected
            ? $"Évolution des dépenses : {CategoryLooks.Name(selected, categories)}"
            : "Évolution des dépenses par catégorie";

        if (accountId is not null)
        {
            HasHistory = false;
            HistoryNote = "Les économies se calculent par rapport aux budgets, qui couvrent tous les comptes : choisissez « Tous les comptes » pour les voir.";
            CategorySavings = [];
            return;
        }

        var today = Today();
        var last = period.End < today ? period.End : today;
        var months = BudgetSavings.MonthsEndingWith(last, HistoryMonths);
        var history = BudgetSavings.ByMonth(_budgetList, _lines, months, categoryId);
        var withBudget = history.Where(m => m.HasBudget).ToList();
        if (withBudget.Count == 0)
        {
            HasHistory = false;
            HistoryNote = categoryId is null
                ? "Aucun budget sur ces douze mois : définissez des budgets (page Budgets) pour suivre vos économies."
                : "Cette catégorie n'a pas de budget sur ces douze mois : ses économies ne peuvent pas être calculées.";
            CategorySavings = [];
            return;
        }

        HasHistory = true;
        HistoryNote = string.Empty;
        var current = history[^1];
        var monthName = FrenchDate.MonthYear(current.Month.Start);
        var partial = current.Month.End > today ? " (mois en cours)" : string.Empty;
        MonthSavedLabel = current.Saved.Sign < 0 ? $"Dépassé en {monthName}{partial}" : $"Économisé en {monthName}{partial}";
        MonthSavedText = Signed(current.Saved);
        IsMonthSavedNegative = current.Saved.Sign < 0;
        TotalSavedLabel = history[^1].Cumulative.Sign < 0 ? $"Dépassé sur {HistoryMonths} mois" : $"Économisé sur {HistoryMonths} mois";
        TotalSavedText = Signed(history[^1].Cumulative);
        IsTotalSavedNegative = history[^1].Cumulative.Sign < 0;
        var respected = withBudget.Count(m => m.IsRespected);
        RespectedMonthsText = $"{respected} sur {withBudget.Count}";
        var average = Money.FromCents((long)RoundedDivision.Divide(withBudget.Aggregate((Int128)0, (sum, m) => sum + m.Saved.Cents), withBudget.Count));
        AverageSavedText = Signed(average);
        var first = FrenchDate.MonthYear(months[0].Start);
        HistorySummary = history[^1].Cumulative.Sign >= 0
            ? $"Depuis {first}, vous avez dépensé {MoneyFormatter.Format(history[^1].Cumulative)} de moins que vos budgets, soit {MoneyFormatter.Format(average)} par mois en moyenne."
            : $"Depuis {first}, vous avez dépensé {MoneyFormatter.Format(-history[^1].Cumulative)} de plus que vos budgets.";

        // Barres vertes au-dessus de zéro (économie), rouges en dessous (dépassement), courbe du cumul.
        SavingsLabels = history.Select(m => FrenchDate.ShortMonth(m.Month.Start)).ToList();
        SavingsSeries =
        [
            new ChartSeries("Économisé", "IncomeBrush", history.Select(m => m.HasBudget && m.Saved.Sign > 0 ? (double?)m.Saved.Cents / 100 : 0).ToList(),
                history.Select(m => Signed(m.Saved)).ToList()),
            new ChartSeries("Dépassé", "ExpenseBrush", history.Select(m => m.HasBudget && m.Saved.Sign < 0 ? (double?)m.Saved.Cents / 100 : 0).ToList(),
                history.Select(m => Signed(m.Saved)).ToList()),
        ];
        SavingsOverlays =
        [
            new ChartSeries("Cumul des économies", "AccentBrush", history.Select(m => (double?)m.Cumulative.Cents / 100).ToList(),
                history.Select(m => Signed(m.Cumulative)).ToList()),
        ];
        SavingsTotals = history
            .Select(m => m.HasBudget ? $"{MoneyFormatter.Format(m.Spent)} dépensés sur {MoneyFormatter.Format(m.Budget)}" : "aucun budget ce mois-là")
            .ToList();

        CategorySavings = BudgetSavings.ByCategory(_budgetList, _lines, months)
            .Where(c => categories.ContainsKey(c.CategoryId))
            .Select(c =>
            {
                var look = CategoryLooks.For(c.CategoryId, categories);
                return new CategorySavingsItem(c.CategoryId, CategoryLooks.Name(c.CategoryId, categories), look.ColorKey, look.IconKind, c, c.CategoryId == categoryId, SelectCategory);
            })
            .ToList();
    }

    private void SelectCategory(CategorySavingsItem item)
    {
        // Un second clic sur la catégorie déjà choisie revient à toutes les catégories.
        SelectedCategory = item.IsSelected
            ? CategoryChoices.FirstOrDefault()
            : CategoryChoices.FirstOrDefault(c => c.Id == item.CategoryId) ?? SelectedCategory;
    }
}
