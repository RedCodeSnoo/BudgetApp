using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Formulaire de création ou de modification d'un compte. Il lit les saisies, appelle les règles de <c>Core</c>
/// (<see cref="AccountValidator"/>, <see cref="MoneyParser"/>) et le dépôt, puis affiche les refus en français sous le champ concerné.
/// Aucune règle financière n'est écrite ici. Un refus n'écrit rien ; une panne de stockage est annoncée et ne modifie rien.
/// En création, le type peut être créé en même temps que le compte (dans la même transaction) ; en modification,
/// le choix du type est limité aux types existants.
/// </summary>
public partial class AccountFormViewModel : ViewModelBase
{
    private static readonly Dictionary<string, string> ColorLabels = new()
    {
        ["blue"] = "Bleu", ["green"] = "Vert", ["red"] = "Rouge", ["orange"] = "Orange", ["yellow"] = "Jaune",
        ["purple"] = "Violet", ["pink"] = "Rose", ["teal"] = "Turquoise", ["gray"] = "Gris", ["brown"] = "Marron",
    };

    private static readonly Dictionary<string, string> IconLabels = new()
    {
        ["wallet"] = "Portefeuille", ["piggy-bank"] = "Tirelire", ["bank"] = "Banque", ["card"] = "Carte", ["cash"] = "Espèces",
        ["coins"] = "Pièces", ["safe"] = "Coffre", ["house"] = "Maison", ["car"] = "Voiture", ["travel"] = "Voyage",
        ["work"] = "Travail", ["studies"] = "Études",
    };

    private readonly AccountRepository _repository;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Account? _editing;
    private string _colorKey = AccountColors.Default;
    private string? _iconKey;

    private AccountFormViewModel(AccountRepository repository, Account? editing, bool hasOperations, Func<DateOnly> today, Func<string, string, Task> showMessage)
    {
        _repository = repository;
        _editing = editing;
        _today = today;
        _showMessage = showMessage;

        var types = repository.GetTypes().Select(type => TypeChoiceViewModel.Existing(type.Id, type.Name)).ToList();
        if (editing is null)
            types.Add(TypeChoiceViewModel.NewType());
        Types = types;

        Colors = AccountColors.Keys
            .Select(key => new ColorOptionViewModel(key, ColorLabels.GetValueOrDefault(key, key), SelectColor))
            .ToList();
        Icons = new[] { new IconOptionViewModel(null, "Aucune", SelectIcon) }
            .Concat(AccountIcons.Keys.Select(key => new IconOptionViewModel(key, IconLabels.GetValueOrDefault(key, key), SelectIcon)))
            .ToList();

        if (editing is null)
        {
            Title = "Nouveau compte";
            BalanceText = MoneyFormatter.Format(Money.Zero);
            BalanceHelp = "Positif, nul ou négatif.";
            IsBalanceEnabled = true;
            SelectedType = types[0];
        }
        else
        {
            var archived = editing.State == AccountState.Archived;
            Title = archived ? "Modifier le compte archivé" : "Modifier le compte";
            Name = editing.Name;
            BalanceText = MoneyFormatter.Format(editing.InitialBalance);
            BalanceHelp = archived
                ? "Non modifiable tant que le compte est archivé."
                : hasOperations ? "Non modifiable : au moins une opération concerne ce compte." : "Modifiable tant qu'aucune opération n'existe.";
            IsBalanceEnabled = !archived && !hasOperations;
            LimitText = editing.OverdraftLimit is { } limit ? MoneyFormatter.Format(limit) : string.Empty;
            SelectedType = types.FirstOrDefault(type => type.Id == editing.TypeId);
            _colorKey = editing.ColorKey;
            _iconKey = editing.IconKey;
        }

        foreach (var color in Colors)
            color.IsSelected = color.ColorKey == _colorKey;
        foreach (var icon in Icons)
            icon.IsSelected = icon.IconKey == _iconKey;
    }

    /// <summary>Demande la fermeture de la fenêtre : <c>true</c> si quelque chose a été enregistré, <c>false</c> sinon.</summary>
    public event Action<bool>? CloseRequested;

    public static AccountFormViewModel ForCreate(AccountRepository repository, Func<DateOnly> today, Func<string, string, Task> showMessage) =>
        new(repository, null, false, today, showMessage);

    public static AccountFormViewModel ForEdit(AccountRepository repository, OperationRepository operations, Account account, Func<DateOnly> today, Func<string, string, Task> showMessage) =>
        new(repository, account, operations.GetOperationsOfAccount(account.Id).Count > 0, today, showMessage);

    public string Title { get; }

    public string BalanceHelp { get; }

    public bool IsBalanceEnabled { get; }

    public IReadOnlyList<TypeChoiceViewModel> Types { get; }

    public IReadOnlyList<ColorOptionViewModel> Colors { get; }

