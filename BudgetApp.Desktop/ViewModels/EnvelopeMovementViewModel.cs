using System;
using System.IO;
using System.Threading.Tasks;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Envelopes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Fenêtre d'une contribution ou d'un retrait d'enveloppe (§7.5), daté du jour. Un retrait ne dépasse jamais le disponible (décision D12.6) ;
/// une contribution comble d'abord un déficit. Aucun argent ne bouge entre les comptes réels.
/// </summary>
public partial class EnvelopeMovementViewModel : ViewModelBase
{
    private readonly EnvelopeRepository _repository;
    private readonly long _envelopeId;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;

    public EnvelopeMovementViewModel(
        EnvelopeRepository repository,
        Envelope envelope,
        EnvelopeStatus status,
        EnvelopeMovementKind kind,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage)
    {
        _repository = repository;
        _envelopeId = envelope.Id;
        Kind = kind;
        _today = today;
        _showMessage = showMessage;
        Title = (kind == EnvelopeMovementKind.Contribution ? "Contribuer à « " : "Retirer de « ") + envelope.Name + " »";
        StatusText = status.HasDeficit
            ? $"Déficit actuel : {MoneyFormatter.Format(status.Deficit)}. Une contribution le comble d'abord."
            : $"Disponible actuel : {MoneyFormatter.Format(status.Available)}.";
    }

    public event Action<bool>? CloseRequested;

    public EnvelopeMovementKind Kind { get; }

    public string Title { get; }

    public string StatusText { get; }

    public string Explanation => Kind == EnvelopeMovementKind.Contribution
        ? "La somme est réservée dans l'enveloppe ; elle reste sur vos comptes réels."
        : "La somme n'est plus réservée ; elle reste sur vos comptes réels.";

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAmountError))]
    public partial string AmountError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoteError))]
    public partial string NoteError { get; set; } = string.Empty;

    public bool HasAmountError => AmountError.Length > 0;

    public bool HasNoteError => NoteError.Length > 0;

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        AmountError = NoteError = string.Empty;
        var amount = MoneyParser.Parse(AmountText);
        if (!amount.IsSuccess)
        {
            AmountError = AccountMessages.For(amount.Error!.Value);
            return;
        }

        EnvelopeSaveResult result;
        try
        {
            result = _repository.AddMovement(_envelopeId, Kind, amount.Value, Note, _today());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Mouvement non enregistré", "Le mouvement n'a pas pu être enregistré. Rien n'a été modifié.");
            return;
        }

        if (result.IsSaved)
        {
            CloseRequested?.Invoke(true);
            return;
        }

        if (result.Status == EnvelopeSaveStatus.NotFound)
        {
            await _showMessage("Enveloppe introuvable", "Cette enveloppe n'existe plus. La liste a été actualisée.");
            CloseRequested?.Invoke(true);
            return;
        }

        foreach (var error in result.Errors)
        {
            switch (error)
            {
                case EnvelopeError.AmountNotPositive:
                    AmountError = "Le montant doit être supérieur à zéro.";
                    break;
                case EnvelopeError.WithdrawalExceedsAvailable:
                    AmountError = "Un retrait ne peut pas dépasser le disponible de l'enveloppe.";
                    break;
                case EnvelopeError.NoteInvalid:
                    NoteError = "La note est trop longue ou contient des caractères non autorisés.";
                    break;
            }
        }
    }
}
