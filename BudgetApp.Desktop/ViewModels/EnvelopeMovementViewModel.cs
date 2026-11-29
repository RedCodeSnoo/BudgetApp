using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Envelopes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Fenêtre « Mettre de côté » ou « Libérer » d'un projet (refonte des enveloppes du 2026-11-29), datée du jour. Mettre de côté peut s'accompagner
/// d'un vrai virement vers le compte du projet (choix proposé par défaut depuis un compte courant), ou réserver de l'argent déjà présent sur ce
/// compte. Libérer ne dépasse jamais l'argent mis de côté (décision D12.6) et ne déplace aucun argent.
/// </summary>
public partial class EnvelopeMovementViewModel : ViewModelBase
{
    private readonly EnvelopeRepository _repository;
    private readonly long _envelopeId;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Money? _free;

    public EnvelopeMovementViewModel(
        EnvelopeRepository repository,
        Envelope envelope,
        EnvelopeStatus status,
        EnvelopeMovementKind kind,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage,
        IReadOnlyList<Account>? accounts = null,
        IReadOnlySet<long>? savingsAccountIds = null,
        AccountReservation? reservation = null)
    {
        _repository = repository;
        _envelopeId = envelope.Id;
        Kind = kind;
        _today = today;
        _showMessage = showMessage;
        _free = reservation?.Free;
        Title = (kind == EnvelopeMovementKind.Contribution ? "Mettre de côté pour « " : "Libérer de l'argent de « ") + envelope.Name + " »";
        StatusText = status.HasDeficit
            ? $"Déficit actuel : {MoneyFormatter.Format(status.Deficit)}. Une mise de côté le comble d'abord."
            : $"Déjà mis de côté : {MoneyFormatter.Format(status.Available)}.";

        var all = accounts ?? [];
        var projectAccount = all.FirstOrDefault(a => a.Id == envelope.AccountId);
        ProjectAccountName = projectAccount?.Name ?? string.Empty;
        if (kind == EnvelopeMovementKind.Contribution && projectAccount is not null && projectAccount.State == AccountState.Active)
        {
            var savings = savingsAccountIds ?? new HashSet<long>();
            var sources = all
                .Where(a => a.State == AccountState.Active && a.Id != projectAccount.Id)
                .OrderBy(a => savings.Contains(a.Id) ? 1 : 0)
                .ToList();
            SourceChoices = new[] { FilterChoiceViewModel.All($"Aucun virement : l'argent est déjà sur « {projectAccount.Name} »") }
                .Concat(sources.Select(a => FilterChoiceViewModel.ForId($"Virer depuis « {a.Name} »", a.Id)))
                .ToList();
            // Par défaut, un virement depuis le premier compte qui n'est pas un compte d'épargne (en général le compte courant).
            SelectedSource = SourceChoices.Skip(1).FirstOrDefault(c => c.Id is { } id && !savings.Contains(id)) ?? SourceChoices[0];
        }

        FreeText = reservation is { } r
            ? $"Sur « {ProjectAccountName} » : {MoneyFormatter.Format(r.Balance)}, dont {MoneyFormatter.Format(r.Reserved)} déjà réservés pour des projets ; libre : {MoneyFormatter.Format(r.Free)}."
            : string.Empty;
    }

    public event Action<bool>? CloseRequested;

    public EnvelopeMovementKind Kind { get; }

    public string Title { get; }

    public string StatusText { get; }

    public string ProjectAccountName { get; }

    /// <summary>D'où vient l'argent mis de côté : aucun virement, ou un virement depuis un autre compte actif.</summary>
    public IReadOnlyList<FilterChoiceViewModel> SourceChoices { get; } = [];

    public bool ShowSources => SourceChoices.Count > 1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Explanation), nameof(ShowFreeWarning))]
    public partial FilterChoiceViewModel? SelectedSource { get; set; }

    public string FreeText { get; }

    public bool HasFreeText => FreeText.Length > 0 && Kind == EnvelopeMovementKind.Contribution;

    /// <summary>
    /// Sans virement, réserver plus que ce qui est libre sur le compte n'est pas bloqué, mais l'utilisateur est prévenu (comme un solde négatif).
    /// </summary>
    public bool ShowFreeWarning =>
        Kind == EnvelopeMovementKind.Contribution && SelectedSource?.Id is null && _free is { } free
        && MoneyParser.Parse(AmountText) is { IsSuccess: true } amount && amount.Value.Cents > free.Cents;

    public string Explanation => Kind switch
    {
        EnvelopeMovementKind.Withdrawal => "Cet argent n'est plus réservé pour le projet ; il reste sur le compte, libre pour autre chose.",
        _ when SelectedSource?.Id is not null => $"Un virement de ce montant vers « {ProjectAccountName} » est enregistré aujourd'hui, et l'argent est mis de côté pour le projet.",
        _ when ProjectAccountName.Length > 0 => $"Aucun argent ne bouge : une partie du solde de « {ProjectAccountName} » est réservée pour le projet.",
        _ => "Aucun argent ne bouge : la somme est réservée pour le projet. Choisissez un compte pour ce projet (bouton Modifier) pour suivre où est l'argent.",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFreeWarning))]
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
            result = _repository.AddMovement(_envelopeId, Kind, amount.Value, Note, _today(),
                Kind == EnvelopeMovementKind.Contribution ? SelectedSource?.Id : null);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Non enregistré", "Le mouvement n'a pas pu être enregistré. Rien n'a été modifié.");
            return;
        }

        if (result.IsSaved)
        {
            CloseRequested?.Invoke(true);
            return;
        }

        if (result.Status == EnvelopeSaveStatus.NotFound)
        {
            await _showMessage("Projet introuvable", "Ce projet n'existe plus. La liste a été actualisée.");
            CloseRequested?.Invoke(true);
            return;
        }

        if (result.Status == EnvelopeSaveStatus.TransferRefused)
        {
            AmountError = "Le virement n'a pas pu être enregistré (compte archivé ou montant trop grand). Rien n'a été modifié.";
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
                    AmountError = "Vous ne pouvez pas libérer plus que l'argent mis de côté pour ce projet.";
                    break;
                case EnvelopeError.NoteInvalid:
                    NoteError = "La note est trop longue ou contient des caractères non autorisés.";
                    break;
            }
        }
    }
}
