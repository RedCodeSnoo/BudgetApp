using System.Collections.Generic;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un groupe d'entrées de navigation (par exemple « Principal »).</summary>
public class NavigationGroupViewModel : ViewModelBase
{
    public NavigationGroupViewModel(string title, IReadOnlyList<NavigationItemViewModel> items)
    {
        Title = title;
        Items = items;
    }

    public string Title { get; }

    public IReadOnlyList<NavigationItemViewModel> Items { get; }
}
