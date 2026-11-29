using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Import;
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
/// et présente le résultat. Elle crée, modifie et supprime les dépenses, les revenus, les virements
/// et les ajustements (formulaire, confirmation de suppression). Une panne de lecture ou d'écriture est annoncée, sans rien modifier.
/// </summary>
public partial class OperationsViewModel : ViewModelBase, IRefreshablePage
{
    /// <summary>Nombre de lignes affichées à la fois ; « Afficher plus » en ajoute autant (la liste n'est pas virtualisée).</summary>
    // 50 lignes à la fois : la liste n'est pas virtualisée, dessiner 200 lignes d'un coup ralentissait l'ouverture de la page (2026-11-29).
    public const int PageSize = 50;

    private readonly OperationRepository _operations;
    private readonly AccountRepository _accounts;
    private readonly CategoryRepository _categories;
    private readonly TimeProvider _clock;
    private readonly Func<OperationFormViewModel, Task<bool>> _openForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirmDeletion;
    private readonly Func<string, string, Task<bool>> _confirmNegativeBalance;

    private IReadOnlyList<Account> _accountList = [];
    private IReadOnlyList<Category> _categoryList = [];
    private IReadOnlyDictionary<long, AccountState> _accountStates = new Dictionary<long, AccountState>();
    private IReadOnlyList<Operation> _all = [];
    private IReadOnlyList<OperationMatch> _matching = [];
    private IReadOnlyDictionary<long, Category> _categoryById = new Dictionary<long, Category>();
    private IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> _splits = new Dictionary<long, IReadOnlyList<SplitPart>>();
    private IReadOnlyDictionary<long, string> _accountNames = new Dictionary<long, string>();
    private IReadOnlyDictionary<long, string> _categoryNames = new Dictionary<long, string>();
    private DateOnly _today;
    private int _shown = PageSize;
    private bool _ready;

    public OperationsViewModel(
        OperationRepository operations,
        AccountRepository accounts,
        CategoryRepository categories,
        TimeProvider clock,
        Func<OperationFormViewModel, Task<bool>> openForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirmDeletion,
        Func<string, string, Task<bool>> confirmNegativeBalance)
    {
        _operations = operations;
        _accounts = accounts;
        _categories = categories;
        _clock = clock;
        _openForm = openForm;
        _showMessage = showMessage;
        _confirmDeletion = confirmDeletion;
        _confirmNegativeBalance = confirmNegativeBalance;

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

    /// <summary>Les lignes affichées regroupées par jour (en-tête de date), dans le même ordre (amélioration visuelle du 2026-11-29).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<OperationDayGroup> VisibleGroups { get; set; } = [];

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

    /// <summary>
    /// Enveloppes proposées dans le formulaire d'opération (phase 12) ; <c>null</c> : aucun choix d'enveloppe. Une panne de lecture n'empêche pas
    /// de saisir l'opération : le choix d'enveloppe est alors simplement absent.
    /// </summary>
    public Func<IReadOnlyList<Envelope>>? EnvelopeSource { get; set; }

    /// <summary>Opérations pointées par compte (badge « Pointée ») ; donné par la composition, absent : aucun badge.</summary>
    public Func<IReadOnlyDictionary<long, IReadOnlySet<long>>>? CheckSource { get; set; }

    /// <summary>Import d'un relevé (demande de l'utilisateur du 2026-11-25) : choix du fichier, préparation de l'aperçu, ouverture de la fenêtre.</summary>
    public Func<Task<string?>>? PickStatementFile { get; set; }

    public Func<string, string, StatementImportViewModel>? ImportFactory { get; set; }

    public Func<StatementImportViewModel, Task<bool>>? OpenImport { get; set; }

    public bool CanImport => PickStatementFile is not null && ImportFactory is not null && OpenImport is not null;

    private IReadOnlyDictionary<long, IReadOnlySet<long>> _checks = new Dictionary<long, IReadOnlySet<long>>();
    private IReadOnlyDictionary<long, string> _projects = new Dictionary<long, string>();

    /// <summary>Nom du projet de chaque opération qui en a un (badge de la liste) ; donné par la composition.</summary>
    public Func<IReadOnlyDictionary<long, string>>? ProjectSource { get; set; }

    [RelayCommand]
    private async Task ImportStatementAsync()
    {
        if (PickStatementFile is null || ImportFactory is null || OpenImport is null)
            return;
        var path = await PickStatementFile();
        if (path is null)
            return;

        string text;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > StatementReader.MaxBytes)
            {
                await _showMessage("Fichier trop volumineux", "Ce fichier dépasse 10 Mo : ce n'est probablement pas un relevé bancaire. Rien n'a été importé.");
                return;
            }

            text = StatementReader.Decode(await File.ReadAllBytesAsync(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await _showMessage("Fichier illisible", "Le fichier n'a pas pu être lu. Rien n'a été importé.");
            return;
        }

        StatementImportViewModel import;
        try
        {
            import = ImportFactory(Path.GetFileName(path), text);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Import impossible", "Les opérations existantes n'ont pas pu être lues pour repérer les doublons. Rien n'a été importé.");
            return;
        }

        if (await OpenImport(import))
            Refresh();
    }

    private void OfferEnvelopes(OperationFormViewModel form)
    {
        if (EnvelopeSource is null)
            return;
        try
        {
            form.EnableEnvelopes(EnvelopeSource());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            // Sans enveloppes lisibles, le formulaire reste utilisable sans ce choix.
        }
    }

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
            _splits = _operations.GetSplits();
            _checks = CheckSource?.Invoke() ?? new Dictionary<long, IReadOnlySet<long>>();
            _projects = ProjectSource?.Invoke() ?? new Dictionary<long, string>();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            ShowLoadError("Les opérations n'ont pas pu être lues. Aucune donnée n'a été modifiée.");
            return;
        }

