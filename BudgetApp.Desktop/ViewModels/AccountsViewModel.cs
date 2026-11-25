using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Savings;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Operations;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Page « Comptes » : patrimoine total, liste des comptes actifs puis archivés (ordre du dépôt), création et modification.
/// Les soldes sont les soldes réels que <c>Core</c> calcule (solde initial et opérations effectives jusqu'à aujourd'hui) ; une panne de lecture est annoncée sur la page, sans rien modifier.
/// Elle archive, réactive et supprime les comptes, chaque fois après une fenêtre de confirmation distincte.
/// </summary>
public partial class AccountsViewModel : ViewModelBase, IRefreshablePage
{
    private readonly AccountRepository _repository;
    private readonly OperationRepository _operations;
    private readonly Func<AccountFormViewModel, Task<bool>> _openForm;
    private readonly Func<TypeFormViewModel, Task<bool>> _openTypeForm;
    private readonly Func<string, string, Task> _showMessage;
    private readonly Func<string, string, Task<bool>> _confirmDeletion;
    private readonly Func<string, string, string, Task<bool>> _confirmChange;
    private readonly Func<string, string, string, Task<bool>> _confirmAccountDeletion;
    private readonly Func<OperationFormViewModel, Task<bool>> _openOperationForm;
    private readonly Func<string, string, Task<bool>> _confirmNegativeBalance;
    private readonly TimeProvider _clock;