    public IReadOnlyList<IconOptionViewModel> Icons { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowNewType))]
    public partial TypeChoiceViewModel? SelectedType { get; set; }

    [ObservableProperty]
    public partial string NewTypeName { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LimitText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameError))]
    public partial string NameError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTypeError))]
    public partial string TypeError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewTypeError))]
    public partial string NewTypeError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBalanceError))]
    public partial string BalanceError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLimitError))]
    public partial string LimitError { get; set; } = string.Empty;

    public bool ShowNewType => SelectedType?.IsNew == true;

    public bool HasNameError => NameError.Length > 0;

    public bool HasTypeError => TypeError.Length > 0;

    public bool HasNewTypeError => NewTypeError.Length > 0;

    public bool HasBalanceError => BalanceError.Length > 0;

    public bool HasLimitError => LimitError.Length > 0;

    private void SelectColor(ColorOptionViewModel option)
    {
        _colorKey = option.ColorKey;
        foreach (var color in Colors)
            color.IsSelected = ReferenceEquals(color, option);
    }

    private void SelectIcon(IconOptionViewModel option)
    {
        _iconKey = option.IconKey;
        foreach (var icon in Icons)
            icon.IsSelected = ReferenceEquals(icon, option);
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        ClearErrors();
        var hasError = false;

        var balanceResult = MoneyParser.Parse(BalanceText);
        if (!balanceResult.IsSuccess)
        {
            BalanceError = AccountMessages.For(balanceResult.Error!.Value);
            hasError = true;
        }

        Money? limit = null;
        if (!string.IsNullOrWhiteSpace(LimitText))
        {
            var limitResult = MoneyParser.Parse(LimitText);
            if (limitResult.IsSuccess)
            {
                limit = limitResult.Value;
            }
            else
            {
                LimitError = AccountMessages.For(limitResult.Error!.Value);
                hasError = true;
            }
        }

        var input = new AccountInput(Name, balanceResult.IsSuccess ? balanceResult.Value : Money.Zero, _colorKey, _iconKey, limit);
        var validation = AccountValidator.Validate(input);
        if (!validation.IsValid)
        {
            ShowErrors(validation.Errors);
            hasError = true;
        }

        if (SelectedType is null)
        {
            TypeError = AccountMessages.TypeRequired;
            hasError = true;
        }
        else if (SelectedType.IsNew)
        {
            var typeName = NameRules.Validate(NewTypeName);
            if (!typeName.IsValid)
            {
                NewTypeError = AccountMessages.ForTypeName(typeName.Error);
                hasError = true;
            }
        }

        if (hasError)
            return;

        AccountSaveResult result;
        try
        {
            result = Save(input);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Compte non enregistré", "Le compte n'a pas pu être enregistré. Rien n'a été modifié.");
            return;
        }

        await ApplyAsync(result);
    }

    private AccountSaveResult Save(AccountInput input)
    {
        if (_editing is not null)
            return _repository.UpdateAccount(_editing.Id, input, SelectedType!.Id);

        var createdOn = _today();
        return SelectedType!.IsNew
            ? _repository.CreateAccountWithNewType(input, NewTypeName, createdOn)
            : _repository.CreateAccount(input, SelectedType.Id, createdOn);
    }

    private async Task ApplyAsync(AccountSaveResult result)
    {
        switch (result.Status)
        {
            case AccountSaveStatus.Saved:
                CloseRequested?.Invoke(true);
                break;
            case AccountSaveStatus.Invalid:
                ShowErrors(result.Errors);
                break;
            case AccountSaveStatus.DuplicateName:
                NameError = AccountMessages.DuplicateName;
                break;
            case AccountSaveStatus.TypeNotFound:
                TypeError = AccountMessages.TypeNotFound;
                break;
            case AccountSaveStatus.InitialBalanceLocked:
                BalanceError = _editing?.State == AccountState.Archived
                    ? AccountMessages.InitialBalanceLocked
                    : AccountMessages.InitialBalanceLockedByOperations;
                break;
            case AccountSaveStatus.NewTypeInvalid:
                NewTypeError = AccountMessages.ForTypeName(result.NewTypeNameError);
                break;
            case AccountSaveStatus.NewTypeDuplicateName:
                NewTypeError = AccountMessages.NewTypeDuplicate;
                break;
            case AccountSaveStatus.AccountNotFound:
                await _showMessage("Compte introuvable", "Ce compte n'existe plus. La liste va être actualisée.");
                CloseRequested?.Invoke(true);
                break;
        }
    }

    private void ShowErrors(IEnumerable<AccountError> errors)
    {
        foreach (var error in errors)
        {
            // Une couleur est toujours choisie et les icônes viennent de la liste : seules les erreurs de nom et de limite
            // peuvent se produire à l'écran. Toute autre erreur (impossible ici) est affichée sous le nom, pour ne jamais être silencieuse.
            if (error == AccountError.OverdraftLimitNegative)
                LimitError = AccountMessages.For(error);
            else
                NameError = AccountMessages.For(error);
        }
    }

    private void ClearErrors()
    {
        NameError = string.Empty;
        TypeError = string.Empty;
        NewTypeError = string.Empty;
        BalanceError = string.Empty;
        LimitError = string.Empty;
    }
}
