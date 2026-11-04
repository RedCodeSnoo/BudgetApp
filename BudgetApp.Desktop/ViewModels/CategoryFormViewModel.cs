using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Infrastructure.Categories;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Formulaire de création ou de modification d'une catégorie : nom, type (dépense ou revenu), couleur et icône facultatives.
/// Il lit les saisies, appelle les règles de <c>Core</c> et le dépôt, puis affiche les refus en français sous le champ.
/// Aucune règle n'est écrite ici. Un refus n'écrit rien ; une panne de stockage est annoncée et ne modifie rien.
/// Le type reste modifiable tant qu'aucune opération n'utilise la catégorie ; ensuite le choix est désactivé et le refus du dépôt est expliqué.
/// </summary>
public partial class CategoryFormViewModel : ViewModelBase
{
    private static readonly Dictionary<string, string> ColorLabels = new()
    {
        ["blue"] = "Bleu", ["green"] = "Vert", ["red"] = "Rouge", ["orange"] = "Orange", ["yellow"] = "Jaune",
        ["purple"] = "Violet", ["pink"] = "Rose", ["teal"] = "Turquoise", ["gray"] = "Gris", ["brown"] = "Marron",
    };

    private static readonly Dictionary<string, string> IconLabels = new()
    {
        ["groceries"] = "Courses", ["restaurant"] = "Restaurant", ["transport"] = "Transport", ["housing"] = "Logement",
        ["health"] = "Santé", ["leisure"] = "Loisirs", ["shopping"] = "Achats", ["gift"] = "Cadeaux",
        ["education"] = "Études", ["travel"] = "Voyage", ["bills"] = "Factures", ["salary"] = "Salaire",
        ["savings"] = "Épargne", ["family"] = "Famille", ["pets"] = "Animaux", ["other"] = "Autre",
    };

    private readonly CategoryRepository _repository;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Category? _editing;
    private CategoryKind _kind;
    private string? _colorKey;
    private string? _iconKey;

    private CategoryFormViewModel(CategoryRepository repository, Category? editing, bool kindLocked, Func<string, string, Task> showMessage, CategoryKind defaultKind)
    {
        _repository = repository;
        _editing = editing;
        IsKindEnabled = !kindLocked;
        KindHelp = kindLocked ? CategoryMessages.KindLockedHelp : "Modifiable tant qu'aucune opération n'utilise la catégorie.";
        _showMessage = showMessage;

        Kinds = new[]
        {
            new KindOptionViewModel(CategoryKind.Expense, "Dépense", SelectKind),
            new KindOptionViewModel(CategoryKind.Income, "Revenu", SelectKind),
        };
        Colors = new[] { new CategoryColorOptionViewModel(null, "Aucune", SelectColor) }
            .Concat(AccountColors.Keys.Select(key => new CategoryColorOptionViewModel(key, ColorLabels.GetValueOrDefault(key, key), SelectColor)))
            .ToList();
        Icons = new[] { new IconOptionViewModel(null, "Aucune", SelectIcon) }
            .Concat(CategoryIcons.Keys.Select(key => new IconOptionViewModel(key, IconLabels.GetValueOrDefault(key, key), SelectIcon)))
            .ToList();

        if (editing is null)
        {
            Title = "Nouvelle catégorie";
            _kind = defaultKind;
        }
        else
        {
            Title = editing.State == CategoryState.Inactive ? "Modifier la catégorie inactive" : "Modifier la catégorie";
            Name = editing.Name;
            _kind = editing.Kind;
            _colorKey = editing.ColorKey;
            _iconKey = editing.IconKey;
        }

        foreach (var kind in Kinds)
            kind.IsSelected = kind.Kind == _kind;
        foreach (var color in Colors)
            color.IsSelected = color.ColorKey == _colorKey;
        foreach (var icon in Icons)
            icon.IsSelected = icon.IconKey == _iconKey;
    }

    /// <summary>Demande la fermeture de la fenêtre : <c>true</c> si quelque chose a été enregistré, <c>false</c> sinon.</summary>
    public event Action<bool>? CloseRequested;

    /// <param name="defaultKind">Type présélectionné (celui de l'onglet affiché sur la page).</param>
    public static CategoryFormViewModel ForCreate(CategoryRepository repository, Func<string, string, Task> showMessage, CategoryKind defaultKind = CategoryKind.Expense) =>
        new(repository, null, false, showMessage, defaultKind);

    public static CategoryFormViewModel ForEdit(CategoryRepository repository, OperationRepository operations, Category category, Func<string, string, Task> showMessage) =>
        new(repository, category, operations.IsCategoryUsed(category.Id), showMessage, category.Kind);

    public string Title { get; }

    public string KindHelp { get; }

    /// <summary>Faux quand une opération utilise la catégorie : son type n'est alors plus modifiable.</summary>
    public bool IsKindEnabled { get; }

    public IReadOnlyList<KindOptionViewModel> Kinds { get; }

    public IReadOnlyList<CategoryColorOptionViewModel> Colors { get; }

    public IReadOnlyList<IconOptionViewModel> Icons { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameError))]
    public partial string NameError { get; set; } = string.Empty;

    public bool HasNameError => NameError.Length > 0;

    private void SelectKind(KindOptionViewModel option)
    {
        _kind = option.Kind;
        foreach (var kind in Kinds)
            kind.IsSelected = ReferenceEquals(kind, option);
    }

    private void SelectColor(CategoryColorOptionViewModel option)
    {
        _colorKey = option.ColorKey;
        foreach (var color in Colors)
            color.IsSelected = ReferenceEquals(color, option);
    }

    private void SelectIcon(IconOptionViewModel option)
    {
        _iconKey = option.IconKey;
        foreach (var icon in Icons)
            icon.IsSelected = ReferenceEquals(icon, option);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        NameError = string.Empty;
        var input = new CategoryInput(Name, _kind, _colorKey, _iconKey);

        CategorySaveResult result;
        try
        {
            result = _editing is null
                ? _repository.CreateCategory(input)
                : _repository.UpdateCategory(_editing.Id, input);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Catégorie non enregistrée", "La catégorie n'a pas pu être enregistrée. Rien n'a été modifié.");
            return;
        }

        switch (result.Status)
        {
            case CategorySaveStatus.Saved:
                CloseRequested?.Invoke(true);
                break;
            case CategorySaveStatus.Invalid:
                // Le type, la couleur et l'icône viennent de listes : seules les erreurs de nom se produisent à l'écran.
                // Toute autre erreur (impossible ici) est affichée sous le nom, pour ne jamais être silencieuse.
                NameError = string.Join(" ", result.Errors.Select(CategoryMessages.ForName));
                break;
            case CategorySaveStatus.DuplicateName:
                NameError = CategoryMessages.DuplicateName(_kind);
                break;
            case CategorySaveStatus.KindLocked:
                await _showMessage("Type non modifiable", CategoryMessages.KindLockedHelp);
                break;
            case CategorySaveStatus.NotFound:
                await _showMessage("Catégorie introuvable", CategoryMessages.NotFound);
                CloseRequested?.Invoke(true);
                break;
        }
    }
}
