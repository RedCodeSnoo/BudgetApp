using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une entrée de la navigation latérale, liée à la page qu'elle ouvre.</summary>
public partial class NavigationItemViewModel : ViewModelBase
{
    private readonly Action<NavigationItemViewModel> _onSelected;

    public NavigationItemViewModel(string title, string iconKind, ViewModelBase page, Action<NavigationItemViewModel> onSelected)
    {
        Title = title;
        IconKind = iconKind;
        Page = page;
        _onSelected = onSelected;
    }

    public string Title { get; }

    public string IconKind { get; }

    public ViewModelBase Page { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => _onSelected(this);
}
