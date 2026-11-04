using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Formulaire de création ou de modification d'une dépense, d'un revenu ou d'un virement : type, date, montant, description, compte (source et
/// destinataire pour un virement), catégorie (sauf virement) et note. Il lit les saisies, les convertit (date et montant au format français),
/// appelle les règles de <c>Core</c> et le dépôt, puis affiche les refus en français sous le champ concerné. Aucune règle n'est écrite ici.
/// Un refus n'écrit rien ; une panne de stockage est annoncée et ne modifie rien. Le passage entre dépense et revenu retire une catégorie devenue
/// incompatible, avec un message avant l'enregistrement. Pour un virement conservé après la suppression d'un compte, seuls la date, le montant,
/// la description et la note se modifient (version 2.10) ; les comptes sont affichés sans pouvoir être changés.
/// </summary>
public partial class OperationFormViewModel : ViewModelBase
{
    private readonly OperationRepository _repository;
    private readonly IReadOnlyList<Category> _categories;
    private readonly Operation? _editing;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private OperationType _type;

    private OperationFormViewModel(
        OperationRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Category> categories,
        Operation? editing,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage)
    {
        _repository = repository;
        _categories = categories;
        _editing = editing;
        _today = today;
        _showMessage = showMessage;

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
            else
                TransferHint = OperationMessages.TransferNeedsTwoAccounts;
        }
        else if (editing.Type is OperationType.Expense or OperationType.Income)
        {
            options.Add(new OperationTypeOptionViewModel(OperationType.Expense, "Dépense", SelectType));
            options.Add(new OperationTypeOptionViewModel(OperationType.Income, "Revenu", SelectType));
        }

        TypeOptions = options;

        if (editing is null)
        {
            Title = "Nouvelle opération";
            _type = OperationType.Expense;
            DateText = FrenchDate.Format(today());
            SelectedAccount = AccountChoices.FirstOrDefault();
            SelectedDestination = AccountChoices.Count > 1 ? AccountChoices[1] : null;
        }
        else
        {
            _type = editing.Type;
            IsKept = editing.Type == OperationType.Transfer && editing.DeletedMark != DeletedAccountMark.None;
            Title = editing.Type == OperationType.Transfer ? "Modifier le virement" : "Modifier l'opération";
            DateText = FrenchDate.Format(editing.Date);
            AmountText = MoneyFormatter.Format(editing.Amount);
            Description = editing.Description;
            Note = editing.Note ?? string.Empty;
            SelectedAccount = AccountChoices.FirstOrDefault(choice => choice.Id == editing.AccountId);
            SelectedDestination = AccountChoices.FirstOrDefault(choice => choice.Id == editing.DestinationAccountId);
            if (IsKept)
            {
                KeptNotice = OperationMessages.KeptTransferNotice(editing.DeletedMark);
                KeptAccountsText = BuildKeptAccountsText(editing, accounts);
            }
        }

        foreach (var option in TypeOptions)
            option.IsSelected = option.Type == _type;

