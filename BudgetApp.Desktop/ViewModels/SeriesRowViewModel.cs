using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une ligne de l'historique ou des prochaines occurrences d'une série.</summary>
public sealed record SeriesOccurrenceItem(string DateText, string Text);

/// <summary>
/// Une série de la page « Opérations récurrentes » : description, montant signé, comptes, périodicité, état écrit, prochaine occurrence, et
/// les actions permises par l'état (modifier, suspendre ou reprendre, arrêter ou réactiver, supprimer). Les détails (prochaines occurrences,
/// historique des opérations créées) s'affichent à la demande. Présentation seulement : les dates viennent de <see cref="SeriesRules"/>.
/// </summary>
public sealed partial class SeriesRowViewModel : ViewModelBase
{
    private const int UpcomingShown = 5;

    private readonly Func<SeriesRowViewModel, Task> _edit;
    private readonly Func<SeriesRowViewModel, SeriesState, Task> _changeState;
    private readonly Func<SeriesRowViewModel, Task> _delete;
    private readonly Func<SeriesRowViewModel, IReadOnlyList<SeriesOccurrenceItem>> _history;

    public SeriesRowViewModel(
        Series series,
        DateOnly today,
        bool accountArchived,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames,
        Func<SeriesRowViewModel, Task> edit,
        Func<SeriesRowViewModel, SeriesState, Task> changeState,
        Func<SeriesRowViewModel, Task> delete,
        Func<SeriesRowViewModel, IReadOnlyList<SeriesOccurrenceItem>> history,
        CategoryLook? look = null)
    {
        Series = series;
        AvatarColorKey = look?.ColorKey ?? "gray";
        AvatarIcon = look?.IconKind ?? "repeat";
        _edit = edit;
        _changeState = changeState;
        _delete = delete;
        _history = history;

        string Name(long id) => accountNames.TryGetValue(id, out var name) ? name : "Compte inconnu";
        Description = series.Description;
        AmountText = series.Type switch
        {
            OperationType.Income => "+" + MoneyFormatter.Format(series.Amount),
            OperationType.Expense => "−" + MoneyFormatter.Format(series.Amount),
            _ => MoneyFormatter.Format(series.Amount),
        };
        IsIncome = series.Type == OperationType.Income;
        var accounts = series.DestinationAccountId is { } destination ? $"{Name(series.AccountId)} → {Name(destination)}" : Name(series.AccountId);
        var kind = series.Type switch { OperationType.Income => "Revenu", OperationType.Transfer => "Virement", _ => "Dépense" };
        var category = series.CategoryId is { } c && categoryNames.TryGetValue(c, out var categoryName) ? " · " + categoryName : string.Empty;
        Detail = $"{kind} · {accounts}{category}";
        RecurrenceText = SeriesSchedule.Describe(series.Recurrence) + (series.EndDate is { } end ? $", jusqu'au {FrenchDate.Format(end)}" : string.Empty);

        var next = SeriesRules.Next(series, today, accountArchived);
        var finished = series.State == SeriesState.Active && !accountArchived && next is null && series.EndDate is { } e && e <= today;
        StateText = SeriesMessages.StateText(series with { AutoSuspended = series.AutoSuspended || accountArchived }, finished);
        IsActive = StateText == "Active";
        NextText = next is { } date ? "Prochaine : " + FrenchDate.Format(date) : "Aucune occurrence à venir";

        // Une série terminée (date de fin passée) n'a plus rien à suspendre ni à arrêter (correction du 2026-11-29) : seuls la modification
        // (pour prolonger la date de fin), l'historique et la suppression restent proposés.
        IsFinished = finished;
        CanSuspend = series.State == SeriesState.Active && !finished;
        CanResume = series.State == SeriesState.Suspended;
        CanStop = series.State is SeriesState.Active or SeriesState.Suspended && !finished;
        CanReactivate = series.State == SeriesState.Stopped;

        Upcoming = SeriesRules.NextOccurrences(series, today, UpcomingShown, accountArchived)
            .Select(d => new SeriesOccurrenceItem(FrenchDate.Format(d), "Prévue"))
            .ToList();
    }

    public Series Series { get; }

    public string AvatarColorKey { get; }

    public string AvatarIcon { get; }

    public string Description { get; }

    public string AmountText { get; }

    public bool IsIncome { get; }

    public string Detail { get; }

    public string RecurrenceText { get; }

    public string StateText { get; }

    public bool IsActive { get; }

    public string NextText { get; }

    /// <summary>Série active dont la date de fin est passée : rangée dans la section « Séries terminées ».</summary>
    public bool IsFinished { get; }

    public bool CanSuspend { get; }

    public bool CanResume { get; }

    public bool CanStop { get; }

    public bool CanReactivate { get; }

    public IReadOnlyList<SeriesOccurrenceItem> Upcoming { get; }

    public bool HasUpcoming => Upcoming.Count > 0;

    public string EditLabel => $"Modifier « {Description} »";

    public string DeleteLabel => $"Supprimer « {Description} »";

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<SeriesOccurrenceItem> History { get; set; } = [];

    [ObservableProperty]
    public partial bool HasHistory { get; set; }

    public string DetailsButtonText => IsExpanded ? "Masquer" : "Détails";

    partial void OnIsExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(DetailsButtonText));
        if (value)
        {
            History = _history(this);
            HasHistory = History.Count > 0;
        }
    }

    [RelayCommand]
    private void ToggleDetails() => IsExpanded = !IsExpanded;

    [RelayCommand]
    private Task Edit() => _edit(this);

    [RelayCommand]
    private Task Suspend() => _changeState(this, SeriesState.Suspended);

    [RelayCommand]
    private Task Resume() => _changeState(this, SeriesState.Active);

    [RelayCommand]
    private Task Stop() => _changeState(this, SeriesState.Stopped);

    [RelayCommand]
    private Task Reactivate() => _changeState(this, SeriesState.Active);

    [RelayCommand]
    private Task Delete() => _delete(this);
}
