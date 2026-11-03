using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Accounts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Page « Comptes » : patrimoine total, liste des comptes actifs puis archivés (ordre du dépôt), création et modification.
/// Elle présente ce que <c>Core</c> calcule ; une panne de lecture est annoncée sur la page, sans rien modifier.
/// L'archivage, la réactivation et la suppression arrivent avec les sous-étapes suivantes : aucun bouton n'est affiché avant.
/// </summary>
public partial class AccountsViewModel : ViewModelBase
{
    private readonly AccountRepository _repository;
    private readonly Func<AccountFormViewModel, Task<bool>> _openForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly TimeProvider _clock;

    public AccountsViewModel(
        AccountRepository repository,
        Func<AccountFormViewModel, Task<bool>> openForm,
        Func<string, string, Task> showMessage,
        TimeProvider clock)
    {
        _repository = repository;
        _openForm = openForm;
        _showMessage = showMessage;
        _clock = clock;

        Refresh();
    }

    [ObservableProperty]
    public partial IReadOnlyList<AccountRowViewModel> ActiveRows { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<AccountRowViewModel> ArchivedRows { get; set; } = [];

    [ObservableProperty]
    public partial string TotalText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string TotalCaption { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LoadError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasLoadError { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    [ObservableProperty]
    public partial bool HasAccounts { get; set; }

    [ObservableProperty]
    public partial bool HasArchived { get; set; }

    /// <summary>Relit les comptes dans la base et reconstruit la page.</summary>
    public void Refresh()
    {
        IReadOnlyList<Account> accounts;
        Dictionary<long, string> typeNames;
        try
        {
            typeNames = _repository.GetTypes().ToDictionary(type => type.Id, type => type.Name);
            accounts = _repository.GetAccounts();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            ShowLoadError("Les comptes n'ont pas pu être lus. Aucune donnée n'a été modifiée.");
            return;
        }

        var rows = accounts
            .Select(account => new AccountRowViewModel(account, typeNames.GetValueOrDefault(account.TypeId, string.Empty), row => _ = EditAsync(row)))
            .ToList();
        ActiveRows = rows.Where(row => !row.IsArchived).ToList();
        ArchivedRows = rows.Where(row => row.IsArchived).ToList();

        LoadError = string.Empty;
        HasLoadError = false;
        IsEmpty = rows.Count == 0;
        HasAccounts = rows.Count > 0;
        HasArchived = ArchivedRows.Count > 0;

        BuildTotal(accounts);
    }

    private void BuildTotal(IReadOnlyList<Account> accounts)
    {
        var activeCount = accounts.Count(account => account.State == AccountState.Active);
        var plural = activeCount > 1 ? "comptes" : "compte";
        try
        {
            var total = Patrimony.Total(accounts.Select(account => (account.State, account.InitialBalance)));
            TotalText = MoneyFormatter.Format(total);
            TotalCaption = $"Somme des comptes actifs uniquement · {activeCount} {plural}";
        }
        catch (OverflowException)
        {
            TotalText = "—";
            TotalCaption = "Le total dépasse la capacité de calcul de l'application.";
        }
    }

    private void ShowLoadError(string message)
    {
        ActiveRows = [];
        ArchivedRows = [];
        TotalText = string.Empty;
        TotalCaption = string.Empty;
        LoadError = message;
        HasLoadError = true;
        IsEmpty = false;
        HasAccounts = false;
        HasArchived = false;
    }

    [RelayCommand]
    private async Task NewAccountAsync()
    {
        AccountFormViewModel form;
        try
        {
            form = AccountFormViewModel.ForCreate(_repository, Today, _showMessage);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Formulaire indisponible", "Les types de comptes n'ont pas pu être lus. Rien n'a été modifié.");
            return;
        }

        if (await _openForm(form))
            Refresh();
    }

    private async Task EditAsync(AccountRowViewModel row)
    {
        AccountFormViewModel form;
        try
        {
            form = AccountFormViewModel.ForEdit(_repository, row.Account, Today, _showMessage);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Formulaire indisponible", "Les types de comptes n'ont pas pu être lus. Rien n'a été modifié.");
            return;
        }

        if (await _openForm(form))
            Refresh();
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