        CategoryChoices = BuildCategoryChoices();
        SelectedCategory = CategoryChoices.FirstOrDefault(choice => choice.Id is not null && choice.Id == editing?.CategoryId) ?? CategoryChoices[0];
        UpdatePlannedNotice();
    }

    /// <summary>Demande la fermeture de la fenêtre : <c>true</c> si quelque chose a été enregistré, <c>false</c> sinon.</summary>
    public event Action<bool>? CloseRequested;

    public static OperationFormViewModel ForCreate(
        OperationRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Category> categories,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage) =>
        new(repository, accounts, categories, null, today, showMessage);

    /// <exception cref="ArgumentException">L'opération est un ajustement : ce formulaire ne le modifie pas (sous-étape 7.7).</exception>
    public static OperationFormViewModel ForEdit(
        OperationRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Category> categories,
        Operation operation,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (operation.Type is not (OperationType.Expense or OperationType.Income or OperationType.Transfer))
            throw new ArgumentException("Ce formulaire ne modifie pas les ajustements.", nameof(operation));
        return new(repository, accounts, categories, operation, today, showMessage);
    }

    public string Title { get; }

    public IReadOnlyList<OperationTypeOptionViewModel> TypeOptions { get; }

    public IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; }

    /// <summary>Virement conservé après la suppression d'un compte : seuls la date, le montant, la description et la note sont modifiables.</summary>
    public bool IsKept { get; }

    /// <summary>Explique pourquoi les comptes d'un virement conservé ne se modifient pas.</summary>
    public string KeptNotice { get; } = string.Empty;

    /// <summary>Les comptes d'un virement conservé, en lecture seule (« Compte d'origine supprimé → Livret A »).</summary>
    public string KeptAccountsText { get; } = string.Empty;

    /// <summary>Indique, à la création, qu'un virement demande deux comptes actifs ; vide sinon.</summary>
    public string TransferHint { get; } = string.Empty;

    public bool HasTransferHint => TransferHint.Length > 0;

    /// <summary>Les boutons de type sont proposés (création, dépense ou revenu) ; ils sont absents pour un virement modifié.</summary>
    public bool ShowTypeChoice => TypeOptions.Count > 0;

    public bool IsTransfer => _type == OperationType.Transfer;

    public bool ShowCategory => !IsTransfer;

    public bool ShowDestination => IsTransfer && !IsKept;

    public bool ShowAccounts => !IsKept;

    public string AccountLabel => IsTransfer ? "Compte source" : "Compte";

    [ObservableProperty]
    public partial IReadOnlyList<FilterChoiceViewModel> CategoryChoices { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedDestination { get; set; }

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedCategory { get; set; }

    [ObservableProperty]
    public partial string DateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDateError))]
    public partial string DateError { get; set; } = string.Empty;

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

    /// <summary>Avertit qu'une catégorie a été retirée parce qu'elle ne correspond plus au nouveau type.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCategoryNotice))]
    public partial string CategoryNotice { get; set; } = string.Empty;

    /// <summary>Avertit qu'une date future rend l'opération prévue (elle ne compte pas encore dans les soldes).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlannedNotice))]
    public partial string PlannedNotice { get; set; } = string.Empty;

    public bool HasDateError => DateError.Length > 0;

    public bool HasAmountError => AmountError.Length > 0;

    public bool HasDescriptionError => DescriptionError.Length > 0;

    public bool HasAccountError => AccountError.Length > 0;

    public bool HasDestinationError => DestinationError.Length > 0;

    public bool HasCategoryError => CategoryError.Length > 0;

    public bool HasNoteError => NoteError.Length > 0;

    public bool HasGeneralError => GeneralError.Length > 0;

    public bool HasCategoryNotice => CategoryNotice.Length > 0;

    public bool HasPlannedNotice => PlannedNotice.Length > 0;

    partial void OnDateTextChanged(string value) => UpdatePlannedNotice();

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        ClearErrors();

        var invalid = false;
        if (!FrenchDate.TryParse(DateText, out var date))
        {
            DateError = OperationMessages.DateInvalid;
            invalid = true;
        }

        var amount = MoneyParser.Parse(AmountText);
        if (!amount.IsSuccess)
        {
            AmountError = AccountMessages.For(amount.Error!.Value);
            invalid = true;
        }

        long accountId = 0;
        long? destinationId = null;
        if (!IsKept)
        {
            if (SelectedAccount?.Id is { } source)
            {
                accountId = source;
            }
            else
            {
                AccountError = OperationMessages.AccountRequired;
                invalid = true;
            }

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
        }

        if (invalid)
            return;

        var today = _today();
        OperationSaveResult result;
        try
        {
            if (IsKept)
            {
                result = _repository.UpdateKeptTransfer(_editing!.Id, new KeptTransferInput(date, Description, amount.Value, Note), today);
            }
            else
            {
                var categoryId = IsTransfer ? null : SelectedCategory?.Id;
                var input = new OperationInput(_type, date, Description, amount.Value, accountId, destinationId, categoryId, Note, null, null);
                result = _editing is null
                    ? _repository.CreateOperation(input, today)
                    : _repository.UpdateOperation(_editing.Id, input, today);
            }
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Opération non enregistrée", "L'opération n'a pas pu être enregistrée. Rien n'a été modifié.");
            return;
        }

        switch (result.Status)
        {
            case OperationSaveStatus.Saved:
                CloseRequested?.Invoke(true);
                break;
            case OperationSaveStatus.Invalid:
                ShowErrors(result.Errors);
                break;
            case OperationSaveStatus.NotFound:
                await _showMessage("Opération introuvable", OperationMessages.NotFound);
                CloseRequested?.Invoke(true);
                break;
            case OperationSaveStatus.AccountArchived:
                if (IsKept)
                    GeneralError = OperationMessages.AccountArchived;
                else
                    AccountError = OperationMessages.AccountArchived;
                break;
            default:
                // Changement de type interdit ou virement dans un état inattendu : impossible depuis ce formulaire, mais jamais silencieux.
                GeneralError = "Cette opération ne peut pas être enregistrée.";
                break;
        }
    }

    private void SelectType(OperationTypeOptionViewModel option)
    {
        var previous = _type;
        var next = option.Type;
        if (previous == next)
            return;

        var selected = SelectedCategory?.Id is { } id ? _categories.FirstOrDefault(category => category.Id == id) : null;
        var notice = string.Empty;
        if (selected is not null)
        {
            if (next == OperationType.Transfer)
            {
                // Un virement n'a jamais de catégorie (point 25 du §28) : elle est retirée, avec un message avant l'enregistrement.
                notice = OperationMessages.CategoryRemovedForTransfer(selected.Name);
            }
            else if (previous != OperationType.Transfer
                && TypeChangeRule.Evaluate(previous, next, hasCategory: true) == TypeChangeOutcome.AllowedClearingCategory)
            {
                notice = OperationMessages.CategoryRemoved(selected.Name, option.Label);
            }
        }

        _type = next;
        foreach (var type in TypeOptions)
            type.IsSelected = ReferenceEquals(type, option);
        OnPropertyChanged(nameof(IsTransfer));
        OnPropertyChanged(nameof(ShowCategory));
        OnPropertyChanged(nameof(ShowDestination));
        OnPropertyChanged(nameof(AccountLabel));

        CategoryChoices = BuildCategoryChoices();
        SelectedCategory = CategoryChoices[0];
        CategoryError = string.Empty;
        DestinationError = string.Empty;
        CategoryNotice = notice;
    }

    private IReadOnlyList<FilterChoiceViewModel> BuildCategoryChoices() =>
        new[] { FilterChoiceViewModel.All("Aucune") }
            .Concat(OperationCategoryChoices.For(_type, _categories, _editing?.CategoryId)
                .Select(category => FilterChoiceViewModel.ForId(
                    category.State == CategoryState.Inactive ? category.Name + " (inactive)" : category.Name, category.Id)))
            .ToList();

    private static string BuildKeptAccountsText(Operation operation, IReadOnlyList<Account> accounts)
    {
        string Name(long? id) => id is { } value ? accounts.FirstOrDefault(account => account.Id == value)?.Name ?? "Compte inconnu" : string.Empty;

        var source = operation.DeletedMark == DeletedAccountMark.SourceDeleted ? "Compte d'origine supprimé" : Name(operation.AccountId);
        var destination = operation.DeletedMark == DeletedAccountMark.DestinationDeleted ? "Compte destinataire supprimé" : Name(operation.DestinationAccountId);
        return $"{source} → {destination}";
    }

    private void UpdatePlannedNotice() =>
        PlannedNotice = FrenchDate.TryParse(DateText, out var date) && OperationStatus.StateOn(date, _today()) == OperationState.Planned
            ? OperationMessages.PlannedNotice
            : string.Empty;

    private void ClearErrors()
    {
        DateError = string.Empty;
        AmountError = string.Empty;
        DescriptionError = string.Empty;
        AccountError = string.Empty;
        DestinationError = string.Empty;
        CategoryError = string.Empty;
        NoteError = string.Empty;
        GeneralError = string.Empty;
    }

    private void ShowErrors(IEnumerable<OperationError> errors)
    {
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
                    // Les autres refus ne peuvent pas venir de ce formulaire ; ils ne restent jamais silencieux.
                    GeneralError = "La saisie n'est pas valide.";
                    break;
            }
        }
    }
}
