using System;
using BudgetApp.Core.Accounts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Confirmation renforcée de la suppression d'un compte (§7.4, version 2.7) : l'utilisateur doit saisir le nom du compte.
/// Le bouton « Supprimer » reste désactivé tant que la saisie ne correspond pas ; la comparaison est celle de <c>Core</c>
/// (<see cref="AccountDeletionConfirmation.Matches"/>) : aucune règle n'est recopiée ici.
/// La touche Entrée déclenche « Annuler », jamais la suppression.
/// </summary>
public partial class DeletionConfirmationViewModel : ViewModelBase
{
    private readonly string _expectedName;
    private readonly Action<bool> _close;

    public DeletionConfirmationViewModel(string title, string message, string expectedName, string confirmLabel, string cancelLabel, Action<bool> close)
    {
        ArgumentNullException.ThrowIfNull(expectedName);

        Title = title;
        Message = message;
        _expectedName = expectedName;
        ConfirmLabel = confirmLabel;
        CancelLabel = cancelLabel;
        _close = close;
    }

    public string Title { get; }

    public string Message { get; }

    public string ConfirmLabel { get; }

    public string CancelLabel { get; }

    /// <summary>Texte invitant à saisir le nom du compte, par exemple « Saisissez le nom du compte pour confirmer : Livret A ».</summary>
    public string Prompt => "Pour confirmer, saisissez le nom du compte : " + _expectedName;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string TypedName { get; set; } = string.Empty;

    private bool CanConfirm() => AccountDeletionConfirmation.Matches(_expectedName, TypedName);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm() => _close(true);

    [RelayCommand]
    private void Cancel() => _close(false);
}
