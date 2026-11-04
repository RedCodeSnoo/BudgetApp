using BudgetApp.Core.Accounts;
using BudgetApp.Core.Categories;

namespace BudgetApp.Core.Operations;

/// <summary>
/// Ce que la validation d'une opération doit connaître du reste de l'application, fourni par l'appelant : la date du jour
/// (<c>Core</c> ne lit aucune horloge), l'état de chaque compte et le type de chaque catégorie.
/// </summary>
/// <param name="Today">Date du jour (date calendaire locale, sans heure).</param>
/// <param name="Accounts">État (actif ou archivé) des comptes existants, par identifiant.</param>
/// <param name="Categories">Type (dépense ou revenu) des catégories existantes, par identifiant.</param>
public sealed record OperationContext(
    DateOnly Today,
    IReadOnlyDictionary<long, AccountState> Accounts,
    IReadOnlyDictionary<long, CategoryKind> Categories);