    public AccountsViewModel(
        AccountRepository repository,
        OperationRepository operations,
        Func<AccountFormViewModel, Task<bool>> openForm,
        Func<TypeFormViewModel, Task<bool>> openTypeForm,
        Func<string, string, Task> showMessage,
        Func<string, string, Task<bool>> confirmDeletion,
        Func<string, string, string, Task<bool>> confirmChange,
        Func<string, string, string, Task<bool>> confirmAccountDeletion,
        Func<OperationFormViewModel, Task<bool>> openOperationForm,
        Func<string, string, Task<bool>> confirmNegativeBalance,
        TimeProvider clock)
    {
        _repository = repository;
        _operations = operations;
        _openForm = openForm;
        _openTypeForm = openTypeForm;
        _showMessage = showMessage;
        _confirmDeletion = confirmDeletion;
        _confirmChange = confirmChange;
        _confirmAccountDeletion = confirmAccountDeletion;
        _openOperationForm = openOperationForm;
        _confirmNegativeBalance = confirmNegativeBalance;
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

    /// <summary>Sous-totaux « Comptes courants » et « Épargne » (§7), affichés dès qu'un type d'épargne existe.</summary>
    [ObservableProperty]
    public partial string SplitText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSplit { get; set; }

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

    /// <summary>Les types de comptes, dans l'ordre du dépôt, avec le nombre de comptes qui les utilisent.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<TypeRowViewModel> TypeRows { get; set; } = [];

    /// <summary>La section « Types de comptes » n'apparaît que s'il existe au moins un type.</summary>
    [ObservableProperty]
    public partial bool HasTypes { get; set; }

    /// <summary>Relit les comptes dans la base et reconstruit la page.</summary>
    public void Refresh()
    {
        IReadOnlyList<Account> accounts;
        IReadOnlyList<Operation> operations;
        IReadOnlyList<AccountType> types;
        Dictionary<long, string> typeNames;
        try
        {
            types = _repository.GetTypes();
            typeNames = types.ToDictionary(type => type.Id, type => type.Name);
            accounts = _repository.GetAccounts();
            operations = _operations.GetOperations();
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            ShowLoadError("Les comptes n'ont pas pu être lus. Aucune donnée n'a été modifiée.");
            return;
        }

        var today = Today();
        var balances = accounts.ToDictionary(account => account.Id, account => RealBalance(account, operations, today));
        var rows = accounts
            .Select(account => new AccountRowViewModel(account, balances[account.Id], typeNames.GetValueOrDefault(account.TypeId, string.Empty), row => _ = EditAsync(row), row => _ = ToggleArchiveAsync(row), row => _ = DeleteAccountAsync(row), AdjustAsync, OpenReconciliation is null ? null : ReconcileAsync))
            .ToList();
        ActiveRows = rows.Where(row => !row.IsArchived).ToList();
        ArchivedRows = rows.Where(row => row.IsArchived).ToList();

        LoadError = string.Empty;
        HasLoadError = false;
        IsEmpty = rows.Count == 0;
        HasAccounts = rows.Count > 0;
        HasArchived = ArchivedRows.Count > 0;

        TypeRows = types
            .Select(type => new TypeRowViewModel(type, AccountTypeUsage.GetBlockingAccounts(type.Id, accounts).Count, RenameTypeAsync, DeleteTypeAsync))
            .ToList();
        HasTypes = types.Count > 0;

        BuildTotal(accounts, balances);
        BuildSplit(accounts, types, operations, today);
    }

    private void BuildSplit(IReadOnlyList<Account> accounts, IReadOnlyList<AccountType> types, IReadOnlyList<Operation> operations, DateOnly today)
    {
        HasSplit = types.Any(type => type.IsSavings);
        if (!HasSplit)
        {
            SplitText = string.Empty;
            return;
        }

        try
        {
            var split = SavingsOverview.Split(accounts, SavingsOverview.SavingsAccountIds(accounts, types), operations, today);
            SplitText = $"Comptes courants : {MoneyFormatter.Format(split.Current)} · Épargne : {MoneyFormatter.Format(split.Savings)}";
        }
        catch (OverflowException)
        {
            SplitText = "Les sous-totaux dépassent la capacité de calcul de l'application.";
        }
    }

    /// <summary>Le solde réel d'un compte (<c>Core</c>) ; <c>null</c> si le calcul dépasse la capacité des montants.</summary>
    private static Money? RealBalance(Account account, IReadOnlyList<Operation> operations, DateOnly today)
    {
        try
        {
            return BalanceCalculator.RealBalance(account.InitialBalance, account.Id, operations, today);
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    private void BuildTotal(IReadOnlyList<Account> accounts, Dictionary<long, Money?> balances)
    {
        var activeCount = accounts.Count(account => account.State == AccountState.Active);
        var plural = activeCount > 1 ? "comptes" : "compte";
        try
        {
            if (accounts.Any(account => balances[account.Id] is null))
                throw new OverflowException();

            var total = Patrimony.Total(accounts.Select(account => (account.State, balances[account.Id]!.Value)));
            TotalText = MoneyFormatter.Format(total);
            TotalCaption = $"Somme des soldes réels des comptes actifs uniquement · {activeCount} {plural}";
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
        TypeRows = [];
        HasTypes = false;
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
            form = AccountFormViewModel.ForEdit(_repository, _operations, row.Account, Today, _showMessage);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Formulaire indisponible", "Les types de comptes n'ont pas pu être lus. Rien n'a été modifié.");
            return;
        }

        if (await _openForm(form))
            Refresh();
    }

    /// <summary>
    /// Ouvre le formulaire d'ajustement du solde du compte (type et compte imposés, solde constaté prérempli avec le solde réel actuel).
    /// L'ajustement est créé par le formulaire, avec les règles de la page Opérations ; la page se relit ensuite.
    /// </summary>
    /// <summary>Ouvre la fenêtre de pointage et de rapprochement d'un compte (donnée par la composition ; absente : bouton masqué).</summary>
    public Func<Core.Accounts.Account, Task>? OpenReconciliation { get; set; }

    private async Task ReconcileAsync(AccountRowViewModel row)
    {
        if (OpenReconciliation is null)
            return;
        await OpenReconciliation(row.Account);
        Refresh();
    }

    private async Task AdjustAsync(AccountRowViewModel row)
    {
        var form = OperationFormViewModel.ForAdjustment(_operations, row.Account, row.RealBalance, Today, _showMessage, _confirmNegativeBalance);
        if (await _openOperationForm(form))
            Refresh();
    }

    /// <summary>
    /// Archive un compte actif ou réactive un compte archivé, après une confirmation dans une fenêtre distincte.
    /// Annuler ou fermer la fenêtre ne modifie rien. Une panne de stockage est annoncée sans rien modifier.
    /// </summary>
    private async Task ToggleArchiveAsync(AccountRowViewModel row)
    {
        var archiving = !row.IsArchived;
        var confirmed = archiving
            ? await _confirmChange("Archiver le compte", AccountMessages.ArchiveMessage(row.Name), "Archiver")
            : await _confirmChange("Réactiver le compte", AccountMessages.ReactivateMessage(row.Name), "Réactiver");
        if (!confirmed)
            return;

        var failureTitle = archiving ? "Compte non archivé" : "Compte non réactivé";
        try
        {
            var result = archiving ? _repository.Archive(row.Account.Id) : _repository.Reactivate(row.Account.Id);
            if (result == AccountChange.NotFound)
                await _showMessage(failureTitle, AccountMessages.AccountGone);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage(
                failureTitle,
                (archiving ? "Le compte n'a pas pu être archivé." : "Le compte n'a pas pu être réactivé.") + " Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    /// <summary>
    /// Supprime définitivement un compte, actif ou archivé, après la confirmation renforcée (saisie du nom).
    /// Annuler ou fermer la fenêtre ne modifie rien. Une panne de stockage est annoncée sans rien modifier.
    /// </summary>
    private async Task DeleteAccountAsync(AccountRowViewModel row)
    {
        AccountDeletionSummary summary;
        try
        {
            summary = AccountDeletionSummary.Of(row.Account.Id, _operations.GetOperationsOfAccount(row.Account.Id));
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Compte non supprimé", "Les opérations du compte n'ont pas pu être lues. Rien n'a été modifié.");
            return;
        }

        if (!await _confirmAccountDeletion("Supprimer définitivement le compte", AccountMessages.DeleteMessage(row.Name, summary), row.Name))
            return;

        try
        {
            if (!_repository.DeleteAccount(row.Account.Id))
                await _showMessage("Compte non supprimé", AccountMessages.AccountGone);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Compte non supprimé", "Le compte n'a pas pu être supprimé. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    [RelayCommand]
    private async Task NewTypeAsync()
    {
        if (await _openTypeForm(TypeFormViewModel.ForCreate(_repository, _showMessage)))
            Refresh();
    }

    private async Task RenameTypeAsync(TypeRowViewModel row)
    {
        if (await _openTypeForm(TypeFormViewModel.ForRename(_repository, row.Type, _showMessage)))
            Refresh();
    }

    /// <summary>
    /// Supprime un type inutilisé après confirmation. Un type utilisé par un compte, actif ou archivé, n'est jamais supprimé :
    /// un message présente les comptes concernés. Une panne de stockage est annoncée sans rien modifier.
    /// </summary>
    private async Task DeleteTypeAsync(TypeRowViewModel row)
    {
        try
        {
            var blocking = AccountTypeUsage.GetBlockingAccounts(row.Type.Id, _repository.GetAccounts());
            if (blocking.Count > 0)
            {
                await _showMessage("Type utilisé", AccountMessages.TypeInUse(row.Name, blocking));
                return;
            }

            if (!await _confirmDeletion("Supprimer le type", $"Le type « {row.Name} » ne sera plus proposé. Aucun compte ne l'utilise."))
                return;

            var result = _repository.DeleteType(row.Type.Id);
            if (result.Status == TypeDeleteStatus.InUse)
                await _showMessage("Type utilisé", AccountMessages.TypeInUse(row.Name, result.BlockingAccounts));
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Type non supprimé", "Le type n'a pas pu être supprimé. Rien n'a été modifié.");
            return;
        }

        Refresh();
    }

    private DateOnly Today() => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
}
