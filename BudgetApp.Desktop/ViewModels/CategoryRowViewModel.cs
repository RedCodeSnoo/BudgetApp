using System;
using System.Threading.Tasks;
using BudgetApp.Core.Categories;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Une ligne de la page Catégories : pastille (couleur et icône, ou gris et étiquette si la catégorie n'en a pas), nom,
/// étiquette « Inactive » le cas échéant, et trois boutons : modifier, désactiver ou réactiver, supprimer.
/// Il ne calcule aucune règle : il présente la catégorie et transmet les demandes à la page.
/// </summary>
public partial class CategoryRowViewModel : ViewModelBase
{
    // Pastille et icône affichées lorsque la catégorie n'a pas de couleur ou d'icône (les deux sont facultatives).
    private const string DefaultColor = "gray";
    private const string DefaultIcon = "tag";

    private readonly Func<CategoryRowViewModel, Task> _edit;
    private readonly Func<CategoryRowViewModel, Task> _toggleActive;
    private readonly Func<CategoryRowViewModel, Task> _delete;

    public CategoryRowViewModel(
        Category category,
        Func<CategoryRowViewModel, Task> edit,
        Func<CategoryRowViewModel, Task> toggleActive,
        Func<CategoryRowViewModel, Task> delete)
    {
        Category = category;
        _edit = edit;
        _toggleActive = toggleActive;
        _delete = delete;
    }

    public Category Category { get; }

    public string Name => Category.Name;

    public bool IsInactive => Category.State == CategoryState.Inactive;

    /// <summary>Les catégories inactives sont légèrement estompées.</summary>
    public double RowOpacity => IsInactive ? 0.75 : 1.0;

    public string AvatarColorKey => Category.ColorKey ?? DefaultColor;

    public string AvatarIcon => Category.IconKey ?? DefaultIcon;

    public string EditLabel => "Modifier la catégorie " + Category.Name;

    /// <summary>Infobulle du bouton d'état : « Désactiver » pour une catégorie active, « Réactiver » pour une catégorie inactive.</summary>
    public string ToggleTip => IsInactive ? "Réactiver" : "Désactiver";

    /// <summary>Icône du bouton d'état : œil barré pour désactiver, œil pour réactiver.</summary>
    public string ToggleIcon => IsInactive ? "eye" : "eye-off";

    public string ToggleLabel => (IsInactive ? "Réactiver la catégorie " : "Désactiver la catégorie ") + Category.Name;

    public string DeleteLabel => "Supprimer la catégorie " + Category.Name;

    [RelayCommand]
    private Task EditAsync() => _edit(this);

    [RelayCommand]
    private Task ToggleActiveAsync() => _toggleActive(this);

    [RelayCommand]
    private Task DeleteAsync() => _delete(this);
}
