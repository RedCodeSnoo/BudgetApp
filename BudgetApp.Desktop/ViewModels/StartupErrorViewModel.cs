using System;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Contenu de la fenêtre d'erreur de démarrage. Il ne fait que présenter ce qu'on lui donne et fermer la fenêtre.</summary>
public partial class StartupErrorViewModel : ViewModelBase
{
    private readonly Action _quit;

    public StartupErrorViewModel(string title, string message, string details, Action quit)
    {
        Title = title;
        Message = message;
        Details = details;
        _quit = quit;
    }

    public string Title { get; }

    public string Message { get; }

    public string Details { get; }

    [RelayCommand]
    private void Quit() => _quit();
}
