namespace BudgetApp.Core.Operations;

/// <summary>
/// Type d'une opération (§8.1). Les valeurs numériques sont stockées en base : elles ne changent jamais.
/// Une dépense diminue le solde du compte, un revenu l'augmente, un virement déplace de l'argent entre deux comptes de l'utilisateur
/// (ni revenu ni dépense), un ajustement corrige un solde (signé, sans catégorie).
/// </summary>
public enum OperationType
{
    Expense = 0,
    Income = 1,
    Transfer = 2,
    Adjustment = 3,
}
