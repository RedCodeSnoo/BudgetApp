using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une pastille de couleur du formulaire de compte. La clé vient de <c>AccountColors</c> (Core) ; le nom est celui affiché à l'utilisateur.</summary>
public partial class ColorOptionViewModel : ViewModelBase
{
    private readonly Action<ColorOptionViewModel> _onSelected;

    public ColorOptionViewModel(string colorKey, string label, Action<ColorOptionViewModel> onSelected)
    {
        ColorKey = colorKey;
        Label = label;
        _onSelected = onSelected;
    }

    public string ColorKey { get; }

    public string Label { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => _onSelected(this);
}
