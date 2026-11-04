using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Page « Opérations » (consultation et filtres, §15) : la liste de toutes les opérations, la plus récente d'abord, et des filtres combinables
/// (recherche, type, compte, catégorie, dates, montants). Le filtrage lui-même est fait par <see cref="OperationFilter"/> (<c>Core</c>) ;
/// cette classe lit les saisies, les convertit (dates et montants au format français), signale une saisie invalide sans l'appliquer,
/// et présente le résultat. Elle ne crée, ne modifie et ne supprime aucune opération. Une panne de lecture est annoncée sur la page.
/// </summary>
public partial class OperationsViewModel : ViewModelBase
{
    /// <summary>Nombre de lignes affichées à la fois ; « Afficher plus » en ajoute autant (la liste n'est pas virtualisée).</summary>
    public const int PageSize = 200;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly string[] DateFormats = ["dd/MM/yyyy", "d/M/yyyy"];

    private readonly OperationRepository _operations;
    private readonly AccountRepository _accounts;
    private readonly CategoryRepository _categories;
    private readonly TimeProvider _clock;

    private IReadOnlyList<Operation> _all = [];
    private IReadOnlyList<Operation> _matching = [];
    private IReadOnlyDictionary<long, string> _accountNames = new Dictionary<long, string>();
    private IReadOnlyDictionary<long, string> _categoryNames = new Dictionary<long, string>();
    private DateOnly _today;
    private int _shown = PageSize;
    private bool _ready;

    public OperationsViewModel(OperationRepository operations, AccountRepository accounts, CategoryRepository categories, TimeProvider clock)
    {
        _operations = operations;
        _accounts = accounts;
        _categories = categories;
        _clock = clock;

        TypeChoices =
        [
            FilterChoiceViewModel.All("Toutes les opérations"),
            FilterChoiceViewModel.ForType("Dépenses", OperationType.Expense),
            FilterChoiceViewModel.ForType("Revenus", OperationType.Income),
            FilterChoiceViewModel.ForType("Virements", OperationType.Transfer),
            FilterChoiceViewModel.ForType("Ajustements", OperationType.Adjustment),
        ];
        SelectedType = TypeChoices[0];
        AccountChoices = [FilterChoiceViewModel.All("Tous les comptes")];
        SelectedAccount = AccountChoices[0];
        CategoryChoices = [FilterChoiceViewModel.All("Toutes les catégories")];
        SelectedCategory = CategoryChoices[0];

        Refresh();
    }

