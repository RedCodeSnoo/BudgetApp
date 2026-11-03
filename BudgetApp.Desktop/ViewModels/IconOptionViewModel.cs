using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un choix d'icône du formulaire de compte. La clé vient de <c>AccountIcons</c> (Core) ; une clé absente désigne « Aucune icône ».</summary>
public partial class IconOptionViewModel : ViewModelBase
{
    private readonly Action<IconOptionViewModel> _onSelected;

    public IconOptionViewModel(string? iconKey, string label, Action<IconOptionViewModel> onSelected)
    {
        IconKey = iconKey;
        Label = label;
        _onSelected = onSelected;
    }

    public string? IconKey { get; }

    public string Label { get; }

    public bool HasIcon => IconKey is not null;

    public bool HasNoIcon => IconKey is null;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => _onSelected(this);
}
