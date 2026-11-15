namespace BudgetApp.Core.Accounts;

/// <summary>Un type de compte de la bibliothèque de l'utilisateur (par exemple « Livret A »). Son nom est déjà validé et normalisé.</summary>
/// <param name="Id">Identifiant numérique 64 bits, généré automatiquement, jamais affiché.</param>
/// <param name="Name">Nom normalisé (voir <see cref="NameRules"/>).</param>
/// <param name="IsSavings">Vrai pour un type d'épargne : ses comptes sont des comptes d'épargne (§7.1, décision D12.1).</param>
public sealed record AccountType(long Id, string Name, bool IsSavings = false);
