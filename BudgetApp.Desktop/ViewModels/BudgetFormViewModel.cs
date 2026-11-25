using System;
using System.IO;
using System.Threading.Tasks;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Budgets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Formulaire de définition ou de modification du budget d'une catégorie (§11.2) : montant positif ou nul, effet affiché avant l'enregistrement
/// (reste de la période en cours), confirmation quand le montant d'un budget existant change alors que la période a déjà des dépenses
/// (décision D8.2, point 26(b)). Le nouveau montant s'applique à la période en cours et aux suivantes ; les dépenses ne changent jamais.
/// </summary>
public partial class BudgetFormViewModel : ViewModelBase
{
    private readonly BudgetRepository _repository;
    private readonly Category _category;
    private readonly BudgetPeriodKind _kind;
    private readonly Money? _currentBudget;
    private readonly Money _currentSpent;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirm;
    private readonly bool _initialRollover;

    public BudgetFormViewModel(
        BudgetRepository repository,
        Category category,
        BudgetPeriodKind kind,
        Money? currentBudget,
        Money currentSpent,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirm,
        bool rollover = false)
    {
        _repository = repository;
        _category = category;
        _kind = kind;
        _currentBudget = currentBudget;
        _currentSpent = currentSpent;
        _today = today;
        _showMessage = showMessage;
        _confirm = confirm;
        _initialRollover = rollover;
        Rollover = rollover;

        var kindText = kind == BudgetPeriodKind.Weekly ? "hebdomadaire" : "mensuel";
        Title = (currentBudget is null ? "Définir le budget " : "Modifier le budget ") + kindText + " — " + category.Name;
        SpentText = $"Dépenses de la période en cours : {MoneyFormatter.Format(currentSpent)}";
        AmountText = currentBudget is { } amount ? MoneyFormatter.Format(amount) : string.Empty;
        UpdateEffect();
    }

    /// <summary>Demande la fermeture de la fenêtre : <c>true</c> si quelque chose a été enregistré.</summary>
    public event Action<bool>? CloseRequested;

    public string Title { get; }

    public string SpentText { get; }

    [ObservableProperty]
    public partial string AmountText { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAmountError))]
    public partial string AmountError { get; set; } = string.Empty;

    /// <summary>Effet du montant saisi sur la période en cours (reste avant et après).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEffect))]
    public partial string EffectText { get; set; } = string.Empty;

    /// <summary>
    /// Report du reste sur la période suivante (option demandée par l'utilisateur le 2026-11-25) : un reste positif augmente le budget suivant,
    /// un dépassement le diminue. Activé à partir de la période en cours.
    /// </summary>
    [ObservableProperty]
    public partial bool Rollover { get; set; }

    public string RolloverText => _kind == BudgetPeriodKind.Weekly
        ? "Reporter le reste (ou le dépassement) sur la semaine suivante"
        : "Reporter le reste (ou le dépassement) sur le mois suivant";

    public bool HasAmountError => AmountError.Length > 0;

    public bool HasEffect => EffectText.Length > 0;

    partial void OnAmountTextChanged(string value) => UpdateEffect();

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        AmountError = string.Empty;
        var parsed = MoneyParser.Parse(AmountText);
        if (!parsed.IsSuccess)
        {
            AmountError = AccountMessages.For(parsed.Error!.Value);
            return;
        }

        var amount = parsed.Value;
        if (!BudgetRules.IsValidAmount(amount))
        {
            AmountError = BudgetMessages.AmountNegative;
            return;
        }

        if (_currentBudget is { } old && old != amount && _currentSpent.Sign > 0
            && !await _confirm("Modifier le budget", BudgetMessages.ChangeConfirmation(old, amount, _currentSpent)))
        {
            return;
        }

        BudgetSaveStatus status;
        try
        {
            status = _repository.SetBudget(_category.Id, _kind, amount, _today());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Budget non enregistré", "Le budget n'a pas pu être enregistré. Rien n'a été modifié.");
            return;
        }

        if (status == BudgetSaveStatus.Saved && Rollover != _initialRollover)
        {
            try
            {
                _repository.SetRollover(_category.Id, _kind, Rollover, _today());
            }
            catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
            {
                await _showMessage("Report non enregistré", "Le montant du budget est enregistré, mais l'option de report n'a pas pu l'être.");
            }
        }

        switch (status)
        {
            case BudgetSaveStatus.Saved:
                CloseRequested?.Invoke(true);
                break;
            case BudgetSaveStatus.InvalidAmount:
                AmountError = BudgetMessages.AmountNegative;
                break;
            default:
                await _showMessage("Budget non enregistré", BudgetMessages.For(status));
                CloseRequested?.Invoke(true);
                break;
        }
    }

    private void UpdateEffect()
    {
        var parsed = MoneyParser.Parse(AmountText);
        if (!parsed.IsSuccess || !BudgetRules.IsValidAmount(parsed.Value))
        {
            EffectText = string.Empty;
            return;
        }

        try
        {
            var after = BudgetRules.Evaluate(parsed.Value, _currentSpent).Remaining;
            EffectText = _currentBudget is { } old
                ? $"Reste de la période en cours : {MoneyFormatter.Format(BudgetRules.Evaluate(old, _currentSpent).Remaining)} → {MoneyFormatter.Format(after)}"
                : $"Reste de la période en cours : {MoneyFormatter.Format(after)}";
        }
        catch (OverflowException)
        {
            EffectText = string.Empty;
        }
    }
}
