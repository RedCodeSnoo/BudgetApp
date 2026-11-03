using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Accounts;

/// <summary>
/// Données saisies pour créer ou modifier un compte. Le type de compte n'y figure pas : il est vérifié par l'enregistrement
/// (le type peut être créé en même temps que le compte) et l'unicité du nom l'est aussi, car elle dépend des autres comptes.
/// </summary>
public sealed record AccountInput(
    string? Name,
    Money InitialBalance,
    string? ColorKey,
    string? IconKey,
    Money? OverdraftLimit);
