using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;
using BudgetApp.Infrastructure.Recurrences;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un choix de liste du formulaire de série (périodicité ou unité).</summary>
public sealed record SeriesChoice(string Label, Recurrence? Recurrence, RecurrenceUnit Unit);

/// <summary>
/// Formulaire de création ou de modification d'une série récurrente (§8.5.1) : type (dépense, revenu, virement ; fixé après la création), montant,
/// description, compte(s), catégorie, date de début, date de fin facultative, périodicité (préréglages ou « tous les N jours, semaines, mois ou
/// années ») et note. Les règles viennent de <c>Core</c> (<see cref="SeriesRules"/>) ; le dépôt enregistre et génère les échéances dues.
/// À la création avec une date de début passée, le nombre d'opérations créées tout de suite est annoncé et confirmé avant l'enregistrement.
/// </summary>
public partial class SeriesFormViewModel : ViewModelBase
{
    private readonly SeriesRepository _repository;
    private readonly IReadOnlyList<Category> _categories;
    private readonly Series? _editing;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;
    private OperationType _type;

    public SeriesFormViewModel(
        SeriesRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Category> categories,
        Series? editing,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm)
    {
        _repository = repository;
        _categories = categories;
        _editing = editing;
        _today = today;
        _showMessage = showMessage;
        _confirm = confirm;

        AccountChoices = accounts
            .Where(account => account.State == AccountState.Active)
            .Select(account => FilterChoiceViewModel.ForId(account.Name, account.Id))
            .ToList();

        var options = new List<OperationTypeOptionViewModel>();
        if (editing is null)
        {
            options.Add(new OperationTypeOptionViewModel(OperationType.Expense, "Dépense", SelectType));
            options.Add(new OperationTypeOptionViewModel(OperationType.Income, "Revenu", SelectType));
            if (AccountChoices.Count >= 2)
                options.Add(new OperationTypeOptionViewModel(OperationType.Transfer, "Virement", SelectType));
        }

        TypeOptions = options;
        PresetChoices = SeriesMessages.Presets.Select(p => new SeriesChoice(p.Label, p.Value, p.Value?.Unit ?? RecurrenceUnit.Month)).ToList();
        UnitChoices = SeriesMessages.Units.Select(u => new SeriesChoice(u.Label, null, u.Unit)).ToList();

        if (editing is null)
        {
            Title = "Nouvelle opération récurrente";
            _type = OperationType.Expense;
            StartDateText = FrenchDate.Format(today());
            SelectedAccount = AccountChoices.FirstOrDefault();
            SelectedDestination = AccountChoices.Count > 1 ? AccountChoices[1] : null;
            SelectedPreset = PresetChoices[0];
            SelectedUnit = UnitChoices.First(u => u.Unit == RecurrenceUnit.Month);
        }
        else
        {
            Title = "Modifier l'opération récurrente";
            _type = editing.Type;
            AmountText = MoneyFormatter.Format(editing.Amount);
            Description = editing.Description;
            Note = editing.Note ?? string.Empty;
            StartDateText = FrenchDate.Format(editing.StartDate);
            EndDateText = editing.EndDate is { } end ? FrenchDate.Format(end) : string.Empty;
            SelectedAccount = AccountChoices.FirstOrDefault(choice => choice.Id == editing.AccountId);
            SelectedDestination = AccountChoices.FirstOrDefault(choice => choice.Id == editing.DestinationAccountId);
            SelectedPreset = PresetChoices.FirstOrDefault(p => p.Recurrence == editing.Recurrence) ?? PresetChoices[^1];
            SelectedUnit = UnitChoices.First(u => u.Unit == editing.Recurrence.Unit);
            IntervalText = editing.Recurrence.Interval.ToString(CultureInfo.InvariantCulture);
        }

        foreach (var option in TypeOptions)
            option.IsSelected = option.Type == _type;

        CategoryChoices = BuildCategoryChoices();
        SelectedCategory = CategoryChoices.FirstOrDefault(choice => choice.Id is not null && choice.Id == editing?.CategoryId) ?? CategoryChoices[0];
    }

    /// <summary>Demande la fermeture de la fenêtre : <c>true</c> si quelque chose a été enregistré.</summary>
    public event Action<bool>? CloseRequested;

    public string Title { get; }

    public bool IsEditing => _editing is not null;

    public string EditNotice => SeriesMessages.EditNotice;

    public IReadOnlyList<OperationTypeOptionViewModel> TypeOptions { get; }

    public bool ShowTypeChoice => TypeOptions.Count > 0;

