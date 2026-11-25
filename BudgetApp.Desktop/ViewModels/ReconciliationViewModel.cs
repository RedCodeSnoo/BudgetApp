using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Import;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une opération du compte dans la fenêtre de rapprochement : cocher la case la pointe (enregistré aussitôt).</summary>
public sealed partial class ReconcileRowViewModel : ViewModelBase
{
    private readonly Action<ReconcileRowViewModel, bool> _changed;
    private bool _loading = true;

    public ReconcileRowViewModel(Operation operation, long accountId, bool isChecked, Action<ReconcileRowViewModel, bool> changed)
    {
        Operation = operation;
        _changed = changed;
        var effect = ImportPlanner.SignedEffect(operation, accountId) ?? 0;
        DateText = FrenchDate.Format(operation.Date);
        Description = operation.Description;
        AmountText = (effect > 0 ? "+" : string.Empty) + MoneyFormatter.Format(Money.FromCents(effect));
        IsIncome = effect > 0;
        IsChecked = isChecked;
        _loading = false;
    }

    public Operation Operation { get; }

    public string DateText { get; }

    public string Description { get; }

    public string AmountText { get; }

    public bool IsIncome { get; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value)
    {
        if (!_loading)
            _changed(this, value);
    }
}

/// <summary>
/// Pointage et rapprochement d'un compte (demande de l'utilisateur du 2026-11-25) : l'utilisateur coche les opérations vues sur son relevé et
/// saisit le solde du relevé ; l'écart doit tomber à zéro pour valider. Le pointage ne modifie aucune opération ni aucun solde. Les calculs viennent
/// de <see cref="Reconciliation"/>.
/// </summary>
public partial class ReconciliationViewModel : ViewModelBase
{
    private readonly ReconciliationRepository _repository;
    private readonly OperationRepository _operations;
    private readonly Account _account;
    private readonly Func<DateOnly> _today;
    private readonly Func<string, string, Task> _showMessage;
    private IReadOnlyList<Operation> _accountOperations = [];
    private HashSet<long> _checked = [];

    public ReconciliationViewModel(
        ReconciliationRepository repository,
        OperationRepository operations,
        Account account,
        Func<DateOnly> today,
        Func<string, string, Task> showMessage)
    {
        _repository = repository;
        _operations = operations;
        _account = account;
        _today = today;
        _showMessage = showMessage;
        Title = "Rapprochement — " + account.Name;
        StatementDateText = FrenchDate.Format(today());
        Load();
    }

    public event Action<bool>? CloseRequested;

    public string Title { get; }

