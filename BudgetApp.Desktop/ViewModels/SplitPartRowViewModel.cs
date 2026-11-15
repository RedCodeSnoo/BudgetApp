using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une sous-opération en cours de saisie dans le formulaire d'opération (§10) : nom, montant, catégorie.</summary>
public sealed partial class SplitPartRowViewModel : ViewModelBase
{
    private readonly Action<SplitPartRowViewModel> _remove;
    private readonly Action _changed;

    public SplitPartRowViewModel(IReadOnlyList<FilterChoiceViewModel> categoryChoices, Action<SplitPartRowViewModel> remove, Action changed)
    {
        CategoryChoices = categoryChoices;
        _remove = remove;
        _changed = changed;
    }

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> CategoryChoices { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedCategory { get; set; }

    partial void OnAmountTextChanged(string value) => _changed();

    [RelayCommand]
    private void Remove() => _remove(this);
}
