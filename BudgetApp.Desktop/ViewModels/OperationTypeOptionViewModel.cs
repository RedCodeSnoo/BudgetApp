using System;
using BudgetApp.Core.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un choix de type du formulaire d'opération (« Dépense » ou « Revenu »). Le type vient de <c>OperationType</c> (Core).</summary>
public partial class OperationTypeOptionViewModel : ViewModelBase
{
    private readonly Action<OperationTypeOptionViewModel> _onSelected;

    public OperationTypeOptionViewModel(OperationType type, string label, Action<OperationTypeOptionViewModel> onSelected)
    {
        Type = type;
        Label = label;
        _onSelected = onSelected;
    }

    public OperationType Type { get; }

    public string Label { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => _onSelected(this);
}
