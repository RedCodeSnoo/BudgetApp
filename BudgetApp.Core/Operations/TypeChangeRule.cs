namespace BudgetApp.Core.Operations;

/// <summary>Issue d'un changement de type d'une opération.</summary>
public enum TypeChangeOutcome
{
    /// <summary>Le type ne change pas.</summary>
    Unchanged,

    /// <summary>Le changement est autorisé, sans autre effet.</summary>
    Allowed,

    /// <summary>Le changement est autorisé, mais la catégorie, incompatible avec le nouveau type, est retirée : l'utilisateur doit en être averti avant l'enregistrement.</summary>
    AllowedClearingCategory,

    /// <summary>Le changement est refusé : l'utilisateur supprime puis recrée l'opération.</summary>
    Refused,
}

/// <summary>
/// Changement de type d'une opération (point 34 du §28, version 2.9) : dépense ↔ revenu autorisé (le montant reste strictement positif) ;
/// une catégorie devenue incompatible est retirée, avec un message affiché avant l'enregistrement, jamais en silence ;
/// vers ou depuis un virement ou un ajustement : refusé (ils n'ont ni les mêmes champs ni les mêmes règles).
/// </summary>
public static class TypeChangeRule
{
    public static TypeChangeOutcome Evaluate(OperationType from, OperationType to, bool hasCategory)
    {
        if (from == to)
            return TypeChangeOutcome.Unchanged;

        var bothExpenseOrIncome = (from is OperationType.Expense or OperationType.Income) && (to is OperationType.Expense or OperationType.Income);
        if (!bothExpenseOrIncome)
            return TypeChangeOutcome.Refused;

        // Une dépense n'a qu'une catégorie de dépense et un revenu qu'une catégorie de revenu : si elle existe, elle devient incompatible.
        return hasCategory ? TypeChangeOutcome.AllowedClearingCategory : TypeChangeOutcome.Allowed;
    }
}
