namespace BudgetApp.Core.Accounts;

/// <summary>Alerte visuelle d'un compte (jamais bloquante). L'interface l'affiche avec une icône et un libellé, jamais par la seule couleur.</summary>
public enum AccountAlert
{
    /// <summary>Aucune alerte : le solde n'est pas négatif.</summary>
    None,

    /// <summary>Le solde est négatif, sans dépassement de la limite de découvert (ou sans limite définie).</summary>
    NegativeBalance,

    /// <summary>Le découvert utilisé dépasse strictement la limite : alerte distincte et plus forte.</summary>
    OverdraftExceeded,
}