    public IReadOnlyList<FilterChoiceViewModel> TypeChoices { get; }

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> CategoryChoices { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedType { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedCategory { get; set; }

    [ObservableProperty]
    public partial string FromText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ToText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MinText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MaxText { get; set; } = string.Empty;

    /// <summary>Signale une saisie de filtre invalide (elle n'est pas appliquée) ou une période ou une plage de montants vide.</summary>
    [ObservableProperty]
    public partial string FilterMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasFilterMessage { get; set; }

    /// <summary>Au moins un filtre est actif : le bouton « Réinitialiser les filtres » apparaît.</summary>
    [ObservableProperty]
    public partial bool HasActiveFilter { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<OperationRowViewModel> VisibleRows { get; set; } = [];

    [ObservableProperty]
    public partial string CountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    /// <summary>Aucune opération n'existe encore.</summary>
    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>Des opérations existent, mais aucune ne satisfait les filtres.</summary>
    [ObservableProperty]
    public partial bool HasNoMatch { get; set; }

    [ObservableProperty]
    public partial bool HasRows { get; set; }

    [ObservableProperty]
    public partial bool HasMore { get; set; }

    [ObservableProperty]
    public partial string MoreText { get; set; } = string.Empty;

    /// <summary>Relit les opérations, les comptes et les catégories dans la base et reconstruit la page en gardant les filtres.</summary>
    public void Refresh()
    {
        IReadOnlyList<Operation> operations;
        IReadOnlyList<Account> accounts;
        IReadOnlyList<Category> categories;
        try
        {
            operations = _operations.GetOperations();
            accounts = _accounts.GetAccounts();
            categories = _categories.GetCategories();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            ShowLoadError("Les opérations n'ont pas pu être lues. Aucune donnée n'a été modifiée.");
            return;
        }

        _ready = false;
        _all = operations;
        _today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        _accountNames = accounts.ToDictionary(account => account.Id, account => account.Name);
        _categoryNames = categories.ToDictionary(category => category.Id, category => category.Name);

        var accountId = SelectedAccount?.Id;
        var categoryId = SelectedCategory?.Id;
        var withoutCategory = SelectedCategory?.WithoutCategory == true;

        AccountChoices = new[] { FilterChoiceViewModel.All("Tous les comptes") }
            .Concat(accounts.Select(account => FilterChoiceViewModel.ForId(
                account.State == AccountState.Archived ? account.Name + " (archivé)" : account.Name, account.Id)))
            .ToList();
        SelectedAccount = AccountChoices.FirstOrDefault(choice => choice.Id == accountId && accountId is not null) ?? AccountChoices[0];

        var duplicated = categories
            .GroupBy(category => NameRules.ComparisonKey(category.Name))
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToHashSet();
        CategoryChoices = new[] { FilterChoiceViewModel.All("Toutes les catégories"), FilterChoiceViewModel.NoCategory("Sans catégorie") }
            .Concat(categories.Select(category => FilterChoiceViewModel.ForId(CategoryLabel(category, duplicated), category.Id)))
            .ToList();
        SelectedCategory = withoutCategory
            ? CategoryChoices[1]
            : CategoryChoices.FirstOrDefault(choice => choice.Id == categoryId && categoryId is not null) ?? CategoryChoices[0];

        LoadError = string.Empty;
        HasLoadError = false;
        _ready = true;
        ApplyFilter();
    }

    [RelayCommand]
    private void ResetFilters()
    {
        _ready = false;
        SearchText = string.Empty;
        SelectedType = TypeChoices[0];
        SelectedAccount = AccountChoices[0];
        SelectedCategory = CategoryChoices[0];
        FromText = string.Empty;
        ToText = string.Empty;
        MinText = string.Empty;
        MaxText = string.Empty;
        _ready = true;
        ApplyFilter();
    }

    [RelayCommand]
    private void ShowMore()
    {
        _shown += PageSize;
        BuildVisibleRows();
    }

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedTypeChanged(FilterChoiceViewModel? value) => ApplyFilter();

    partial void OnSelectedAccountChanged(FilterChoiceViewModel? value) => ApplyFilter();

    partial void OnSelectedCategoryChanged(FilterChoiceViewModel? value) => ApplyFilter();

    partial void OnFromTextChanged(string value) => ApplyFilter();

    partial void OnToTextChanged(string value) => ApplyFilter();

    partial void OnMinTextChanged(string value) => ApplyFilter();

    partial void OnMaxTextChanged(string value) => ApplyFilter();

    private static string CategoryLabel(Category category, HashSet<string> duplicated)
    {
        var label = category.Name;
        if (duplicated.Contains(NameRules.ComparisonKey(category.Name)))
            label += category.Kind == CategoryKind.Income ? " (revenu)" : " (dépense)";
        return category.State == CategoryState.Inactive ? label + " (inactive)" : label;
    }

    private void ApplyFilter()
    {
        if (!_ready)
            return;

        var messages = new List<string>();
        var from = ParseDate(FromText, "Date de début", messages);
        var to = ParseDate(ToText, "Date de fin", messages);
        var min = ParseAmount(MinText, "Montant minimum", messages);
        var max = ParseAmount(MaxText, "Montant maximum", messages);

        if (from is { } start && to is { } end && end < start)
            messages.Add("La date de fin précède la date de début : aucune opération ne correspond.");
        if (min is { } low && max is { } high && Int128.Abs(high.Cents) < Int128.Abs(low.Cents))
            messages.Add("Le montant maximum est inférieur au montant minimum : aucune opération ne correspond.");

        var filter = new OperationFilter(
            SelectedType?.Type,
            SelectedAccount?.Id,
            SelectedCategory?.Id,
            SelectedCategory?.WithoutCategory == true,
            from,
            to,
            min,
            max,
            SearchText);

        _matching = filter.Apply(_all, _accountNames, _categoryNames);
        _shown = PageSize;

        FilterMessage = string.Join(" ", messages);
        HasFilterMessage = messages.Count > 0;
        HasActiveFilter = filter.IsActive || FromText.Length > 0 || ToText.Length > 0 || MinText.Length > 0 || MaxText.Length > 0;
        BuildVisibleRows();
    }

    private void BuildVisibleRows()
    {
        VisibleRows = _matching
            .Take(_shown)
            .Select(operation => new OperationRowViewModel(operation, _today, _accountNames, _categoryNames))
            .ToList();

        var total = _all.Count;
        IsEmpty = total == 0;
        HasNoMatch = total > 0 && _matching.Count == 0;
        HasRows = _matching.Count > 0;
        var remaining = Math.Max(0, _matching.Count - _shown);
        HasMore = remaining > 0;
        MoreText = remaining > 0 ? $"Afficher plus ({remaining} restante{(remaining > 1 ? "s" : string.Empty)})" : string.Empty;
        CountText = BuildCountText(_matching.Count, total);
    }

    private static string BuildCountText(int matching, int total)
    {
        if (total == 0)
            return string.Empty;
        var noun = matching > 1 ? "opérations" : "opération";
        return matching == total ? $"{total} {(total > 1 ? "opérations" : "opération")}" : $"{matching} {noun} sur {total}";
    }

    private static DateOnly? ParseDate(string text, string label, List<string> messages)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        if (DateOnly.TryParseExact(text.Trim(), DateFormats, French, DateTimeStyles.None, out var date))
            return date;

        messages.Add($"{label} : saisissez une date au format jj/mm/aaaa. Ce filtre n'est pas appliqué.");
        return null;
    }

    private static Money? ParseAmount(string text, string label, List<string> messages)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var result = MoneyParser.Parse(text);
        if (result.IsSuccess)
            return result.Value;

        messages.Add($"{label} : {AccountMessages.For(result.Error!.Value)} Ce filtre n'est pas appliqué.");
        return null;
    }

    private void ShowLoadError(string message)
    {
        _ready = false;
        _all = [];
        _matching = [];
        VisibleRows = [];
        CountText = string.Empty;
        LoadError = message;
        HasLoadError = true;
        IsEmpty = false;
        HasNoMatch = false;
        HasRows = false;
        HasMore = false;
        MoreText = string.Empty;
    }
}
