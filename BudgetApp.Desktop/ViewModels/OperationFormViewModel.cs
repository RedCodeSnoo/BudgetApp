using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Envelopes;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Formulaire de création ou de modification d'une dépense, d'un revenu, d'un virement ou d'un ajustement de solde : type, date, montant (ou solde
/// constaté), description, compte (source et destinataire pour un virement), catégorie (dépense et revenu), motif (ajustement) et note.
/// Il lit les saisies, les convertit (date et montant au format français), appelle les règles de <c>Core</c> et le dépôt, puis affiche
/// les refus en français sous le champ concerné. Aucune règle n'est écrite ici. Un refus n'écrit rien ; une panne de stockage est annoncée
/// et ne modifie rien. Le passage entre dépense et revenu retire une catégorie devenue incompatible, avec un message avant l'enregistrement.
/// Pour un virement conservé après la suppression d'un compte, seuls la date, le montant, la description et la note se modifient (version 2.10).
/// Pour un ajustement, l'utilisateur saisit le solde constaté : l'écart est calculé par <c>Core</c> et affiché avant l'enregistrement, et une
/// confirmation est demandée si le solde devient négatif (§8.4, point 32).
/// </summary>
public partial class OperationFormViewModel : ViewModelBase
{
    private readonly OperationRepository _repository;
    private readonly IReadOnlyList<Category> _categories;
    private readonly Operation? _editing;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;
    private readonly bool _isAccountFixed;
    private OperationType _type;
    private IReadOnlyList<Envelope> _envelopes = [];
    private bool _envelopeTouched;
    private bool _settingEnvelope;
    private bool _envelopesEnabled;
    private long? _savedProjectId;

    private OperationFormViewModel(
        OperationRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Category> categories,
        Operation? editing,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm,
        Account? fixedAccount = null,
        Money? startingBalance = null)
    {
        _repository = repository;
        _categories = categories;
        _editing = editing;
        _today = today;
        _showMessage = showMessage;
        _confirm = confirm;
        _isAccountFixed = fixedAccount is not null;

        AccountChoices = accounts
            .Where(account => account.State == AccountState.Active)
            .Select(account => FilterChoiceViewModel.ForId(account.Name, account.Id))
            .ToList();

        var options = new List<OperationTypeOptionViewModel>();
        if (fixedAccount is not null)
        {
            // Ajustement du solde d'un compte depuis la page Comptes : ni choix de type, ni choix de compte.
        }
        else if (editing is null)
        {
            options.Add(new OperationTypeOptionViewModel(OperationType.Expense, "Dépense", SelectType));
            options.Add(new OperationTypeOptionViewModel(OperationType.Income, "Revenu", SelectType));
            if (AccountChoices.Count >= 2)
                options.Add(new OperationTypeOptionViewModel(OperationType.Transfer, "Virement", SelectType));
            else
                TransferHint = OperationMessages.TransferNeedsTwoAccounts;
            options.Add(new OperationTypeOptionViewModel(OperationType.Adjustment, "Ajustement", SelectType));
        }
        else if (editing.Type is OperationType.Expense or OperationType.Income)
        {
            options.Add(new OperationTypeOptionViewModel(OperationType.Expense, "Dépense", SelectType));
            options.Add(new OperationTypeOptionViewModel(OperationType.Income, "Revenu", SelectType));
        }

        TypeOptions = options;

        if (fixedAccount is not null)
        {
            Title = $"Ajuster le solde de « {fixedAccount.Name} »";
            _type = OperationType.Adjustment;
            DateText = FrenchDate.Format(today());
            AmountText = startingBalance is { } balance ? MoneyFormatter.Format(balance) : string.Empty;
            Description = OperationMessages.DefaultAdjustmentDescription;
            SelectedAccount = AccountChoices.FirstOrDefault();
        }
        else if (editing is null)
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
            Title = editing.Type switch
            {
                OperationType.Transfer => "Modifier le virement",
                OperationType.Adjustment => "Modifier l'ajustement",
                _ => "Modifier l'opération",
            };
            DateText = FrenchDate.Format(editing.Date);
            // Un ajustement se saisit par son solde constaté, conservé avec lui ; les autres opérations par leur montant.
            AmountText = MoneyFormatter.Format(editing.Type == OperationType.Adjustment ? editing.ObservedBalance ?? editing.Amount : editing.Amount);
            Description = editing.Description;
            Note = editing.Note ?? string.Empty;
            Reason = editing.Reason ?? string.Empty;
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
        LoadParts();
        UpdatePlannedNotice();
        UpdateAdjustmentSummary();
    }

    /// <summary>Sous-opérations en cours de saisie (§10) : dépense et revenu seulement.</summary>
    public ObservableCollection<SplitPartRowViewModel> Parts { get; } = [];

    public bool ShowParts => _type is OperationType.Expense or OperationType.Income;

    public bool HasParts => Parts.Count > 0;

    /// <summary>« Détaillé : … · Reste dans la catégorie principale : … » ; vide sans sous-opération ou tant qu'un montant est illisible.</summary>
    [ObservableProperty]
    public partial string PartsSummary { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPartsError))]
    public partial string PartsError { get; set; } = string.Empty;

    public bool HasPartsError => PartsError.Length > 0;

    [RelayCommand]
    private void AddPart()
    {
        Parts.Add(NewPart());
        OnPropertyChanged(nameof(HasParts));
        UpdatePartsSummary();
    }

    private SplitPartRowViewModel NewPart() => new(BuildPartCategoryChoices(), RemovePart, UpdatePartsSummary);

    private void RemovePart(SplitPartRowViewModel part)
    {
        Parts.Remove(part);
        OnPropertyChanged(nameof(HasParts));
        UpdatePartsSummary();
    }

    private void LoadParts()
    {
        if (_editing is null || !ShowParts)
            return;

        IReadOnlyList<SplitPart> stored;
        try
        {
            stored = _repository.GetSplitsOf(_editing.Id);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            stored = [];
            GeneralError = "Les sous-opérations n'ont pas pu être lues.";
        }

        foreach (var part in stored)
        {
            var row = NewPart();
            row.Name = part.Name;
            row.AmountText = MoneyFormatter.Format(part.Amount);
            row.SelectedCategory = row.CategoryChoices.FirstOrDefault(c => c.Id is not null && c.Id == part.CategoryId) ?? row.CategoryChoices[0];
            Parts.Add(row);
        }

        OnPropertyChanged(nameof(HasParts));
        UpdatePartsSummary();
    }

    // Catégories d'une sous-opération : celles du type de l'opération ; « Choisir… » oblige à en choisir une (décision D13.1).
    private IReadOnlyList<FilterChoiceViewModel> BuildPartCategoryChoices() =>
        new[] { FilterChoiceViewModel.All("Choisir une catégorie") }
            .Concat(OperationCategoryChoices.For(_type, _categories, null)
                .Select(category => FilterChoiceViewModel.ForId(
                    category.State == CategoryState.Inactive ? category.Name + " (inactive)" : category.Name, category.Id)))
            .ToList();

    private void UpdatePartsSummary()
    {
        if (Parts.Count == 0 || MoneyParser.Parse(AmountText) is not { IsSuccess: true } parent)
        {
            PartsSummary = string.Empty;
            return;
        }

        Int128 total = 0;
        foreach (var part in Parts)
        {
            if (MoneyParser.Parse(part.AmountText) is not { IsSuccess: true } amount)
            {
                PartsSummary = string.Empty;
                return;
            }

            total += amount.Value.Cents;
        }

        if (total > long.MaxValue)
        {
            PartsSummary = string.Empty;
            return;
        }

        var rest = (Int128)parent.Value.Cents - total;
        PartsSummary = rest < 0
            ? $"Détaillé : {MoneyFormatter.Format(Money.FromCents((long)total))}, soit plus que le montant de l'opération."
            : $"Détaillé : {MoneyFormatter.Format(Money.FromCents((long)total))} · Reste dans la catégorie principale : {MoneyFormatter.Format(Money.FromCents((long)rest))}";
    }

    /// <summary>Demande la fermeture de la fenêtre : <c>true</c> si quelque chose a été enregistré, <c>false</c> sinon.</summary>
    public event Action<bool>? CloseRequested;

    /// <param name="confirm">Demande une confirmation (titre, message) : vraie si l'utilisateur confirme ; utilisée pour un ajustement qui rend le solde négatif.</param>
    public static OperationFormViewModel ForCreate(
        OperationRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Category> categories,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm) =>
        new(repository, accounts, categories, null, today, showMessage, confirm);

    /// <summary>
    /// Formulaire d'ajustement du solde d'un compte, lancé depuis la page Comptes : le type et le compte sont imposés, le solde constaté est
    /// prérempli avec <paramref name="currentBalance"/> (le solde réel actuel, vide s'il n'est pas calculable) et la date vaut aujourd'hui.
    /// Les règles sont celles d'un ajustement créé depuis la page Opérations.
    /// </summary>
    public static OperationFormViewModel ForAdjustment(
        OperationRepository repository,
        Account account,
        Money? currentBalance,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new(repository, [account], [], null, today, showMessage, confirm, account, currentBalance);
    }

    public static OperationFormViewModel ForEdit(
        OperationRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlyList<Category> categories,
        Operation operation,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return new(repository, accounts, categories, operation, today, showMessage, confirm);
    }

    public string Title { get; }

    /// <summary>Faux quand le compte est imposé (ajustement lancé depuis la page Comptes) : la liste des comptes est alors désactivée.</summary>
    public bool IsAccountEditable => !_isAccountFixed;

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

    /// <summary>Les boutons de type sont proposés (création, dépense ou revenu) ; ils sont absents pour un virement ou un ajustement modifié.</summary>
    public bool ShowTypeChoice => TypeOptions.Count > 0;

    public bool IsTransfer => _type == OperationType.Transfer;

    public bool IsAdjustment => _type == OperationType.Adjustment;

    public bool ShowCategory => _type is OperationType.Expense or OperationType.Income;

    public bool ShowDestination => IsTransfer && !IsKept;

    public bool ShowAccounts => !IsKept;

    public string AccountLabel => IsTransfer ? "Compte source" : "Compte";

    /// <summary>« Solde constaté » pour un ajustement, « Montant » sinon.</summary>
    public string AmountLabel => IsAdjustment ? "Solde constaté" : "Montant";

    /// <summary>Choix du projet d'une dépense : « Aucun » puis les projets ; vide tant que <see cref="EnableEnvelopes"/> n'est pas appelé.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEnvelope))]
    public partial IReadOnlyList<FilterChoiceViewModel> EnvelopeChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedEnvelope { get; set; }

    /// <summary>Le choix de projet n'apparaît que pour une dépense, et seulement s'il existe au moins un projet (décision D12.4).</summary>
    public bool ShowEnvelope => EnvelopeChoices.Count > 1 && _type == OperationType.Expense;

    /// <summary>
    /// Reprendre la dépense sur le compte du projet (refonte du 2026-11-29) : cochée par défaut pour une nouvelle dépense ; un virement du compte
    /// du projet vers le compte qui paie est alors créé et suit la dépense.
    /// </summary>
    [ObservableProperty]
    public partial bool TakeFromProject { get; set; } = true;

    /// <summary>La case n'apparaît que si le projet a un compte et que ce n'est pas le compte qui paie.</summary>
    public bool ShowTakeFromProject =>
        ShowEnvelope && SelectedProject() is { } project && SelectedAccount?.Id is { } paying && ProjectRules.CanTakeFromProject(project, paying);

    public string TakeFromProjectText => SelectedProject() is { AccountId: { } account }
        ? $"Reprendre ce montant sur « {ProjectAccountLabel(account)} » (virement automatique vers « {SelectedAccount?.Label} »)"
        : string.Empty;

    /// <summary>Projets du compte qui reçoit un virement : le virement peut mettre cet argent de côté pour l'un d'eux.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSavingProject))]
    public partial IReadOnlyList<FilterChoiceViewModel> SavingProjectChoices { get; set; } = [];

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedSavingProject { get; set; }

    public bool ShowSavingProject => IsTransfer && !IsKept && SavingProjectChoices.Count > 1;

    private Envelope? SelectedProject() => SelectedEnvelope?.Id is { } id ? _envelopes.FirstOrDefault(e => e.Id == id) : null;

    private string ProjectAccountLabel(long accountId) => AccountChoices.FirstOrDefault(c => c.Id == accountId)?.Label ?? "le compte du projet";

    private void RefreshProjectChoices()
    {
        OnPropertyChanged(nameof(ShowTakeFromProject));
        OnPropertyChanged(nameof(TakeFromProjectText));
        if (!_envelopesEnabled)
            return;
        var destination = SelectedDestination?.Id;
        var previous = SelectedSavingProject?.Id ?? _savedProjectId;
        SavingProjectChoices = new[] { FilterChoiceViewModel.All("Aucun") }
            .Concat(_envelopes.Where(e => e.AccountId is { } account && account == destination).Select(e => FilterChoiceViewModel.ForId(e.Name, e.Id)))
            .ToList();
        SelectedSavingProject = SavingProjectChoices.FirstOrDefault(c => c.Id is not null && c.Id == previous) ?? SavingProjectChoices[0];
        _savedProjectId = null;
    }

    partial void OnSelectedDestinationChanged(FilterChoiceViewModel? value) => RefreshProjectChoices();

    /// <summary>
    /// Propose l'affectation à une enveloppe (phase 12). Pour une dépense modifiée, son enveloppe actuelle est choisie ; pour une nouvelle dépense,
    /// l'enveloppe dont la règle porte sur la catégorie choisie est proposée tant que l'utilisateur n'a pas choisi lui-même (règle jamais rétroactive).
    /// </summary>
    public void EnableEnvelopes(IReadOnlyList<Envelope> envelopes)
    {
        ArgumentNullException.ThrowIfNull(envelopes);
        _envelopes = envelopes;
        _envelopesEnabled = true;
        EnvelopeChoices = new[] { FilterChoiceViewModel.All("Aucun") }
            .Concat(envelopes.Select(envelope => FilterChoiceViewModel.ForId(envelope.Name, envelope.Id)))
            .ToList();

        long? current = null;
        if (_editing is not null)
        {
            try
            {
                current = _repository.GetEnvelopeOf(_editing.Id);
                if (_editing.Type == OperationType.Expense)
                    TakeFromProject = _repository.HasProjectRefund(_editing.Id);
                else if (_editing.Type == OperationType.Transfer)
                    _savedProjectId = _repository.GetSavedProjectOf(_editing.Id);
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
            {
                current = null;
            }

            _envelopeTouched = true;
        }

        SetEnvelope(current);
        if (_editing is null)
            ApplyEnvelopeRule();
        RefreshProjectChoices();
    }

    partial void OnSelectedEnvelopeChanged(FilterChoiceViewModel? value)
    {
        if (!_settingEnvelope)
            _envelopeTouched = true;
        OnPropertyChanged(nameof(ShowTakeFromProject));
        OnPropertyChanged(nameof(TakeFromProjectText));
    }

    partial void OnSelectedCategoryChanged(FilterChoiceViewModel? value) => ApplyEnvelopeRule();

    private void ApplyEnvelopeRule()
    {
        if (_envelopeTouched || _editing is not null || EnvelopeChoices.Count == 0)
            return;
        SetEnvelope(EnvelopeRules.SuggestedFor(SelectedCategory?.Id, _envelopes));
    }

    private void SetEnvelope(long? envelopeId)
    {
        _settingEnvelope = true;
        SelectedEnvelope = EnvelopeChoices.FirstOrDefault(choice => choice.Id is not null && choice.Id == envelopeId) ?? EnvelopeChoices.FirstOrDefault();
        _settingEnvelope = false;
    }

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
    public partial string Reason { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    /// <summary>L'effet d'un ajustement sur le solde (solde à la date, solde constaté, écart) ; vide hors ajustement ou tant que la saisie est illisible.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAdjustmentSummary))]
    public partial string AdjustmentSummary { get; set; } = string.Empty;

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
    [NotifyPropertyChangedFor(nameof(HasReasonError))]
    public partial string ReasonError { get; set; } = string.Empty;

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

    public bool HasAdjustmentSummary => AdjustmentSummary.Length > 0;

    public bool HasDateError => DateError.Length > 0;

    public bool HasAmountError => AmountError.Length > 0;

    public bool HasDescriptionError => DescriptionError.Length > 0;

    public bool HasAccountError => AccountError.Length > 0;

    public bool HasDestinationError => DestinationError.Length > 0;

    public bool HasCategoryError => CategoryError.Length > 0;

    public bool HasReasonError => ReasonError.Length > 0;

    public bool HasNoteError => NoteError.Length > 0;

    public bool HasGeneralError => GeneralError.Length > 0;

    public bool HasCategoryNotice => CategoryNotice.Length > 0;

    public bool HasPlannedNotice => PlannedNotice.Length > 0;

    partial void OnDateTextChanged(string value)
    {
        UpdatePlannedNotice();
        UpdateAdjustmentSummary();
    }

    partial void OnAmountTextChanged(string value)
    {
        UpdateAdjustmentSummary();
        UpdatePartsSummary();
    }

    partial void OnSelectedAccountChanged(FilterChoiceViewModel? value)
    {
        UpdateAdjustmentSummary();
        OnPropertyChanged(nameof(ShowTakeFromProject));
        OnPropertyChanged(nameof(TakeFromProjectText));
    }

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

        List<SplitPart>? parts = null;
        if (ShowParts && !IsKept)
        {
            parts = [];
            foreach (var row in Parts)
            {
                var partAmount = MoneyParser.Parse(row.AmountText);
                if (!partAmount.IsSuccess)
                {
                    PartsError = "Le montant d'une sous-opération est illisible : " + AccountMessages.For(partAmount.Error!.Value);
                    invalid = true;
                    break;
                }

                parts.Add(new SplitPart(row.Name, row.SelectedCategory?.Id, partAmount.Value));
            }
        }

        if (invalid)
            return;

        var today = _today();
        OperationSaveResult result;
        try
        {
            if (IsAdjustment)
            {
                var request = new AdjustmentRequest(accountId, date, amount.Value, Description, Reason, Note);
                var preview = _repository.PreviewAdjustment(_editing?.Id, request, today);
                if (preview.Plan is { RequiresConfirmation: true } plan
                    && !await _confirm(
                        OperationMessages.NegativeBalanceTitle,
                        OperationMessages.NegativeBalanceMessage(SelectedAccount!.Label, MoneyFormatter.Format(plan.RealBalanceAfter))))
                {
                    return;
                }

                result = _editing is null
                    ? _repository.CreateAdjustment(request, today)
                    : _repository.UpdateAdjustment(_editing.Id, request, today);
            }
            else if (IsKept)
            {
                result = _repository.UpdateKeptTransfer(_editing!.Id, new KeptTransferInput(date, Description, amount.Value, Note), today);
            }
            else
            {
                var categoryId = ShowCategory ? SelectedCategory?.Id : null;
                var input = new OperationInput(_type, date, Description, amount.Value, accountId, destinationId, categoryId, Note, null, null);
                EnvelopeChoice? envelope = null;
                if (ShowEnvelope)
                    envelope = new EnvelopeChoice(SelectedEnvelope?.Id, ShowTakeFromProject && TakeFromProject);
                else if (_type == OperationType.Transfer && _envelopesEnabled)
                    envelope = new EnvelopeChoice(ShowSavingProject ? SelectedSavingProject?.Id : null);
                result = _editing is null
                    ? _repository.CreateOperation(input, today, envelope, parts)
                    : _repository.UpdateOperation(_editing.Id, input, today, envelope, parts);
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
            case OperationSaveStatus.BalanceOverflow:
                GeneralError = OperationMessages.BalanceOverflow;
                break;
            case OperationSaveStatus.SplitInvalid:
                PartsError = OperationMessages.ForSplits(result.SplitErrors);
                break;
            case OperationSaveStatus.EnvelopeMissing:
                GeneralError = "Le projet choisi n'existe plus. Choisissez-en un autre ou « Aucun ».";
                break;
            case OperationSaveStatus.ProjectRefundRefused:
                GeneralError = "Le virement de reprise sur le compte du projet est impossible (compte archivé ?). Décochez « Reprendre ce montant » ou choisissez un autre projet.";
                break;
            case OperationSaveStatus.ProjectNotOnDestination:
                GeneralError = "Ce projet n'est pas sur le compte qui reçoit le virement. Choisissez un projet de ce compte, ou « Aucun ».";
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
            if (next is OperationType.Transfer or OperationType.Adjustment)
            {
                // Un virement et un ajustement n'ont jamais de catégorie (point 25 du §28) : elle est retirée, avec un message avant l'enregistrement.
                notice = OperationMessages.CategoryRemovedForNoCategoryType(selected.Name, next == OperationType.Transfer ? "virement" : "ajustement");
            }
            else if (previous is OperationType.Expense or OperationType.Income
                && TypeChangeRule.Evaluate(previous, next, hasCategory: true) == TypeChangeOutcome.AllowedClearingCategory)
            {
                notice = OperationMessages.CategoryRemoved(selected.Name, option.Label);
            }
        }

        _type = next;
        foreach (var type in TypeOptions)
            type.IsSelected = ReferenceEquals(type, option);

        // La description d'un ajustement est préremplie ; elle est retirée si l'utilisateur change d'avis sans l'avoir modifiée.
        if (next == OperationType.Adjustment && Description.Length == 0)
            Description = OperationMessages.DefaultAdjustmentDescription;
        else if (previous == OperationType.Adjustment && Description == OperationMessages.DefaultAdjustmentDescription)
            Description = string.Empty;

        OnPropertyChanged(nameof(IsTransfer));
        OnPropertyChanged(nameof(IsAdjustment));
        OnPropertyChanged(nameof(ShowCategory));
        OnPropertyChanged(nameof(ShowDestination));
        OnPropertyChanged(nameof(AccountLabel));
        OnPropertyChanged(nameof(AmountLabel));
        OnPropertyChanged(nameof(ShowEnvelope));
        OnPropertyChanged(nameof(ShowParts));
        OnPropertyChanged(nameof(ShowSavingProject));
        OnPropertyChanged(nameof(ShowTakeFromProject));

        // Les catégories des sous-opérations suivent le type : une catégorie devenue incompatible est retirée (à choisir de nouveau).
        foreach (var part in Parts)
        {
            var previousCategory = part.SelectedCategory?.Id;
            part.CategoryChoices = BuildPartCategoryChoices();
            part.SelectedCategory = part.CategoryChoices.FirstOrDefault(c => c.Id is not null && c.Id == previousCategory) ?? part.CategoryChoices[0];
        }

        CategoryChoices = BuildCategoryChoices();
        SelectedCategory = CategoryChoices[0];
        CategoryError = string.Empty;
        DestinationError = string.Empty;
        CategoryNotice = notice;
        UpdatePlannedNotice();
        UpdateAdjustmentSummary();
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

    // Un ajustement n'est jamais prévu : sa date ne peut pas être future, l'avertissement « prévue » ne s'applique pas.
    private void UpdatePlannedNotice() =>
        PlannedNotice = !IsAdjustment && FrenchDate.TryParse(DateText, out var date) && OperationStatus.StateOn(date, _today()) == OperationState.Planned
            ? OperationMessages.PlannedNotice
            : string.Empty;

    private void UpdateAdjustmentSummary()
    {
        if (!IsAdjustment || SelectedAccount?.Id is not { } accountId
            || !FrenchDate.TryParse(DateText, out var date) || MoneyParser.Parse(AmountText) is not { IsSuccess: true } observed)
        {
            AdjustmentSummary = string.Empty;
            return;
        }

        try
        {
            var request = new AdjustmentRequest(accountId, date, observed.Value, null, null, null);
            var preview = _repository.PreviewAdjustment(_editing?.Id, request, _today());
            AdjustmentSummary = preview switch
            {
                { Status: AdjustmentPreviewStatus.Ready, Plan: { } plan } => OperationMessages.AdjustmentSummary(
                    FrenchDate.Format(date),
                    MoneyFormatter.Format(plan.BalanceBefore),
                    MoneyFormatter.Format(observed.Value),
                    MoneyFormatter.Format(plan.Amount),
                    plan.IsAmountKept),
                { Status: AdjustmentPreviewStatus.Overflow } => OperationMessages.BalanceOverflow,
                _ => string.Empty,
            };
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            AdjustmentSummary = OperationMessages.BalanceUnreadable;
        }
    }

    private void ClearErrors()
    {
        DateError = string.Empty;
        AmountError = string.Empty;
        DescriptionError = string.Empty;
        AccountError = string.Empty;
        DestinationError = string.Empty;
        CategoryError = string.Empty;
        ReasonError = string.Empty;
        NoteError = string.Empty;
        GeneralError = string.Empty;
        PartsError = string.Empty;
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
                case OperationError.ReasonInvalidText:
                case OperationError.ReasonHasControlCharacter:
                case OperationError.ReasonTooLong:
                    ReasonError = OperationMessages.ForReason(error);
                    break;
                case OperationError.AmountNotPositive:
                case OperationError.AdjustmentAmountZero:
                case OperationError.ObservedBalanceRequired:
                    AmountError = OperationMessages.ForAmount(error);
                    break;
                case OperationError.AdjustmentDateInFuture:
                    DateError = OperationMessages.AdjustmentDateInFuture;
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
