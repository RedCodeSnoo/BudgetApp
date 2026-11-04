using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Categories;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Page « Catégories » : deux onglets, dépenses et revenus (un seul visible à la fois), avec les catégories actives puis inactives (ordre du dépôt),
/// création, modification, désactivation, réactivation et suppression. Elle présente ce que <c>Core</c> et le dépôt décident ;
/// une panne de lecture est annoncée sur la page, une panne d'écriture par un message, sans rien modifier.
/// La désactivation et la réactivation sont immédiates (réversibles) ; la suppression demande une confirmation.
/// </summary>
public partial class CategoriesViewModel : ViewModelBase, IRefreshablePage
{
    private readonly CategoryRepository _repository;
    private readonly OperationRepository _operations;
    private readonly Func<CategoryFormViewModel, Task<bool>> _openForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirmDeletion;

    public CategoriesViewModel(
        CategoryRepository repository,
        OperationRepository operations,
        Func<CategoryFormViewModel, Task<bool>> openForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirmDeletion)
    {
        _repository = repository;
        _operations = operations;
        _openForm = openForm;
        _showMessage = showMessage;
        _confirmDeletion = confirmDeletion;

        Refresh();
    }

    [ObservableProperty]
    public partial IReadOnlyList<CategoryRowViewModel> ExpenseRows { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<CategoryRowViewModel> IncomeRows { get; set; } = [];

    /// <summary>Type de l'onglet affiché (dépenses par défaut). Les deux listes sont lues ensemble ; un seul onglet est visible à la fois.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExpenseTab))]
    [NotifyPropertyChangedFor(nameof(IsIncomeTab))]
    public partial CategoryKind SelectedKind { get; set; } = CategoryKind.Expense;

    /// <summary>Les catégories de l'onglet affiché, actives puis inactives.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<CategoryRowViewModel> VisibleRows { get; set; } = [];

    [ObservableProperty]
    public partial string ExpenseTabLabel { get; set; } = "Dépenses";

    [ObservableProperty]
    public partial string IncomeTabLabel { get; set; } = "Revenus";

    [ObservableProperty]
    public partial string EmptyTabMessage { get; set; } = string.Empty;

    public bool IsExpenseTab => SelectedKind == CategoryKind.Expense;

    public bool IsIncomeTab => SelectedKind == CategoryKind.Income;

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool HasCategories { get; set; }

    /// <summary>Vrai si l'onglet affiché ne contient aucune catégorie alors qu'il en existe dans l'autre.</summary>
    [ObservableProperty]
    public partial bool HasNoVisibleRows { get; set; }

    partial void OnSelectedKindChanged(CategoryKind value) => UpdateVisible();

    /// <summary>Relit les catégories dans la base et reconstruit la page.</summary>
    public void Refresh()
    {
        IReadOnlyList<Category> categories;
        try
        {
            categories = _repository.GetCategories();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            ShowLoadError("Les catégories n'ont pas pu être lues. Aucune donnée n'a été modifiée.");
            return;
        }

        var rows = categories
            .Select(category => new CategoryRowViewModel(category, EditAsync, ToggleActiveAsync, DeleteAsync))
            .ToList();
        ExpenseRows = rows.Where(row => row.Category.Kind == CategoryKind.Expense).ToList();
        IncomeRows = rows.Where(row => row.Category.Kind == CategoryKind.Income).ToList();

        LoadError = string.Empty;
        HasLoadError = false;
        IsEmpty = rows.Count == 0;
        HasCategories = rows.Count > 0;
        ExpenseTabLabel = $"Dépenses ({ExpenseRows.Count})";
        IncomeTabLabel = $"Revenus ({IncomeRows.Count})";
        UpdateVisible();
    }

    private void UpdateVisible()
    {
        VisibleRows = SelectedKind == CategoryKind.Income ? IncomeRows : ExpenseRows;
        HasNoVisibleRows = HasCategories && VisibleRows.Count == 0;
        EmptyTabMessage = SelectedKind == CategoryKind.Income ? "Aucune catégorie de revenu." : "Aucune catégorie de dépense.";
    }

    private void ShowLoadError(string message)
    {
        ExpenseRows = [];
        IncomeRows = [];
        LoadError = message;
        HasLoadError = true;
        IsEmpty = false;
        HasCategories = false;
        VisibleRows = [];
        HasNoVisibleRows = false;
    }

    [RelayCommand]
    private void ShowExpenses() => SelectedKind = CategoryKind.Expense;

    [RelayCommand]
    private void ShowIncome() => SelectedKind = CategoryKind.Income;

    [RelayCommand]
    private async Task NewCategoryAsync()
    {
        // Le type proposé par défaut est celui de l'onglet affiché.
        if (await _openForm(CategoryFormViewModel.ForCreate(_repository, _showMessage, SelectedKind)))
            Refresh();
    }

    private async Task EditAsync(CategoryRowViewModel row)
    {
        CategoryFormViewModel form;
        try
        {
            form = CategoryFormViewModel.ForEdit(_repository, _operations, row.Category, _showMessage);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Formulaire indisponible", "L'utilisation de la catégorie n'a pas pu être lue. Rien n'a été modifié.");
            return;
        }

        if (await _openForm(form))
            Refresh();
    }

    /// <summary>Désactive une catégorie active ou réactive une catégorie inactive, sans confirmation (réversible).</summary>
    private async Task ToggleActiveAsync(CategoryRowViewModel row)
    {
        var deactivating = !row.IsInactive;
        var failureTitle = deactivating ? "Catégorie non désactivée" : "Catégorie non réactivée";
        try
        {
            var result = deactivating ? _repository.Deactivate(row.Category.Id) : _repository.Reactivate(row.Category.Id);
            if (result == CategoryChange.NotFound)
                await _showMessage(failureTitle, CategoryMessages.NotFound);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage(
                failureTitle,
                (deactivating ? "La catégorie n'a pas pu être désactivée." : "La catégorie n'a pas pu être réactivée.") + " Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    /// <summary>
    /// Supprime une catégorie, active ou inactive, après confirmation. Les opérations qui l'utilisent deviendront « sans catégorie »
    /// (règle décidée, mise en œuvre avec les opérations). Annuler ou fermer la fenêtre ne modifie rien.
    /// </summary>
    private async Task DeleteAsync(CategoryRowViewModel row)
    {
        if (!await _confirmDeletion("Supprimer la catégorie", CategoryMessages.DeleteMessage(row.Name)))
            return;

        try
        {
            if (!_repository.DeleteCategory(row.Category.Id))
                await _showMessage("Catégorie non supprimée", CategoryMessages.NotFound);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Catégorie non supprimée", "La catégorie n'a pas pu être supprimée. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }
}
