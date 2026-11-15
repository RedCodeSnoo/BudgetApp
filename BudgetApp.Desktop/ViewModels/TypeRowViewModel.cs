using System;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Une ligne de la section « Types de comptes » : nom, nombre de comptes qui l'utilisent, boutons renommer et supprimer.</summary>
public partial class TypeRowViewModel : ViewModelBase
{
    private readonly Func<TypeRowViewModel, Task> _rename;
    private readonly Func<TypeRowViewModel, Task> _delete;

    public TypeRowViewModel(AccountType type, int accountCount, Func<TypeRowViewModel, Task> rename, Func<TypeRowViewModel, Task> delete)
    {
        Type = type;
        AccountCountText = accountCount switch
        {
            0 => "Aucun compte",
            1 => "1 compte",
            _ => accountCount + " comptes",
        };
        _rename = rename;
        _delete = delete;
    }

    public AccountType Type { get; }

    public string Name => Type.Name;

    public bool IsSavings => Type.IsSavings;

    /// <summary>Nombre de comptes, actifs et archivés, qui utilisent le type.</summary>
    public string AccountCountText { get; }

    public string RenameLabel => "Modifier le type " + Type.Name;

    public string DeleteLabel => "Supprimer le type " + Type.Name;

    [RelayCommand]
    private Task RenameAsync() => _rename(this);

    [RelayCommand]
    private Task DeleteAsync() => _delete(this);
}
