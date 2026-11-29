using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;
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
        Func<OperationRowViewModel, Task> delete,
        SplitPart? part = null,
        bool hasParts = false,
        IReadOnlyDictionary<long, Category>? categories = null)
    {
        var look = CategoryLooks.ForOperation(operation, categories ?? new Dictionary<long, Category>(), part);
        AvatarColorKey = look.ColorKey;
        AvatarIcon = look.IconKind;
        Operation = operation;
        Part = part;
        _edit = edit;
        _delete = delete;
        DateText = FrenchDate.Format(operation.Date);
        IsLocked = OperationLock.IsLockedByArchivedAccount(operation, accountStates);
        CanAct = !IsLocked;
        IsPlanned = OperationStatus.StateOn(operation.Date, today) == OperationState.Planned;

        // Une sous-opération est présentée comme une ligne à part : son nom, sa catégorie, son montant, et l'opération parente en rappel (§10.2).
        var shown = part is null ? operation : operation with { Description = part.Name, Amount = part.Amount, CategoryId = part.CategoryId };
        Detail = BuildDetail(shown, accountNames, categoryNames);
        (AmountText, IsIncome, IsExpense) = BuildAmount(shown);
        OriginText = part is null ? string.Empty : "↳ " + operation.Description;
        HasDetailBadge = part is null && hasParts;
        TypeBadge = operation.Type switch
        {
            OperationType.Transfer => "Virement",
            OperationType.Adjustment => "Ajustement",
            _ => string.Empty,
        };
    }

    /// <summary>L'opération (l'opération parente pour une sous-opération : c'est elle qui s'ouvre et se modifie).</summary>
    public Operation Operation { get; }

    /// <summary>Couleur et icône de la pastille : celles de la catégorie (flèches pour un virement, balance pour un ajustement).</summary>
    public string AvatarColorKey { get; }

    public string AvatarIcon { get; }

    /// <summary>La sous-opération présentée par cette ligne, ou <c>null</c>.</summary>
    public SplitPart? Part { get; }

    public string Description => Part?.Name ?? Operation.Description;

    /// <summary>« ↳ Courses du samedi » pour une sous-opération ; vide sinon.</summary>
    public string OriginText { get; }

    public bool IsPart => Part is not null;

    /// <summary>Une opération détaillée en sous-opérations porte l'étiquette « Détaillée ».</summary>
    public bool HasDetailBadge { get; }

    /// <summary>Une sous-opération se supprime depuis son opération parente : sa ligne ne propose que « Modifier » (qui ouvre le parent).</summary>
    public bool CanDelete => CanAct && Part is null;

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

    /// <summary>L'opération est pointée (vue sur le relevé de la banque) sur au moins un de ses comptes.</summary>
    public bool IsChecked { get; init; }

    /// <summary>Le projet de l'opération (dépense payée pour un projet, virement de mise de côté ou de reprise), ou vide.</summary>
    public string ProjectName { get; init; } = string.Empty;

    public bool HasProject => ProjectName.Length > 0;

    /// <summary>Un compte de l'opération est archivé : elle n'est ni modifiable ni supprimable tant qu'il l'est (§7.4).</summary>
    public bool IsLocked { get; }

    /// <summary>Les boutons « Modifier » et « Supprimer » sont proposés : n'importe quel type d'opération dont les comptes sont actifs.</summary>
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
