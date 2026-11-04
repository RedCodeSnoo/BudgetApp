using System;
using BudgetApp.Core.Categories;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un choix de type du formulaire de catégorie (« Dépense » ou « Revenu »). Le type vient de <c>CategoryKind</c> (Core).</summary>
public partial class KindOptionViewModel : ViewModelBase
{
    private readonly Action<KindOptionViewModel> _onSelected;

    public KindOptionViewModel(CategoryKind kind, string label, Action<KindOptionViewModel> onSelected)
    {
        Kind = kind;
        Label = label;
        _onSelected = onSelected;
    }

    public CategoryKind Kind { get; }

    public string Label { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => _onSelected(this);
}
