namespace BudgetApp.Core.Accounts;

/// <summary>Un type de compte de la bibliothèque de l'utilisateur (par exemple « Livret A »). Son nom est déjà validé et normalisé.</summary>
/// <param name="Id">Identifiant numérique 64 bits, généré automatiquement, jamais affiché.</param>
/// <param name="Name">Nom normalisé (voir <see cref="NameRules"/>).</param>
public sealed record AccountType(long Id, string Name);
