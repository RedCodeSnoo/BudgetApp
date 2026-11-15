using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une ligne de l'historique d'une enveloppe ; un mouvement manuel peut être supprimé (correction).</summary>
public sealed partial class EnvelopeHistoryItem : ViewModelBase
{
    private readonly Func<EnvelopeHistoryItem, Task> _delete;

    public EnvelopeHistoryItem(EnvelopeHistoryLine line, Func<EnvelopeHistoryItem, Task> delete)
    {
        Line = line;
        _delete = delete;
        DateText = FrenchDate.Format(line.Date);
        AmountText = (line.SignedAmount.Cents > 0 ? "+" : string.Empty) + MoneyFormatter.Format(line.SignedAmount);
    }

    public EnvelopeHistoryLine Line { get; }

    public string DateText { get; }

    public string Label => Line.Label;

    public string AmountText { get; }

    public bool CanDelete => Line.MovementId is not null;

    [RelayCommand]
    private Task Delete() => _delete(this);
}

/// <summary>
/// Une enveloppe de la page Épargne : disponible ou déficit (jamais les deux), objectif et progression, règle de catégorie, actions et historique
/// à la demande. Les montants viennent de <see cref="EnvelopeRules"/> (Core).
/// </summary>
public sealed partial class EnvelopeRowViewModel : ViewModelBase
{
    private readonly Func<EnvelopeRowViewModel, EnvelopeMovementKind, Task> _move;
    private readonly Func<EnvelopeRowViewModel, Task> _edit;
    private readonly Func<EnvelopeRowViewModel, Task> _delete;

    public EnvelopeRowViewModel(
        Envelope envelope,
        EnvelopeStatus status,
        IReadOnlyList<EnvelopeHistoryLine> history,
        string? ruleCategoryName,
        Func<EnvelopeRowViewModel, EnvelopeMovementKind, Task> move,
        Func<EnvelopeRowViewModel, Task> edit,
        Func<EnvelopeRowViewModel, Task> delete,
        Func<EnvelopeHistoryItem, Task> deleteMovement)
    {
        Envelope = envelope;
        Status = status;
        _move = move;
        _edit = edit;
        _delete = delete;

        HasDeficit = status.HasDeficit;
        AmountText = HasDeficit ? MoneyFormatter.Format(status.Deficit) : MoneyFormatter.Format(status.Available);
        AmountCaption = HasDeficit ? "Déficit" : "Disponible";
        DetailText = $"Contributions {MoneyFormatter.Format(status.Contributed)} · retraits {MoneyFormatter.Format(status.Withdrawn)} · dépenses {MoneyFormatter.Format(status.Spent)}";
        if (envelope.Target is { } target)
        {
            var percent = status.ProgressTenths is { } tenths ? PercentFormatter.FormatTenths(tenths) : "—";
            TargetText = $"Objectif {MoneyFormatter.Format(target)} · {percent}"
                + (envelope.TargetDate is { } date ? $" · pour le {FrenchDate.Format(date)}" : string.Empty)
                + (status.TargetReached ? " · objectif atteint" : string.Empty);
            Progress = status.ProgressTenths is { } value ? Math.Clamp(value / 10.0, 0, 100) : 0;
            HasTarget = true;
        }
        else if (envelope.TargetDate is { } date)
        {
            TargetText = $"Pour le {FrenchDate.Format(date)}";
        }

        RuleText = ruleCategoryName is null ? string.Empty : $"Proposée pour les nouvelles dépenses « {ruleCategoryName} »";
        History = history.Select(line => new EnvelopeHistoryItem(line, deleteMovement)).ToList();
    }

    public Envelope Envelope { get; }

    public EnvelopeStatus Status { get; }

    public string Name => Envelope.Name;

    public bool HasDeficit { get; }

    public string AmountText { get; }

    public string AmountCaption { get; }

    public string DetailText { get; }

    public string TargetText { get; } = string.Empty;

    public bool HasTargetText => TargetText.Length > 0;

    public bool HasTarget { get; }

    public double Progress { get; }

    public string RuleText { get; }

    public bool HasRule => RuleText.Length > 0;

    public IReadOnlyList<EnvelopeHistoryItem> History { get; }

    public bool HasHistory => History.Count > 0;

    public bool CanWithdraw => Status.Available.Cents > 0;

    public string EditLabel => $"Modifier l'enveloppe « {Name} »";

    public string DeleteLabel => $"Supprimer l'enveloppe « {Name} »";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public string DetailsButtonText => IsExpanded ? "Masquer" : "Historique";

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(DetailsButtonText));

    [RelayCommand]
    private void ToggleDetails() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private Task Contribute() => _move(this, EnvelopeMovementKind.Contribution);

    [RelayCommand]
    private Task Withdraw() => _move(this, EnvelopeMovementKind.Withdrawal);

    [RelayCommand]
    private Task Edit() => _edit(this);

    [RelayCommand]
    private Task Delete() => _delete(this);
}
