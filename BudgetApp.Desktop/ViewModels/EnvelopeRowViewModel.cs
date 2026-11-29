using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Desktop.Controls.Charts;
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
/// Un projet de la page Épargne (refonte des enveloppes du 2026-11-29) : argent mis de côté ou déficit (jamais les deux), compte, objectif et
/// progression, rythme (combien mettre de côté par mois, date d'atteinte au rythme actuel), règle de catégorie, actions, historique et courbe à la
/// demande. Les montants viennent de <see cref="EnvelopeRules"/> et <see cref="ProjectRules"/> (Core).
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
        Func<EnvelopeHistoryItem, Task> deleteMovement,
        ProjectPace? pace = null,
        IReadOnlyList<ProjectPoint>? evolution = null,
        string? accountName = null)
    {
        Envelope = envelope;
        Status = status;
        _move = move;
        _edit = edit;
        _delete = delete;

        HasDeficit = status.HasDeficit;
        AmountText = HasDeficit ? MoneyFormatter.Format(status.Deficit) : MoneyFormatter.Format(status.Available);
        AmountCaption = HasDeficit ? "Déficit" : "Mis de côté";
        DetailText = $"Mis de côté {MoneyFormatter.Format(status.Contributed)} · libéré {MoneyFormatter.Format(status.Withdrawn)} · dépensé {MoneyFormatter.Format(status.Spent)}";
        AccountText = accountName is null ? "Aucun compte : choisissez-en un avec le bouton Modifier" : "Sur « " + accountName + " »";
        HasNoAccount = accountName is null;
        PaceText = DescribePace(envelope, status, pace);
        var points = evolution ?? [];
        EvolutionLabels = points.Select(p => FrenchDate.Format(p.Date)).ToList();
        EvolutionSeries = points.Count < 2
            ? []
            : [new ChartSeries("Mis de côté", "IncomeBrush", points.Select(p => (double?)p.Balance.Cents / 100).ToList(),
                points.Select(p => MoneyFormatter.Format(p.Balance)).ToList(), Area: true)];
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

        RuleText = ruleCategoryName is null ? string.Empty : $"Proposé pour les nouvelles dépenses « {ruleCategoryName} »";
        History = history.Select(line => new EnvelopeHistoryItem(line, deleteMovement)).ToList();
    }

    /// <summary>« Mettez 50,00 € par mois… », « Au rythme actuel (120,00 € par mois), objectif atteint en mai 2027 »…</summary>
    private static string DescribePace(Envelope envelope, EnvelopeStatus status, ProjectPace? pace)
    {
        if (pace is null || envelope.Target is null || status.TargetReached)
            return string.Empty;
        var parts = new List<string>();
        if (pace.Overdue)
            parts.Add("La date visée est passée sans que l'objectif soit atteint.");
        else if (pace.MonthlyNeeded is { } monthly && envelope.TargetDate is { } date)
            parts.Add($"Mettez {MoneyFormatter.Format(monthly)} de côté par mois pour l'atteindre le {FrenchDate.Format(date)}.");
        if (pace.ProjectedDate is { } projected)
            parts.Add($"Au rythme des trois derniers mois ({MoneyFormatter.Format(pace.AverageMonthlySaved)} par mois), objectif atteint en {FrenchDate.MonthYearTitle(projected).ToLowerInvariant()}.");
        else if (!pace.Overdue)
            parts.Add("Rien n'a été mis de côté ces trois derniers mois.");
        return string.Join(" ", parts);
    }

    public Envelope Envelope { get; }

    public string AccountText { get; }

    public bool HasNoAccount { get; }

    public string PaceText { get; }

    public bool HasPace => PaceText.Length > 0;

    public IReadOnlyList<string> EvolutionLabels { get; }

    public IReadOnlyList<ChartSeries> EvolutionSeries { get; }

    public bool HasEvolution => EvolutionSeries.Count > 0;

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

    public string EditLabel => $"Modifier le projet « {Name} »";

    public string DeleteLabel => $"Supprimer le projet « {Name} »";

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
