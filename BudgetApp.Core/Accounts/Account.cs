using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Accounts;

/// <summary>Un compte enregistré. Ses champs sont supposés déjà validés (voir <see cref="AccountValidator"/>).</summary>
/// <param name="Id">Identifiant numérique 64 bits, généré automatiquement, jamais affiché.</param>
/// <param name="Name">Nom normalisé (voir <see cref="NameRules"/>).</param>
/// <param name="TypeId">Identifiant du type de compte (obligatoire).</param>
/// <param name="InitialBalance">Solde initial, positif, nul ou négatif.</param>
/// <param name="CreatedOn">Date de création (date calendaire locale, sans heure), fournie par l'appelant : <c>Core</c> ne lit aucune horloge.</param>
/// <param name="State">Actif ou archivé.</param>
/// <param name="ColorKey">Clé de couleur (voir <see cref="AccountColors"/>), obligatoire.</param>
/// <param name="IconKey">Clé d'icône (voir <see cref="AccountIcons"/>), facultative.</param>
/// <param name="OverdraftLimit">Limite de découvert facultative, positive ou nulle.</param>
public sealed record Account(
    long Id,
    string Name,
    long TypeId,
    Money InitialBalance,
    DateOnly CreatedOn,
    AccountState State,
    string ColorKey,
    string? IconKey,
    Money? OverdraftLimit);
