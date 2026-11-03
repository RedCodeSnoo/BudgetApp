using System;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Contenu d'une fenêtre de confirmation (archiver, réactiver…) ou d'un simple message (sans bouton « Annuler »).
/// Il ne fait que présenter et transmettre la réponse : <c>true</c> si l'utilisateur confirme, <c>false</c> sinon.
/// Annuler, fermer la fenêtre ou appuyer sur Échap donnent <c>false</c> et ne déclenchent aucune action.
/// </summary>
public partial class ConfirmationViewModel : ViewModelBase
{
    private readonly Action<bool> _close;

    public ConfirmationViewModel(
        string title,
        string message,
        string confirmLabel,
        string? cancelLabel,
        bool confirmIsDefault,
        bool isDestructive,
        Action<bool> close)
    {
        Title = title;
        Message = message;
        ConfirmLabel = confirmLabel;
        CancelLabel = cancelLabel ?? string.Empty;
        IsCancelVisible = cancelLabel is not null;

        // Sans bouton « Annuler », le bouton de confirmation est forcément celui de la touche Entrée.
        ConfirmIsDefault = confirmIsDefault || !IsCancelVisible;
        IsDestructive = isDestructive;
        _close = close;
    }

    public string Title { get; }

    public string Message { get; }

    public string ConfirmLabel { get; }

    public string CancelLabel { get; }

    public bool IsCancelVisible { get; }

    /// <summary>Vrai si la touche Entrée déclenche la confirmation ; faux si elle déclenche « Annuler ».</summary>
    public bool ConfirmIsDefault { get; }

    public bool CancelIsDefault => !ConfirmIsDefault;

    /// <summary>Vrai si la confirmation détruit ou retire quelque chose : le bouton est alors présenté en rouge.</summary>
    public bool IsDestructive { get; }

    [RelayCommand]
    private void Confirm() => _close(true);

    [RelayCommand]
    private void Cancel() => _close(false);
}
