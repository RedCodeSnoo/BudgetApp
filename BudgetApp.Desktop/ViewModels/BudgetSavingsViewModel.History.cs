using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using BudgetApp.Desktop.Controls.Charts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une catégorie du classement des économies sur la période ; un clic la choisit comme filtre de la page.</summary>
public sealed partial class CategorySavingsItem
{
    private readonly Action<CategorySavingsItem> _select;

    public CategorySavingsItem(
        long categoryId, string name, string colorKey, string iconKind, CategorySavings savings, bool isSelected, string unitSingular, string unitPlural,
        Action<CategorySavingsItem> select, string carryNote = "")
    {
        CarryNote = carryNote;
        CategoryId = categoryId;
        Name = name;
        ColorKey = colorKey;
        IconKind = iconKind;
        IsSelected = isSelected;
        _select = select;
        IsOver = savings.Saved.Sign < 0;
        SavedText = BudgetSavingsViewModel.SignedAmount(savings.Saved);
        SavedCaption = IsOver ? "dépassé" : "économisé";
        DetailText = $"{MoneyFormatter.Format(savings.Spent)} dépensés sur {MoneyFormatter.Format(savings.Budget)} de budget";
        // « dans le budget 7 mois sur 11, dépassé 4 » : chaque mois (ou semaine, ou jour) où la catégorie avait un budget compte une fois.
        var over = savings.MonthsWithBudget - savings.MonthsRespected;
        RespectedText = $"dans le budget {savings.MonthsRespected} {(savings.MonthsRespected > 1 ? unitPlural : unitSingular)} sur {savings.MonthsWithBudget}"
            + (over > 0 ? $", dépassé {over}" : string.Empty);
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

    /// <summary>
    /// Rappel du report de budget (correction du 2026-11-29) : la page Budgets compte le report des périodes précédentes, cette page non. Sans
    /// ce rappel, la même catégorie pouvait être « économisée » ici et « dépassée » là-bas sans explication.
    /// </summary>
    public string CarryNote { get; }

    public bool HasCarryNote => CarryNote.Length > 0;

    public double Progress { get; }

    [RelayCommand]
    private void Select() => _select(this);
}

/// <summary>
/// Économies sur la période choisie en haut de la page (demande de l'utilisateur du 2026-11-29) : total économisé (budget − dépenses des catégories
/// budgétées), tranches dans le budget, moyenne, barres par jour, semaine ou mois avec le cumul, et classement des catégories. La période est
/// arrêtée à aujourd'hui. Les calculs viennent de <see cref="BudgetSavings"/> (Core).
/// </summary>
public partial class BudgetSavingsViewModel
{
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    [ObservableProperty]
    public partial bool HasHistory { get; set; }

    [ObservableProperty]
    public partial string HistoryNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SavingsTitle { get; set; } = "Vos économies";

    [ObservableProperty]
    public partial string CategorySavingsTitle { get; set; } = "Par catégorie";

    [ObservableProperty]
    public partial string TotalSavedLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalSavedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsTotalSavedNegative { get; set; }

    [ObservableProperty]
    public partial string RespectedLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RespectedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AverageLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AverageSavedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpentOnBudgetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string HistorySummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SavingsCaption { get; set; } = string.Empty;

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

    internal static string SignedAmount(Money amount) =>
        (amount.Sign > 0 ? "+" : amount.Sign < 0 ? "−" : string.Empty) + MoneyFormatter.Format(amount.Sign < 0 ? -amount : amount);

    private void ClearHistory(string note)
    {
        HasHistory = false;
        HistoryNote = note;
        CategorySavings = [];
    }

