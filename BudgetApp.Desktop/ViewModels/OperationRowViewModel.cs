using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Une ligne de la page Opérations : date, description, détail (catégorie et compte, ou comptes d'un virement, ou solde constaté d'un ajustement),
/// montant et étiquettes. Il présente l'opération telle que <c>Core</c> et le dépôt la fournissent ; il ne calcule aucune règle financière.
/// Le signe du montant et les étiquettes disent le type et l'état : la couleur ne les porte jamais seule.
/// </summary>
public sealed partial class OperationRowViewModel : ViewModelBase
{
    private readonly Func<OperationRowViewModel, Task> _edit;
    private readonly Func<OperationRowViewModel, Task> _delete;

    public OperationRowViewModel(
        Operation operation,
        DateOnly today,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames,
        IReadOnlyDictionary<long, AccountState> accountStates,
        Func<OperationRowViewModel, Task> edit,
        Func<OperationRowViewModel, Task> delete)
    {
        Operation = operation;
        _edit = edit;
        _delete = delete;
        DateText = FrenchDate.Format(operation.Date);
        IsLocked = OperationLock.IsLockedByArchivedAccount(operation, accountStates);
        CanAct = !IsLocked && operation.Type is OperationType.Expense or OperationType.Income or OperationType.Transfer;
        IsPlanned = OperationStatus.StateOn(operation.Date, today) == OperationState.Planned;
        Detail = BuildDetail(operation, accountNames, categoryNames);
        (AmountText, IsIncome, IsExpense) = BuildAmount(operation);
        TypeBadge = operation.Type switch
        {
            OperationType.Transfer => "Virement",
            OperationType.Adjustment => "Ajustement",
            _ => string.Empty,
        };
    }

    public Operation Operation { get; }

    public string Description => Operation.Description;

    public string DateText { get; }

    public string Detail { get; }

    public string AmountText { get; }

    /// <summary>Revenu ou ajustement positif : le montant est mis en valeur en vert (le signe « + » le dit aussi).</summary>
    public bool IsIncome { get; }

    /// <summary>Dépense ou ajustement négatif : le montant est mis en valeur en rouge (le signe « − » le dit aussi).</summary>
    public bool IsExpense { get; }

    /// <summary>« Virement » ou « Ajustement » ; vide pour une dépense ou un revenu.</summary>
    public string TypeBadge { get; }

    public bool HasTypeBadge => TypeBadge.Length > 0;

    /// <summary>Opération datée dans le futur : elle n'affecte pas encore les soldes réels.</summary>
    public bool IsPlanned { get; }

    /// <summary>Un compte de l'opération est archivé : elle n'est ni modifiable ni supprimable tant qu'il l'est (§7.4).</summary>
    public bool IsLocked { get; }

    /// <summary>Les boutons « Modifier » et « Supprimer » sont proposés : dépense, revenu ou virement dont les comptes sont actifs (les ajustements viennent à la sous-étape 7.7).</summary>
    public bool CanAct { get; }

    public string EditLabel => "Modifier l'opération " + Operation.Description;

    public string DeleteLabel => "Supprimer l'opération " + Operation.Description;

    [RelayCommand]
    private Task Edit() => _edit(this);

    [RelayCommand]
    private Task Delete() => _delete(this);

    private static string BuildDetail(
        Operation operation,
        IReadOnlyDictionary<long, string> accountNames,
        IReadOnlyDictionary<long, string> categoryNames)
    {
        switch (operation.Type)
        {
            case OperationType.Transfer:
                var source = operation.DeletedMark == DeletedAccountMark.SourceDeleted
                    ? "Compte d'origine supprimé"
                    : AccountName(operation.AccountId, accountNames);
                var destination = operation.DeletedMark == DeletedAccountMark.DestinationDeleted
                    ? "Compte destinataire supprimé"
                    : AccountName(operation.DestinationAccountId, accountNames);
                return $"{source} → {destination}";

            case OperationType.Adjustment:
                var parts = new List<string> { AccountName(operation.AccountId, accountNames) };
                if (operation.ObservedBalance is { } observed)
                    parts.Add("solde constaté " + MoneyFormatter.Format(observed));
                if (!string.IsNullOrEmpty(operation.Reason))
                    parts.Add("motif : " + operation.Reason);
                return string.Join(" · ", parts);

            default:
                var category = operation.CategoryId is { } id && categoryNames.TryGetValue(id, out var name) ? name : "Sans catégorie";
                return $"{category} · {AccountName(operation.AccountId, accountNames)}";
        }
    }

    private static string AccountName(long? id, IReadOnlyDictionary<long, string> accountNames) =>
        id is { } value && accountNames.TryGetValue(value, out var name) ? name : "Compte inconnu";

    private static (string Text, bool IsIncome, bool IsExpense) BuildAmount(Operation operation)
    {
        var amount = operation.Amount;
        switch (operation.Type)
        {
            case OperationType.Expense:
                return ("−" + MoneyFormatter.Format(amount), false, true);
            case OperationType.Income:
                return ("+" + MoneyFormatter.Format(amount), true, false);
            case OperationType.Adjustment:
                return amount.Sign > 0
                    ? ("+" + MoneyFormatter.Format(amount), true, false)
                    : (MoneyFormatter.Format(amount), false, true);
            default:
                // Un virement n'est ni une dépense ni un revenu : montant sans signe ni couleur.
                return (MoneyFormatter.Format(amount), false, false);
        }
    }
}
