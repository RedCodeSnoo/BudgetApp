using System;
using System.Threading.Tasks;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Une ligne de la page Budgets : catégorie, budget, dépenses, reste, consommation et état. L'état est toujours écrit (« Respecté », « Dépassé »,
/// « Sans budget ») : la couleur ne le porte jamais seule (§12.3). Les calculs viennent de <c>Core</c> (<see cref="BudgetOverview"/>).
/// </summary>
public sealed partial class BudgetRowViewModel : ViewModelBase
{
    private readonly Func<BudgetRowViewModel, Task> _edit;
    private readonly Func<BudgetRowViewModel, Task> _remove;

    public BudgetRowViewModel(BudgetLine line, bool canEdit, Func<BudgetRowViewModel, Task> edit, Func<BudgetRowViewModel, Task> remove)
    {
        Line = line;
        CanEdit = canEdit;
        _edit = edit;
        _remove = remove;

        Name = line.Category.State == CategoryState.Inactive ? line.Category.Name + " (inactive)" : line.Category.Name;
        AvatarColorKey = line.Category.ColorKey ?? "gray";
        AvatarIcon = line.Category.IconKey ?? "tag";
        // Niveau d'affichage : sous 80 % du budget, entre 80 % et 100 %, au-delà (toujours doublé du texte « Respecté » / « Dépassé »).
        if (line.Status is { } level)
        {
            IsOver = level.State == BudgetState.Exceeded;
            IsWarn = !IsOver && level.PercentTenths is >= 800;
            IsOk = !IsOver && !IsWarn;
        }
        SpentText = MoneyFormatter.Format(line.Spent);
        if (line.Status is { } status)
        {
            // Le budget affiché est celui que l'utilisateur a fixé ; un report est écrit à part, avec le budget disponible qui en résulte
            // (correction du 2026-11-29 : « 95,77 € / 79,82 € » sans explication laissait croire à un budget de 79,82 €).
            BudgetText = MoneyFormatter.Format(line.Budget ?? status.Budget);
            if (line.Carry.Sign != 0 && line.Budget is { } amount)
                CarryText = $"{MoneyFormatter.Format(amount)} {(line.Carry.Sign > 0 ? "+" : "−")} report {MoneyFormatter.Format(line.Carry.Sign > 0 ? line.Carry : -line.Carry)} = {MoneyFormatter.Format(status.Budget)} disponibles";
            RemainingText = MoneyFormatter.Format(status.Remaining);
            BalanceText = status.State == BudgetState.Exceeded
                ? "Dépassé de " + MoneyFormatter.Format(-status.Remaining)
                : "Reste " + MoneyFormatter.Format(status.Remaining);
            HomeCaption = status.State == BudgetState.Exceeded ? BalanceText : "Respecté · reste " + MoneyFormatter.Format(status.Remaining);
            PercentText = status.PercentTenths is { } tenths ? PercentFormatter.FormatTenths(tenths) : "—";
            IsExceeded = status.State == BudgetState.Exceeded;
            StateText = IsExceeded ? "Dépassé" : "Respecté";
            // Barre de consommation, plafonnée à 100 % pour l'affichage ; le dépassement est dit par le texte et le reste négatif.
            Progress = status.PercentTenths is { } value ? Math.Clamp(value / 10.0, 0, 100) : (IsExceeded ? 100 : 0);
        }
        else
        {
            BudgetText = "Aucun budget";
            RemainingText = string.Empty;
            PercentText = string.Empty;
            StateText = "Sans budget";
        }
    }

    public BudgetLine Line { get; }

    public string AvatarColorKey { get; }

    public string AvatarIcon { get; }

    /// <summary>Moins de 80 % du budget consommé.</summary>
    public bool IsOk { get; }

    /// <summary>Entre 80 % et 100 % du budget consommé.</summary>
    public bool IsWarn { get; }

    /// <summary>Budget dépassé.</summary>
    public bool IsOver { get; }

    public string Name { get; }

    /// <summary>Détail du budget disponible quand un report s'applique : « 300,00 € + report 50,00 € ».</summary>
    public string CarryText { get; } = string.Empty;

    public bool HasCarry => CarryText.Length > 0;

    public string BudgetText { get; }

    public string SpentText { get; }

    public string RemainingText { get; }

    /// <summary>« Reste 14,63 € » ou « Dépassé de 15,95 € » : jamais de « reste » négatif.</summary>
    public string BalanceText { get; } = string.Empty;

    /// <summary>Ligne du tableau de bord : « Respecté · reste 14,63 € » ou « Dépassé de 15,95 € ».</summary>
    public string HomeCaption { get; } = string.Empty;

    public string PercentText { get; }

    public string StateText { get; }

    public bool HasBudget => Line.Status is not null;

    public bool IsExceeded { get; }

    public bool IsRespected => HasBudget && !IsExceeded;

    /// <summary>Consommation pour la barre (0 à 100) ; présentation seulement.</summary>
    public double Progress { get; }

    /// <summary>Le budget se définit ou se modifie pour la période en cours et les suivantes (pas pour une période passée).</summary>
    public bool CanEdit { get; }

    public bool CanRemove => CanEdit && HasBudget;

    public string EditText => HasBudget ? "Modifier" : "Définir un budget";

    public string EditLabel => (HasBudget ? "Modifier le budget de " : "Définir un budget pour ") + Line.Category.Name;

    public string RemoveLabel => "Supprimer le budget de " + Line.Category.Name;

    [RelayCommand]
    private Task Edit() => _edit(this);

    [RelayCommand]
    private Task Remove() => _remove(this);
}