    private void BuildHistory(ReportPeriodKind kind, DatePeriod period, long? categoryId, long? accountId)
    {
        var categories = _categoryList.ToDictionary(c => c.Id);
        EvolutionTitle = categoryId is { } selected
            ? $"Évolution des dépenses : {CategoryLooks.Name(selected, categories)}"
            : "Évolution des dépenses par catégorie";
        SavingsTitle = $"Vos économies : {PeriodText}";
        CategorySavingsTitle = $"Par catégorie : {PeriodText}";

        if (accountId is not null)
        {
            ClearHistory("Les économies se calculent par rapport aux budgets, qui couvrent tous les comptes : choisissez « Tous les comptes » pour les voir.");
            return;
        }

        var today = Today();
        var cut = BudgetSavings.Slice(kind, period, today);
        if (cut.Slices.Count == 0)
        {
            ClearHistory("Cette période n'a pas encore commencé : il n'y a pas encore d'économies à mesurer.");
            return;
        }

        var history = BudgetSavings.ByMonth(_budgetList, _lines, cut.Slices, categoryId, kind);
        var withBudget = history.Where(m => m.HasBudget).ToList();
        if (withBudget.Count == 0)
        {
            ClearHistory(categoryId is null
                ? "Aucun budget sur cette période : définissez des budgets (page Budgets) pour suivre vos économies."
                : "Cette catégorie n'a pas de budget sur cette période : ses économies ne peuvent pas être calculées.");
            return;
        }

        var (singular, plural, label) = cut.Unit switch
        {
            SavingsSliceUnit.Day => ("jour", "jours", (Func<DatePeriod, string>)(p => p.Start.ToString("ddd d", French))),
            SavingsSliceUnit.Week => ("semaine", "semaines", p => p.Start.ToString("dd/MM", French)),
            _ => ("mois", "mois", p => FrenchDate.ShortMonth(p.Start)),
        };

        HasHistory = true;
        HistoryNote = string.Empty;
        var total = history[^1].Cumulative;
        var untilToday = cut.IsCutAtToday ? " (jusqu'à aujourd'hui)" : string.Empty;
        TotalSavedLabel = (total.Sign < 0 ? "Dépassé sur la période" : "Économisé sur la période") + untilToday;
        TotalSavedText = SignedAmount(total);
        IsTotalSavedNegative = total.Sign < 0;
        RespectedLabel = $"{char.ToUpperInvariant(plural[0])}{plural[1..]} dans le budget";
        RespectedText = $"{withBudget.Count(m => m.IsRespected)} sur {withBudget.Count}";
        AverageLabel = $"En moyenne par {singular}";
        AverageSavedText = SignedAmount(Money.FromCents((long)RoundedDivision.Divide(withBudget.Aggregate((Int128)0, (sum, m) => sum + m.Saved.Cents), withBudget.Count)));
        var totals = BudgetSavings.Totals(history);
        SpentOnBudgetText = $"{MoneyFormatter.Format(totals.Spent)} sur {MoneyFormatter.Format(totals.Budget)}";
        HistorySummary = total.Sign >= 0
            ? $"Sur cette période{untilToday}, vous avez dépensé {MoneyFormatter.Format(total)} de moins que vos budgets."
            : $"Sur cette période{untilToday}, vous avez dépensé {MoneyFormatter.Format(-total)} de plus que vos budgets.";
        SavingsCaption = $"Une barre par {singular} : vos budgets (au prorata des jours pour une tranche incomplète) moins ce que les catégories budgétées ont réellement dépensé. "
            + "Vert : sous le budget ; rouge : dépassé. La courbe additionne les barres. Les catégories sans budget et les reports de budget ne comptent pas.";

        // Barres vertes au-dessus de zéro (économie), rouges en dessous (dépassement), courbe du cumul.
        SavingsLabels = history.Select(m => label(m.Month)).ToList();
        SavingsSeries =
        [
            new ChartSeries("Économisé", "IncomeBrush", history.Select(m => m.HasBudget && m.Saved.Sign > 0 ? (double?)m.Saved.Cents / 100 : 0).ToList(),
                history.Select(m => SignedAmount(m.Saved)).ToList()),
            new ChartSeries("Dépassé", "ExpenseBrush", history.Select(m => m.HasBudget && m.Saved.Sign < 0 ? (double?)m.Saved.Cents / 100 : 0).ToList(),
                history.Select(m => SignedAmount(m.Saved)).ToList()),
        ];
        SavingsOverlays =
        [
            new ChartSeries("Cumul des économies", "AccentBrush", history.Select(m => (double?)m.Cumulative.Cents / 100).ToList(),
                history.Select(m => SignedAmount(m.Cumulative)).ToList()),
        ];
        SavingsTotals = history
            .Select(m => m.HasBudget ? $"{MoneyFormatter.Format(m.Spent)} dépensés sur {MoneyFormatter.Format(m.Budget)}" : "aucun budget")
            .ToList();

        CategorySavings = BudgetSavings.ByCategory(_budgetList, _lines, cut.Slices, kind)
            .Where(c => categories.ContainsKey(c.CategoryId))
            .Select(c =>
            {
                var look = CategoryLooks.For(c.CategoryId, categories);
                return new CategorySavingsItem(c.CategoryId, CategoryLooks.Name(c.CategoryId, categories), look.ColorKey, look.IconKind, c,
                    c.CategoryId == categoryId, singular, plural, SelectCategory, CarryNoteFor(kind, period, c));
            })
            .ToList();
    }

    /// <summary>
    /// Pour une semaine ou un mois, une catégorie dont le budget de même périodicité reporte son reste : le report reçu et le verdict de la page
    /// Budgets (budget + report). Vide sinon.
    /// </summary>
    private string CarryNoteFor(ReportPeriodKind kind, DatePeriod period, CategorySavings savings)
    {
        if (kind is not (ReportPeriodKind.Week or ReportPeriodKind.Month))
            return string.Empty;
        var budgetKind = kind == ReportPeriodKind.Week ? BudgetPeriodKind.Weekly : BudgetPeriodKind.Monthly;
        var budget = _budgetList.FirstOrDefault(b => b.CategoryId == savings.CategoryId && b.Kind == budgetKind);
        if (budget?.RolloverFrom is null || BudgetRules.AmountFor(budget, period) is not { } amount)
            return string.Empty;
        var carry = BudgetRollover.CarryInto(budget, period, _lines);
        if (carry.Sign == 0)
            return string.Empty;
        var status = BudgetRules.Evaluate(amount + carry, savings.Spent);
        var previous = kind == ReportPeriodKind.Week ? "des semaines précédentes" : "des mois précédents";
        var verdict = status.State == BudgetState.Exceeded
            ? "dépassé de " + MoneyFormatter.Format(-status.Remaining)
            : "reste " + MoneyFormatter.Format(status.Remaining);
        return $"Avec le report {previous} ({SignedAmount(carry)}), page Budgets : {verdict}.";
    }

    private void SelectCategory(CategorySavingsItem item)
    {
        // Un second clic sur la catégorie déjà choisie revient à toutes les catégories.
        SelectedCategory = item.IsSelected
            ? CategoryChoices.FirstOrDefault()
            : CategoryChoices.FirstOrDefault(c => c.Id == item.CategoryId) ?? SelectedCategory;
    }
}
