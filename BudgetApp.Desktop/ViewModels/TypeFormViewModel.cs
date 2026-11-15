using System;
using System.IO;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Infrastructure.Accounts;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Fenêtre de création ou de renommage d'un type de compte : un seul champ, « Nom du type ». Les règles de nom (obligatoire,
/// 50 caractères, espaces, unicité sans casse, accents significatifs) sont celles de <c>Core</c> et du dépôt ;
/// ici, seulement l'affichage des refus. Un refus ou une panne n'écrit rien. Renommer un type renomme le type de tous les comptes qui l'utilisent.
/// </summary>
public partial class TypeFormViewModel : ViewModelBase
{
    private readonly AccountRepository _repository;
    private readonly Func<string, string, Task> _showMessage;
    private readonly AccountType? _editing;

    private TypeFormViewModel(AccountRepository repository, AccountType? editing, Func<string, string, Task> showMessage)
    {
        _repository = repository;
        _editing = editing;
        _showMessage = showMessage;

        Title = editing is null ? "Nouveau type" : "Modifier le type";
        Name = editing?.Name ?? string.Empty;
        IsSavings = editing?.IsSavings ?? false;
    }

    /// <summary>Demande la fermeture de la fenêtre : <c>true</c> si quelque chose a été enregistré, <c>false</c> sinon.</summary>
    public event Action<bool>? CloseRequested;

    public static TypeFormViewModel ForCreate(AccountRepository repository, Func<string, string, Task> showMessage) =>
        new(repository, null, showMessage);

    public static TypeFormViewModel ForRename(AccountRepository repository, AccountType type, Func<string, string, Task> showMessage) =>
        new(repository, type, showMessage);

    public string Title { get; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>Type d'épargne : ses comptes sont suivis sur la page Épargne et comptés dans le sous-total « Épargne » (décision D12.1).</summary>
    [ObservableProperty]
    public partial bool IsSavings { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameError))]
    public partial string NameError { get; set; } = string.Empty;

    public bool HasNameError => NameError.Length > 0;

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private async Task SaveAsync()
    {
        NameError = string.Empty;

        TypeSaveResult result;
        try
        {
            result = _editing is null
                ? _repository.CreateType(Name, IsSavings)
                : _repository.RenameType(_editing.Id, Name, IsSavings);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            await _showMessage("Type non enregistré", "Le type n'a pas pu être enregistré. Rien n'a été modifié.");
            return;
        }

        switch (result.Status)
        {
            case TypeSaveStatus.Saved:
                CloseRequested?.Invoke(true);
                break;
            case TypeSaveStatus.InvalidName:
                NameError = AccountMessages.ForTypeFormName(result.NameError);
                break;
            case TypeSaveStatus.DuplicateName:
                NameError = AccountMessages.DuplicateTypeName;
                break;
            case TypeSaveStatus.NotFound:
                await _showMessage("Type introuvable", "Ce type n'existe plus. La liste va être actualisée.");
                CloseRequested?.Invoke(true);
                break;
        }
    }
}