    public IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; }

    public IReadOnlyList<SeriesChoice> PresetChoices { get; }

    public IReadOnlyList<SeriesChoice> UnitChoices { get; }

    public bool IsTransfer => _type == OperationType.Transfer;

    public bool ShowCategory => !IsTransfer;

    public string AccountLabel => IsTransfer ? "Compte source" : "Compte";

    /// <summary>Le type, en clair, quand il ne se choisit plus (modification).</summary>
    public string TypeText => _type switch
    {
        OperationType.Income => "Revenu",
        OperationType.Transfer => "Virement",
        _ => "Dépense",
    };

    public bool IsCustom => SelectedPreset?.Recurrence is null;

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> CategoryChoices { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedDestination { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedCategory { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    public partial SeriesChoice? SelectedPreset { get; set; }

    [ObservableProperty]
    public partial SeriesChoice? SelectedUnit { get; set; }

    [ObservableProperty]
    public partial string IntervalText { get; set; } = "1";

    [ObservableProperty]
    public partial string StartDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EndDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStartDateError))]
    public partial string StartDateError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEndDateError))]
    public partial string EndDateError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIntervalError))]
    public partial string IntervalError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAmountError))]
    public partial string AmountError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescriptionError))]
    public partial string DescriptionError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountError))]
    public partial string AccountError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDestinationError))]
    public partial string DestinationError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCategoryError))]
    public partial string CategoryError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoteError))]
    public partial string NoteError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGeneralError))]
    public partial string GeneralError { get; set; } = string.Empty;

    public bool HasStartDateError => StartDateError.Length > 0;

    public bool HasEndDateError => EndDateError.Length > 0;

    public bool HasIntervalError => IntervalError.Length > 0;

    public bool HasAmountError => AmountError.Length > 0;

    public bool HasDescriptionError => DescriptionError.Length > 0;

    public bool HasAccountError => AccountError.Length > 0;

    public bool HasDestinationError => DestinationError.Length > 0;

    public bool HasCategoryError => CategoryError.Length > 0;

    public bool HasNoteError => NoteError.Length > 0;

    public bool HasGeneralError => GeneralError.Length > 0;

    /// <summary>Nombre d'opérations créées par le dernier enregistrement (pour le message de la page).</summary>
    public int GeneratedCount { get; private set; }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        ClearErrors();
        var invalid = false;

        if (!FrenchDate.TryParse(StartDateText, out var start))
        {
            StartDateError = OperationMessages.DateInvalid;
            invalid = true;
        }

        DateOnly? end = null;
        if (!string.IsNullOrWhiteSpace(EndDateText))
        {
            if (FrenchDate.TryParse(EndDateText, out var parsedEnd))
            {
                end = parsedEnd;
            }
            else
            {
                EndDateError = SeriesMessages.EndDateInvalid;
                invalid = true;
            }
        }

        Recurrence? recurrence = SelectedPreset?.Recurrence;
        if (recurrence is null)
        {
            if (int.TryParse(IntervalText?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var interval)
                && SelectedUnit is { } unit
                && new Recurrence(unit.Unit, interval) is { IsValid: true } custom)
            {
                recurrence = custom;
            }
            else
            {
                IntervalError = SeriesMessages.IntervalInvalid;
                invalid = true;
            }
        }

        var amount = MoneyParser.Parse(AmountText);
        if (!amount.IsSuccess)
        {
            AmountError = AccountMessages.For(amount.Error!.Value);
            invalid = true;
        }

        long accountId = 0;
        if (SelectedAccount?.Id is { } source)
        {
            accountId = source;
        }
        else
        {
            AccountError = OperationMessages.AccountRequired;
            invalid = true;
        }

        long? destinationId = null;
        if (IsTransfer)
        {
            if (SelectedDestination?.Id is { } destination)
            {
                destinationId = destination;
            }
            else
            {
                DestinationError = OperationMessages.DestinationRequired;
                invalid = true;
            }
        }

        if (invalid)
            return;

        var input = new SeriesInput(
            _type, Description, amount.Value, accountId, destinationId, ShowCategory ? SelectedCategory?.Id : null, Note, start, end, recurrence!);
        var today = _today();

        if (_editing is null)
        {
            var retroactive = SeriesRules.RetroactiveCount(input, today);
            if (retroactive > 0 && SeriesRules.Validate(input, new OperationContext(today, AllActive(), CategoryKinds())).IsValid
                && !await _confirm(SeriesMessages.GeneratedTitle, SeriesMessages.RetroactiveConfirmation(retroactive, FrenchDate.Format(start))))
            {
                return;
            }
        }

        SeriesSaveResult result;
        try
        {
            result = _editing is null ? _repository.Create(input, today) : _repository.Update(_editing.Id, input, today);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Opération récurrente non enregistrée", SeriesMessages.StorageError);
            return;
        }

        switch (result.Status)
        {
            case SeriesSaveStatus.Saved:
                GeneratedCount = result.GeneratedCount;
                CloseRequested?.Invoke(true);
                break;
            case SeriesSaveStatus.Invalid:
                ShowErrors(result.OperationErrors, result.SeriesErrors);
                break;
            case SeriesSaveStatus.NotFound:
                await _showMessage("Opération récurrente introuvable", "Cette opération récurrente n'existe plus. La liste a été actualisée.");
                CloseRequested?.Invoke(true);
                break;
            default:
                GeneralError = "Cette opération récurrente ne peut pas être enregistrée.";
                break;
        }
    }

    // Seuls les comptes actifs sont proposés : pour l'annonce rétroactive, ils sont tous actifs ; le dépôt revalide de toute façon.
    private Dictionary<long, AccountState> AllActive() =>
        AccountChoices.Where(c => c.Id is not null).ToDictionary(c => c.Id!.Value, _ => AccountState.Active);

    private Dictionary<long, CategoryKind> CategoryKinds() => _categories.ToDictionary(c => c.Id, c => c.Kind);

    private void SelectType(OperationTypeOptionViewModel option)
    {
        if (_type == option.Type)
            return;

        _type = option.Type;
        foreach (var type in TypeOptions)
            type.IsSelected = ReferenceEquals(type, option);

        OnPropertyChanged(nameof(IsTransfer));
        OnPropertyChanged(nameof(ShowCategory));
        OnPropertyChanged(nameof(AccountLabel));
        OnPropertyChanged(nameof(TypeText));
        CategoryChoices = BuildCategoryChoices();
        SelectedCategory = CategoryChoices[0];
        CategoryError = string.Empty;
        DestinationError = string.Empty;
    }

    private IReadOnlyList<FilterChoiceViewModel> BuildCategoryChoices() =>
        new[] { FilterChoiceViewModel.All("Aucune") }
            .Concat(OperationCategoryChoices.For(_type, _categories, _editing?.CategoryId)
                .Select(category => FilterChoiceViewModel.ForId(
                    category.State == CategoryState.Inactive ? category.Name + " (inactive)" : category.Name, category.Id)))
            .ToList();

    private void ClearErrors()
    {
        StartDateError = string.Empty;
        EndDateError = string.Empty;
        IntervalError = string.Empty;
        AmountError = string.Empty;
        DescriptionError = string.Empty;
        AccountError = string.Empty;
        DestinationError = string.Empty;
        CategoryError = string.Empty;
        NoteError = string.Empty;
        GeneralError = string.Empty;
    }

    private void ShowErrors(IEnumerable<OperationError> errors, IEnumerable<SeriesError> seriesErrors)
    {
        foreach (var error in seriesErrors)
        {
            switch (error)
            {
                case SeriesError.EndBeforeStart:
                    EndDateError = SeriesMessages.EndBeforeStart;
                    break;
                case SeriesError.RecurrenceInvalid:
                    IntervalError = SeriesMessages.IntervalInvalid;
                    break;
                default:
                    GeneralError = "Ce type d'opération ne peut pas être récurrent.";
                    break;
            }
        }

        foreach (var error in errors)
        {
            switch (error)
            {
                case OperationError.DescriptionInvalidText:
                case OperationError.DescriptionHasControlCharacter:
                case OperationError.DescriptionEmpty:
                case OperationError.DescriptionTooLong:
                    DescriptionError = OperationMessages.ForDescription(error);
                    break;
                case OperationError.NoteInvalidText:
                case OperationError.NoteHasForbiddenCharacter:
                case OperationError.NoteTooLong:
                    NoteError = OperationMessages.ForNote(error);
                    break;
                case OperationError.AmountNotPositive:
                    AmountError = OperationMessages.ForAmount(error);
                    break;
                case OperationError.AccountMissing:
                case OperationError.AccountArchived:
                    AccountError = OperationMessages.ForAccount(error);
                    break;
                case OperationError.DestinationRequired:
                case OperationError.DestinationMissing:
                case OperationError.DestinationArchived:
                case OperationError.SameAccount:
                    DestinationError = OperationMessages.ForDestination(error);
                    break;
                case OperationError.CategoryMissing:
                case OperationError.CategoryKindMismatch:
                case OperationError.CategoryNotAllowed:
                    CategoryError = OperationMessages.ForCategory(error);
                    break;
                default:
                    GeneralError = "La saisie n'est pas valide.";
                    break;
            }
        }
    }
}