        _ready = false;
        _all = operations;
        _today = DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
        _accountList = accounts;
        _categoryList = categories;
        _accountStates = accounts.ToDictionary(account => account.Id, account => account.State);
        _accountNames = accounts.ToDictionary(account => account.Id, account => account.Name);
        _categoryNames = categories.ToDictionary(category => category.Id, category => category.Name);
        _categoryById = categories.ToDictionary(category => category.Id);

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


    /// <summary>Ouvre le formulaire de création d'une dépense ou d'un revenu ; sans compte actif, un message l'explique.</summary>
    [RelayCommand]
    private async Task NewOperationAsync()
    {
        if (!_accountList.Any(account => account.State == AccountState.Active))
        {
            await _showMessage("Aucun compte actif", OperationMessages.NoActiveAccount);
            return;
        }

        var form = OperationFormViewModel.ForCreate(_operations, _accountList, _categoryList, Today, _showMessage, _confirmNegativeBalance);
        OfferEnvelopes(form);
        if (await _openForm(form))
            Refresh();
    }

    private async Task EditAsync(OperationRowViewModel row)
    {
        var form = OperationFormViewModel.ForEdit(_operations, _accountList, _categoryList, row.Operation, Today, _showMessage, _confirmNegativeBalance);
        OfferEnvelopes(form);
        if (await _openForm(form))
            Refresh();
    }

    /// <summary>Supprime une dépense ou un revenu après confirmation (« Annuler » par défaut). Une panne de stockage est annoncée sans rien modifier.</summary>
    private async Task DeleteAsync(OperationRowViewModel row)
    {
        var type = row.Operation.Type;
        var (title, message) = type switch
        {
            OperationType.Transfer => ("Supprimer le virement",
                OperationMessages.DeleteTransferMessage(row.Description, row.DateText, row.AmountText, row.Detail)),
            OperationType.Adjustment => ("Supprimer l'ajustement",
                OperationMessages.DeleteAdjustmentMessage(row.Description, row.DateText, row.AmountText)),
            _ => ("Supprimer l'opération",
                OperationMessages.DeleteMessage(row.Description, row.DateText, row.AmountText)),
        };
        if (!await _confirmDeletion(title, message))
            return;

        try
        {
            var result = _operations.DeleteOperation(row.Operation.Id);
            switch (result.Status)
            {
                case OperationDeleteStatus.NotFound:
                    await _showMessage("Opération introuvable", OperationMessages.NotFound);
                    break;
                case OperationDeleteStatus.AccountArchived:
                    await _showMessage("Opération non supprimée", OperationMessages.AccountArchived);
                    break;
            }
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Opération non supprimée", "L'opération n'a pas pu être supprimée. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);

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

        // Les plages vides sont décidées par Core ; ici, seulement le texte.
        if (filter.HasEmptyDateRange)
            messages.Add("La date de fin précède la date de début : aucune opération ne correspond.");
        if (filter.HasEmptyAmountRange)
            messages.Add("Le montant maximum est inférieur au montant minimum : aucune opération ne correspond.");

        _matching = filter.ApplyWithParts(_all, _splits, _accountNames, _categoryNames);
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
            .Select(match => new OperationRowViewModel(
                match.Operation, _today, _accountNames, _categoryNames, _accountStates, EditAsync, DeleteAsync, match.Part, _splits.ContainsKey(match.Operation.Id),
                _categoryById) { IsChecked = IsChecked(match.Operation), ProjectName = _projects.GetValueOrDefault(match.Operation.Id) ?? string.Empty })
            .ToList();
        VisibleGroups = OperationDayGroup.From(VisibleRows, _today);

        var total = _all.Count;
        IsEmpty = total == 0;
        HasNoMatch = total > 0 && _matching.Count == 0;
        HasRows = _matching.Count > 0;
        var remaining = Math.Max(0, _matching.Count - _shown);
        HasMore = remaining > 0;
        MoreText = remaining > 0 ? $"Afficher plus ({remaining} restante{(remaining > 1 ? "s" : string.Empty)})" : string.Empty;
        var parts = _matching.Count(match => match.Part is not null);
        CountText = BuildCountText(_matching.Count - parts, total)
            + (parts == 0 ? string.Empty : $" et {parts} sous-opération{(parts > 1 ? "s" : string.Empty)}");
    }

    private bool IsChecked(Operation operation) =>
        (operation.AccountId is { } source && _checks.TryGetValue(source, out var a) && a.Contains(operation.Id))
        || (operation.DestinationAccountId is { } destination && _checks.TryGetValue(destination, out var b) && b.Contains(operation.Id));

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

        if (FrenchDate.TryParse(text, out var date))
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
        VisibleGroups = [];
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
