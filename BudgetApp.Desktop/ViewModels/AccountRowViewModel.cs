using System;
using System.Threading.Tasks;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Monetary;
using BudgetApp.Desktop.Controls;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Une ligne de la liste des comptes. Il présente ce que <c>Core</c> a calculé (alerte, position par rapport au découvert) ;
/// il ne calcule aucune règle financière. Le solde affiché est le solde réel calculé par <c>Core</c> ; il est vide (« — ») si le calcul dépasse la capacité des montants.
/// </summary>
public partial class AccountRowViewModel : ViewModelBase
{
    // Icône affichée lorsque le compte n'en a pas choisi (l'icône est facultative).
    private const string DefaultIcon = "wallet";

    private readonly Action<AccountRowViewModel> _edit;
    private readonly Action<AccountRowViewModel> _toggleArchive;
    private readonly Action<AccountRowViewModel> _delete;
    private readonly Func<AccountRowViewModel, Task> _adjust;
    private readonly Func<AccountRowViewModel, Task>? _reconcile;

    public AccountRowViewModel(
        Account account,
        Money? realBalance,
        string typeName,
        Action<AccountRowViewModel> edit,
        Action<AccountRowViewModel> toggleArchive,
        Action<AccountRowViewModel> delete,
        Func<AccountRowViewModel, Task> adjust,
        Func<AccountRowViewModel, Task>? reconcile = null)
    {
        Account = account;
        TypeName = typeName;
        _edit = edit;
        _toggleArchive = toggleArchive;
        _delete = delete;
        _adjust = adjust;
        _reconcile = reconcile;
        RealBalance = realBalance;

        if (realBalance is not { } balance)
        {
            BalanceText = "—";
            OverdraftText = "Le solde dépasse la capacité de calcul de l'application.";
            return;
        }

        BalanceText = MoneyFormatter.Format(balance);

        switch (AccountAlerts.Evaluate(balance, account.OverdraftLimit))
        {
            case AccountAlert.NegativeBalance:
                HasAlert = true;
                AlertLevel = AlertBadgeLevel.Warning;
                AlertText = "Solde négatif";
                break;
            case AccountAlert.OverdraftExceeded:
                HasAlert = true;
                AlertLevel = AlertBadgeLevel.Danger;
                AlertText = "Découvert autorisé dépassé";
                break;
        }

        OverdraftText = BuildOverdraftText(balance, account.OverdraftLimit);
    }

    public Account Account { get; }

    /// <summary>Le solde réel calculé par <c>Core</c>, ou <c>null</c> s'il dépasse la capacité des montants.</summary>
    public Money? RealBalance { get; }

    /// <summary>Le bouton « Ajuster le solde » est proposé pour un compte actif : aucune nouvelle opération ne peut concerner un compte archivé (§7.4).</summary>
    public bool CanAdjust => !IsArchived;

    public string AdjustLabel => "Ajuster le solde du compte " + Account.Name;

    /// <summary>Pointage et rapprochement avec le relevé de la banque (compte actif seulement).</summary>
    public bool CanReconcile => _reconcile is not null && !IsArchived;

    public string ReconcileLabel => "Pointer et rapprocher le compte " + Account.Name;

    public string Name => Account.Name;

    public string TypeName { get; }

    public string BalanceText { get; }

    public string ColorKey => Account.ColorKey;

    public string IconKind => Account.IconKey ?? DefaultIcon;

    public bool IsArchived => Account.State == AccountState.Archived;

    /// <summary>Les comptes archivés sont légèrement estompés.</summary>
    public double RowOpacity => IsArchived ? 0.75 : 1.0;

    public bool HasAlert { get; }

    public AlertBadgeLevel AlertLevel { get; } = AlertBadgeLevel.Warning;

    public string AlertText { get; } = string.Empty;

    /// <summary>Position par rapport à la limite de découvert (§7.2) ; vide si le compte n'a pas de limite.</summary>
    public string OverdraftText { get; } = string.Empty;

    public bool HasOverdraftText => OverdraftText.Length > 0;

    public string EditLabel => "Modifier le compte " + Account.Name;

    /// <summary>Infobulle du bouton d'état : « Archiver » pour un compte actif, « Réactiver » pour un compte archivé.</summary>
    public string ToggleArchiveTip => IsArchived ? "Réactiver" : "Archiver";

    /// <summary>Icône du bouton d'état : « archive » pour archiver, « archive-off » pour réactiver.</summary>
    public string ToggleArchiveIcon => IsArchived ? "archive-off" : "archive";

    public string ToggleArchiveLabel => (IsArchived ? "Réactiver le compte " : "Archiver le compte ") + Account.Name;

    public string DeleteLabel => "Supprimer définitivement le compte " + Account.Name;

    [RelayCommand]
    private void Edit() => _edit(this);

    [RelayCommand]
    private Task Adjust() => _adjust(this);

    [RelayCommand]
    private Task Reconcile() => _reconcile?.Invoke(this) ?? Task.CompletedTask;

    [RelayCommand]
    private void ToggleArchive() => _toggleArchive(this);

    [RelayCommand]
    private void Delete() => _delete(this);

    private static string BuildOverdraftText(Money balance, Money? limit)
    {
        if (limit is not { } value)
            return string.Empty;

        OverdraftPosition position;
        try
        {
            position = OverdraftPosition.Of(balance, value);
        }
        catch (OverflowException)
        {
            // Solde égal au plus petit montant possible : la position n'est pas représentable, on n'affiche pas de ligne.
            return string.Empty;
        }

        var head = "Découvert autorisé : " + MoneyFormatter.Format(value) + " · utilisé " + MoneyFormatter.Format(position.Used);
        return position.Exceeded.Sign > 0
            ? head + " · dépassé de " + MoneyFormatter.Format(position.Exceeded)
            : head + " · restant " + MoneyFormatter.Format(position.Remaining);
    }
}
