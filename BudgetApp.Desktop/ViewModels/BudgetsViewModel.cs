using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Infrastructure.Budgets;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Page « Budgets » (§11, §12) : deux onglets (hebdomadaire, mensuel), navigation entre les périodes, une ligne par catégorie de dépense avec
/// budget, dépenses réelles, reste, consommation et état. Les calculs viennent de <c>Core</c> (<see cref="BudgetOverview"/>). Un budget se définit,
/// se modifie ou se supprime pour la période en cours et les suivantes ; une période passée se consulte seulement.
/// </summary>
public partial class BudgetsViewModel : ViewModelBase, IRefreshablePage
{
    private readonly BudgetRepository _budgets;
    private readonly CategoryRepository _categories;
    private readonly OperationRepository _operations;
    private readonly TimeProvider _clock;
    private readonly Func<BudgetFormViewModel, Task<bool>> _openForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;

    private IReadOnlyList<Category> _categoryList = [];
    private IReadOnlyList<Budget> _budgetList = [];
    private IReadOnlyList<SpendingLine> _lines = [];
    private DatePeriod _period;
    private bool _loaded;

    public BudgetsViewModel(
        BudgetRepository budgets,
        CategoryRepository categories,
        OperationRepository operations,
        TimeProvider clock,
        Func<BudgetFormViewModel, Task<bool>> openForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm)
    {
        _budgets = budgets;
        _categories = categories;
        _operations = operations;
        _clock = clock;
        _openForm = openForm;
        _showMessage = showMessage;
        _confirm = confirm;
        _period = BudgetRules.PeriodContaining(BudgetPeriodKind.Monthly, Today());
        Refresh();
    }

    /// <summary>Périodicité affichée (mensuelle par défaut).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWeekly))]
    [NotifyPropertyChangedFor(nameof(IsMonthly))]
    public partial BudgetPeriodKind Kind { get; set; } = BudgetPeriodKind.Monthly;

    public bool IsWeekly => Kind == BudgetPeriodKind.Weekly;

    public bool IsMonthly => Kind == BudgetPeriodKind.Monthly;

    [ObservableProperty]
    public partial string PeriodText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsCurrentPeriod { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<BudgetRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string BudgetedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpentWithBudgetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string RemainingText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SpentWithoutBudgetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool HasRows { get; set; }

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    public void Refresh()
    {
        try
        {
            _categoryList = _categories.GetCategories();
            _budgetList = _budgets.GetBudgets();
            _lines = SpendingLines.From(_operations.GetOperations(), Today(), _operations.GetSplits());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            Rows = [];
            HasRows = false;
            IsEmpty = false;
            LoadError = "Les budgets n'ont pas pu être lus. Aucune donnée n'a été modifiée.";
            HasLoadError = true;
            return;
        }

        LoadError = string.Empty;
        HasLoadError = false;
        _loaded = true;
        Build();
    }

    partial void OnKindChanged(BudgetPeriodKind value)
    {
        _period = BudgetRules.PeriodContaining(value, Today());
        Build();
    }

    [RelayCommand]
    private void ShowWeekly() => Kind = BudgetPeriodKind.Weekly;

    [RelayCommand]
    private void ShowMonthly() => Kind = BudgetPeriodKind.Monthly;

    [RelayCommand]
    private void PreviousPeriod()
    {
        _period = BudgetRules.Previous(Kind, _period);
        Build();
    }

    [RelayCommand]
    private void NextPeriod()
    {
        _period = BudgetRules.Next(Kind, _period);
        Build();
    }

    [RelayCommand]
    private void CurrentPeriod()
    {
        _period = BudgetRules.PeriodContaining(Kind, Today());
        Build();
    }

    private void Build()
    {
        if (!_loaded)
            return;

        var today = Today();
        PeriodText = Kind == BudgetPeriodKind.Weekly
            ? "Semaine " + FrenchDate.Range(_period.Start, _period.End)
            : FrenchDate.MonthYearTitle(_period.Start);
        IsCurrentPeriod = _period.Contains(today);
        var canEdit = _period.End >= today;

        BudgetOverviewResult overview;
        try
        {
            overview = BudgetOverview.Build(Kind, _period, _categoryList, _budgetList, _lines);
        }
        catch (OverflowException)
        {
            Rows = [];
            HasRows = false;
            LoadError = "Un total dépasse la capacité de calcul de l'application.";
            HasLoadError = true;
            return;
        }

        Rows = overview.Lines.Select(line => new BudgetRowViewModel(line, canEdit, EditAsync, RemoveAsync)).ToList();
        HasRows = Rows.Count > 0;
        IsEmpty = Rows.Count == 0;
        BudgetedText = MoneyFormatter.Format(overview.Totals.Budgeted);
        SpentWithBudgetText = MoneyFormatter.Format(overview.Totals.SpentWithBudget);
        RemainingText = MoneyFormatter.Format(overview.Totals.Remaining);
        SpentWithoutBudgetText = MoneyFormatter.Format(overview.Totals.SpentWithoutBudget);
    }

    private async Task EditAsync(BudgetRowViewModel row)
    {
        // Le formulaire montre l'effet sur la période EN COURS, quelle que soit la période affichée (la modification s'applique à partir d'aujourd'hui).
        var current = BudgetRules.PeriodContaining(Kind, Today());
        var budget = _budgetList.FirstOrDefault(item => item.CategoryId == row.Line.Category.Id && item.Kind == Kind);
        var amount = budget is null ? null : BudgetRules.AmountFor(budget, current);
        Money spent;
        try
        {
            spent = SpendingLines.Total(_lines, current, row.Line.Category.Id);
        }
        catch (OverflowException)
        {
            spent = Money.Zero;
        }

        var form = new BudgetFormViewModel(_budgets, row.Line.Category, Kind, amount, spent, Today, _showMessage, _confirm, budget?.RolloverFrom is not null);
        if (await _openForm(form))
            Refresh();
    }

    private async Task RemoveAsync(BudgetRowViewModel row)
    {
        var kindText = Kind == BudgetPeriodKind.Weekly ? "hebdomadaire" : "mensuel";
        if (!await _confirm("Supprimer le budget", BudgetMessages.RemoveConfirmation(row.Line.Category.Name, kindText)))
            return;

        try
        {
            if (!_budgets.RemoveBudget(row.Line.Category.Id, Kind, Today()))
                await _showMessage("Budget non supprimé", "Aucun budget n'est en vigueur pour cette catégorie. La liste a été actualisée.");
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Budget non supprimé", "Le budget n'a pas pu être supprimé. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
