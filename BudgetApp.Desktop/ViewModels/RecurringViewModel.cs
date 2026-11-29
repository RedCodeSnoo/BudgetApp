using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Recurrences;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Page « Opérations récurrentes » (§8.5.4) : liste des séries avec leur prochaine occurrence et leur état, création, modification (prochaines
/// occurrences seulement), suspension et reprise, arrêt et réactivation, suppression avec confirmation (les opérations créées restent), et pour
/// chaque série ses prochaines occurrences et l'historique des opérations créées. Aucune règle ici : elles viennent de <c>Core</c>.
/// </summary>
public partial class RecurringViewModel : ViewModelBase, IRefreshablePage
{
    private readonly SeriesRepository _series;
    private readonly AccountRepository _accounts;
    private readonly CategoryRepository _categories;
    private readonly OperationRepository _operations;
    private readonly TimeProvider _clock;
    private readonly Func<SeriesFormViewModel, Task<bool>> _openForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;

    private IReadOnlyList<Account> _accountList = [];
    private IReadOnlyList<Category> _categoryList = [];
    private IReadOnlyList<Series> _seriesList = [];

    public RecurringViewModel(
        SeriesRepository series,
        AccountRepository accounts,
        CategoryRepository categories,
        OperationRepository operations,
        TimeProvider clock,
        Func<SeriesFormViewModel, Task<bool>> openForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm)
    {
        _series = series;
        _accounts = accounts;
        _categories = categories;
        _operations = operations;
        _clock = clock;
        _openForm = openForm;
        _showMessage = showMessage;
        _confirm = confirm;
        Refresh();
    }

    [ObservableProperty]
    public partial IReadOnlyList<SeriesRowViewModel> Rows { get; set; } = [];

    /// <summary>Séries terminées (date de fin passée), affichées dans une section repliée.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFinishedRows), nameof(FinishedTitle))]
    public partial IReadOnlyList<SeriesRowViewModel> FinishedRows { get; set; } = [];

    public bool HasFinishedRows => FinishedRows.Count > 0;

    public string FinishedTitle => FinishedRows.Count == 1 ? "1 série terminée" : $"{FinishedRows.Count} séries terminées";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool CanCreate { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<SubscriptionItem> Subscriptions { get; set; } = [];

    [ObservableProperty]
    public partial bool HasSubscriptions { get; set; }

    [ObservableProperty]
    public partial string SubscriptionsPerMonthText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string SubscriptionsPerYearText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    public void Refresh()
    {
        IReadOnlyList<Series> list;
        try
        {
            _accountList = _accounts.GetAccounts();
            _categoryList = _categories.GetCategories();
            list = _series.GetSeries();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            Rows = [];
            FinishedRows = [];
            IsEmpty = false;
            LoadError = "Les opérations récurrentes n'ont pas pu être lues. Aucune donnée n'a été modifiée.";
            HasLoadError = true;
            return;
        }

        LoadError = string.Empty;
        HasLoadError = false;
        CanCreate = _accountList.Any(account => account.State == AccountState.Active);

        var today = Today();
        var names = _accountList.ToDictionary(a => a.Id, a => a.Name);
        var categoryNames = _categoryList.ToDictionary(c => c.Id, c => c.Name);
        var states = _accountList.ToDictionary(a => a.Id, a => a.State);
        var rows = list
            .Select(series => new SeriesRowViewModel(
                series, today, SeriesRules.TouchesArchivedAccount(series, states), names, categoryNames, EditAsync, ChangeStateAsync, DeleteAsync, History,
                series.Type == BudgetApp.Core.Operations.OperationType.Transfer
                    ? new CategoryLook("blue", "arrows-exchange")
                    : CategoryLooks.For(series.CategoryId, _categoryList.ToDictionary(c => c.Id))))
            .ToList();
        // Les séries terminées sont rangées à part, sous la liste (correction du 2026-11-29) ; les autres gardent leur ordre.
        Rows = rows.Where(row => !row.IsFinished).ToList();
        FinishedRows = rows.Where(row => row.IsFinished).ToList();
        IsEmpty = rows.Count == 0;
        _seriesList = list;
        try
        {
            BuildSubscriptions(today);
        }
        catch (OverflowException)
        {
            LoadError = "Un total dépasse la capacité de calcul de l'application.";
            HasLoadError = true;
        }
    }

    private void BuildSubscriptions(DateOnly today)
    {
        var archived = _accountList.Where(a => a.State == AccountState.Archived).Select(a => a.Id).ToHashSet();
        var categories = _categoryList.ToDictionary(c => c.Id);
        var summary = BillsCalendar.Subscriptions(_seriesList, today, archived);
        Subscriptions = summary.Lines
            .Select(l =>
            {
                var look = CategoryLooks.For(l.Series.CategoryId, categories);
                var detail = SeriesSchedule.Describe(l.Series.Recurrence) + $" · {MoneyFormatter.Format(l.Series.Amount)} par échéance"
                    + (l.Next is { } next ? $" · prochaine le {FrenchDate.Format(next)}" : string.Empty);
                return new SubscriptionItem(l.Series.Description, MoneyFormatter.Format(l.PerMonth), MoneyFormatter.Format(l.PerYear), detail, look.ColorKey, look.IconKind);
            })
            .ToList();
        HasSubscriptions = Subscriptions.Count > 0;
        SubscriptionsPerMonthText = MoneyFormatter.Format(summary.PerMonth);
        SubscriptionsPerYearText = MoneyFormatter.Format(summary.PerYear);
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        var form = new SeriesFormViewModel(_series, _accountList, _categoryList, null, Today, _showMessage, _confirm);
        if (await _openForm(form))
        {
            Refresh();
            if (form.GeneratedCount > 0)
                await _showMessage(SeriesMessages.GeneratedTitle, SeriesMessages.Generated(form.GeneratedCount));
        }
    }

    private async Task EditAsync(SeriesRowViewModel row)
    {
        var form = new SeriesFormViewModel(_series, _accountList, _categoryList, row.Series, Today, _showMessage, _confirm);
        if (await _openForm(form))
            Refresh();
    }

    private async Task ChangeStateAsync(SeriesRowViewModel row, SeriesState target)
    {
        if (target == SeriesState.Stopped && !await _confirm("Arrêter la série", SeriesMessages.StopConfirmation(row.Description)))
            return;

        SeriesSaveResult result;
        try
        {
            result = _series.ChangeState(row.Series.Id, target, Today());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Opération récurrente non modifiée", SeriesMessages.StorageError);
            return;
        }

        Refresh();
        if (!result.IsSaved)
            await _showMessage("Opération récurrente non modifiée", "Cette action n'est plus possible. La liste a été actualisée.");
        else if (result.GeneratedCount > 0)
            await _showMessage(SeriesMessages.GeneratedTitle, SeriesMessages.Generated(result.GeneratedCount));
    }

    private async Task DeleteAsync(SeriesRowViewModel row)
    {
        if (!await _confirm("Supprimer la série", SeriesMessages.DeleteConfirmation(row.Description)))
            return;

        try
        {
            _series.Delete(row.Series.Id);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Opération récurrente non supprimée", "La série n'a pas pu être supprimée. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    // Historique : chaque occurrence créée, avec l'opération telle qu'elle est aujourd'hui (elle a pu être modifiée) ou la mention « supprimée ».
    private IReadOnlyList<SeriesOccurrenceItem> History(SeriesRowViewModel row)
    {
        try
        {
            var operations = _operations.GetOperations().ToDictionary(o => o.Id);
            return _series.GetOccurrences(row.Series.Id)
                .Select(occurrence => occurrence.OperationId is { } id && operations.TryGetValue(id, out var operation)
                    ? new SeriesOccurrenceItem(FrenchDate.Format(occurrence.PlannedDate), Describe(operation, occurrence.PlannedDate))
                    : new SeriesOccurrenceItem(FrenchDate.Format(occurrence.PlannedDate), "Opération supprimée"))
                .ToList();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            return [new SeriesOccurrenceItem(string.Empty, "L'historique n'a pas pu être lu.")];
        }
    }

    internal static string Describe(Operation operation, DateOnly plannedDate)
    {
        var text = $"{operation.Description} · {MoneyFormatter.Format(operation.Amount)}";
        return operation.Date != plannedDate ? $"{text} · déplacée au {FrenchDate.Format(operation.Date)}" : text;
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
