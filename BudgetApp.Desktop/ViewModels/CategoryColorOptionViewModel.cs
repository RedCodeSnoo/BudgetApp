using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Un choix de couleur du formulaire de catégorie. La clé vient de <c>AccountColors</c> (Core), dont la palette est reprise ;
/// une clé absente désigne « Aucune couleur » (la couleur d'une catégorie est facultative).
/// </summary>
public partial class CategoryColorOptionViewModel : ViewModelBase
{
    private readonly Action<CategoryColorOptionViewModel> _onSelected;

    public CategoryColorOptionViewModel(string? colorKey, string label, Action<CategoryColorOptionViewModel> onSelected)
    {
        ColorKey = colorKey;
        Label = label;
        _onSelected = onSelected;
    }

    public string? ColorKey { get; }

    public string Label { get; }

    public bool HasColor => ColorKey is not null;

    public bool HasNoColor => ColorKey is null;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => _onSelected(this);
}
