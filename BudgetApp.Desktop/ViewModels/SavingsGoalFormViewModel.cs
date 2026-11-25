using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Savings;
using BudgetApp.Infrastructure.Savings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Formulaire d'un objectif d'épargne lié à un compte (demande de l'utilisateur du 2026-11-25) : nom, compte, montant visé, date cible facultative.
/// Les règles viennent de <c>Core</c> (<see cref="SavingsGoalRules"/>).
/// </summary>
public partial class SavingsGoalFormViewModel : ViewModelBase
{
    private readonly SavingsGoalRepository _repository;
    private readonly SavingsGoal? _editing;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;

    public SavingsGoalFormViewModel(
        SavingsGoalRepository repository,
        IReadOnlyList<Account> accounts,
        IReadOnlySet<long> savingsAccountIds,
        SavingsGoal? editing,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage)
    {
        _repository = repository;
        _editing = editing;
        _today = today;
        _showMessage = showMessage;

        Title = editing is null ? "Nouvel objectif d'épargne" : "Modifier l'objectif";
        // Comptes d'épargne d'abord : c'est là qu'un objectif a le plus de sens, mais tout compte actif est possible.
        AccountChoices = accounts
            .Where(a => a.State == AccountState.Active || a.Id == editing?.AccountId)
            .OrderBy(a => savingsAccountIds.Contains(a.Id) ? 0 : 1)
            .ThenBy(a => a.Name, Comparer<string>.Create(NameRules.CompareForSort))
            .Select(a => FilterChoiceViewModel.ForId(a.Name, a.Id))
            .ToList();
        Name = editing?.Name ?? string.Empty;
        TargetText = editing is null ? string.Empty : MoneyFormatter.Format(editing.Target);
        TargetDateText = editing?.TargetDate is { } date ? FrenchDate.Format(date) : string.Empty;
        SelectedAccount = AccountChoices.FirstOrDefault(c => c.Id == editing?.AccountId) ?? AccountChoices.FirstOrDefault();
    }

    public event Action<bool>? CloseRequested;

    public string Title { get; }

    public IReadOnlyList<FilterChoiceViewModel> AccountChoices { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TargetDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial FilterChoiceViewModel? SelectedAccount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameError))]
    public partial string NameError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetError))]
    public partial string TargetError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargetDateError))]
    public partial string TargetDateError { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountError))]
    public partial string AccountError { get; set; } = string.Empty;

    public bool HasNameError => NameError.Length > 0;

    public bool HasTargetError => TargetError.Length > 0;

    public bool HasTargetDateError => TargetDateError.Length > 0;

    public bool HasAccountError => AccountError.Length > 0;

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        NameError = TargetError = TargetDateError = AccountError = string.Empty;
        var invalid = false;

        var parsed = MoneyParser.Parse(TargetText);
        var target = Money.Zero;
        if (parsed.IsSuccess)
        {
            target = parsed.Value;
        }
        else
        {
            TargetError = string.IsNullOrWhiteSpace(TargetText) ? "Saisissez le montant à atteindre." : AccountMessages.For(parsed.Error!.Value);
            invalid = true;
        }

        DateOnly? targetDate = null;
        if (!string.IsNullOrWhiteSpace(TargetDateText))
        {
            if (FrenchDate.TryParse(TargetDateText, out var date))
            {
                targetDate = date;
            }
            else
            {
                TargetDateError = "Saisissez une date au format jj/mm/aaaa, ou laissez vide.";
                invalid = true;
            }
        }

        if (SelectedAccount?.Id is not { } accountId)
        {
            AccountError = "Choisissez le compte où l'argent est mis de côté.";
            return;
        }

        if (invalid)
        {
            // Le nom est aussi signalé tout de suite, pour corriger tout le formulaire en une fois.
            if (string.IsNullOrWhiteSpace(Name))
                NameError = "Donnez un nom à l'objectif.";
            return;
        }

        var input = new SavingsGoalInput(Name, accountId, target, targetDate);
        SavingsGoalSaveResult result;
        try
        {
            result = _editing is null ? _repository.Create(input, _today()) : _repository.Update(_editing.Id, input, _today());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Objectif non enregistré", "L'objectif n'a pas pu être enregistré. Rien n'a été modifié.");
            return;
        }

        if (result.Status == SavingsGoalSaveStatus.NotFound)
        {
            await _showMessage("Objectif introuvable", "Cet objectif n'existe plus. La liste a été actualisée.");
            CloseRequested?.Invoke(true);
            return;
        }

        if (result.IsSaved)
        {
            CloseRequested?.Invoke(true);
            return;
        }

        foreach (var error in result.Errors)
        {
            switch (error)
            {
                case SavingsGoalError.NameEmpty:
                    NameError = "Donnez un nom à l'objectif.";
                    break;
                case SavingsGoalError.NameTooLong:
                    NameError = $"Le nom ne doit pas dépasser {SavingsGoalRules.NameMaxLength} caractères.";
                    break;
                case SavingsGoalError.NameInvalid:
                    NameError = "Le nom contient des caractères non autorisés.";
                    break;
                case SavingsGoalError.TargetNotPositive:
                    TargetError = "Le montant à atteindre doit être supérieur à zéro.";
                    break;
                case SavingsGoalError.TargetDateNotFuture:
                    TargetDateError = "La date cible doit être après aujourd'hui.";
                    break;
                case SavingsGoalError.AccountMissing:
                    AccountError = "Ce compte n'existe plus.";
                    break;
                case SavingsGoalError.AccountArchived:
                    AccountError = "Ce compte est archivé : choisissez un compte actif.";
                    break;
            }
        }
    }
}