    [ObservableProperty]
    public partial string StatementDateText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StatementBalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HideChecked { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<ReconcileRowViewModel> Rows { get; set; } = [];

    [ObservableProperty]
    public partial string ClearedBalanceText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string GapText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBalanced { get; set; }

    [ObservableProperty]
    public partial bool HasGap { get; set; }

    [ObservableProperty]
    public partial string UncheckedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string InputError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LastText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanValidate { get; set; }

    public bool HasInputError => InputError.Length > 0;

    public bool HasLast => LastText.Length > 0;

    partial void OnStatementDateTextChanged(string value) => Update();

    partial void OnStatementBalanceTextChanged(string value) => Update();

    partial void OnHideCheckedChanged(bool value) => BuildRows();

    partial void OnInputErrorChanged(string value) => OnPropertyChanged(nameof(HasInputError));

    partial void OnLastTextChanged(string value) => OnPropertyChanged(nameof(HasLast));

    [RelayCommand]
    private void Close() => CloseRequested?.Invoke(true);

    [RelayCommand]
    private async Task ValidateAsync()
    {
        if (!TryReadInputs(out var date, out var balance))
            return;
        ReconciliationSaveStatus status;
        try
        {
            status = _repository.Validate(_account.Id, date, balance, _today());
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Rapprochement non enregistré", "Le rapprochement n'a pas pu être enregistré. Le pointage déjà fait est conservé.");
            return;
        }

        if (status == ReconciliationSaveStatus.Saved)
        {
            await _showMessage("Compte rapproché", $"Le solde pointé est égal au solde du relevé du {FrenchDate.Format(date)} ({MoneyFormatter.Format(balance)}).");
            CloseRequested?.Invoke(true);
        }
        else
        {
            await _showMessage("Rapprochement impossible", "Le solde pointé n'est plus égal au solde du relevé. La fenêtre a été actualisée.");
            Load();
        }
    }

    private void Load()
    {
        try
        {
            _accountOperations = _operations.GetOperationsOfAccount(_account.Id);
            _checked = [.. _repository.GetCheckedIds(_account.Id)];
            var last = _repository.GetLast(_account.Id);
            LastText = last is null
                ? string.Empty
                : $"Dernier rapprochement : relevé du {FrenchDate.Format(last.StatementDate)}, solde {MoneyFormatter.Format(last.StatementBalance)}.";
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            InputError = "Les opérations du compte n'ont pas pu être lues.";
            return;
        }

        BuildRows();
        Update();
    }

    private void BuildRows()
    {
        var date = FrenchDate.TryParse(StatementDateText, out var parsed) ? parsed : _today();
        Rows = _accountOperations
            .Where(o => o.Date <= date || _checked.Contains(o.Id))
            .Where(o => !HideChecked || !_checked.Contains(o.Id))
            .Select(o => new ReconcileRowViewModel(o, _account.Id, _checked.Contains(o.Id), OnRowChanged))
            .ToList();
    }

    private void OnRowChanged(ReconcileRowViewModel row, bool isChecked)
    {
        try
        {
            if (!_repository.SetChecked(row.Operation.Id, _account.Id, isChecked, _today()))
            {
                InputError = "Cette opération n'existe plus.";
                return;
            }
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            InputError = "Le pointage n'a pas pu être enregistré.";
            return;
        }

        if (isChecked)
            _checked.Add(row.Operation.Id);
        else
            _checked.Remove(row.Operation.Id);
        Update();
    }

    private bool TryReadInputs(out DateOnly date, out Money balance)
    {
        balance = Money.Zero;
        if (!FrenchDate.TryParse(StatementDateText, out date))
        {
            InputError = "Saisissez la date du relevé au format jj/mm/aaaa.";
            return false;
        }

        var parsed = MoneyParser.Parse(StatementBalanceText);
        if (!parsed.IsSuccess)
        {
            InputError = string.IsNullOrWhiteSpace(StatementBalanceText) ? "Saisissez le solde indiqué sur le relevé." : AccountMessages.For(parsed.Error!.Value);
            return false;
        }

        balance = parsed.Value;
        InputError = string.Empty;
        return true;
    }

    private void Update()
    {
        Money cleared;
        try
        {
            cleared = Reconciliation.ClearedBalance(_account.InitialBalance, _account.Id, _accountOperations, _checked);
        }
        catch (OverflowException)
        {
            InputError = "Le solde dépasse la capacité de calcul de l'application.";
            CanValidate = false;
            return;
        }

        ClearedBalanceText = MoneyFormatter.Format(cleared);
        var hasDate = FrenchDate.TryParse(StatementDateText, out var date);
        var parsed = MoneyParser.Parse(StatementBalanceText);
        if (!hasDate || !parsed.IsSuccess)
        {
            GapText = "—";
            IsBalanced = HasGap = CanValidate = false;
            UncheckedText = string.Empty;
            return;
        }

        var status = Reconciliation.Evaluate(_account.InitialBalance, _account.Id, _accountOperations, _checked, date, parsed.Value);
        GapText = (status.Gap.Sign > 0 ? "+" : string.Empty) + MoneyFormatter.Format(status.Gap);
        IsBalanced = status.IsBalanced;
        HasGap = !status.IsBalanced;
        CanValidate = status.IsBalanced;
        InputError = string.Empty;
        UncheckedText = status.UncheckedCount switch
        {
            0 => "Toutes les opérations jusqu'à la date du relevé sont pointées.",
            1 => "1 opération jusqu'à la date du relevé n'est pas pointée.",
            var n => $"{n} opérations jusqu'à la date du relevé ne sont pas pointées.",
        };
        BuildRowsIfDateChanged(date);
    }

    private DateOnly? _rowsDate;

    private void BuildRowsIfDateChanged(DateOnly date)
    {
        if (_rowsDate == date)
            return;
        _rowsDate = date;
        BuildRows();
    }
}
