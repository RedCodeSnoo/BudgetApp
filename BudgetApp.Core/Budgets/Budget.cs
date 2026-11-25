using BudgetApp.Core.Monetary;

namespace BudgetApp.Core.Budgets;

/// <summary>Périodicité d'un budget (§11) : hebdomadaire (lundi à dimanche) ou mensuelle (mois civil).</summary>
public enum BudgetPeriodKind
{
    Weekly = 0,
    Monthly = 1,
}

/// <summary>
/// Une version du montant d'un budget, en vigueur à partir de <paramref name="EffectiveFrom"/> (historique des budgets, §11.1 et point 26(a)).
/// Un montant <c>null</c> marque la fin du budget à partir de cette date (budget supprimé) : les périodes passées gardent leur montant.
/// </summary>
public sealed record BudgetVersion(DateOnly EffectiveFrom, Money? Amount);

/// <summary>Le budget d'une catégorie de dépense pour une périodicité, avec l'historique de ses montants (versions triées ou non).</summary>
public sealed record Budget(long Id, long CategoryId, BudgetPeriodKind Kind, IReadOnlyList<BudgetVersion> Versions, DateOnly? RolloverFrom = null);

/// <summary>État d'une comparaison budget / dépenses (§12.3 : budget respecté, dépassement ; l'absence de budget n'a pas de comparaison).</summary>
public enum BudgetState
{
    Respected,
    Exceeded,
}

/// <summary>
/// Résultat d'une comparaison pour une catégorie et une période (§11.3) : reste = budget − dépenses ; négatif en cas de dépassement.
/// <paramref name="PercentTenths"/> est la consommation en dixièmes de pour cent (452 = 45,2 %), arrondie une seule fois au plus proche,
/// demi s'éloignant de zéro (points 20 et 28) ; <c>null</c> pour un budget à zéro (la division n'a pas de sens).
/// </summary>
public sealed record BudgetStatus(Money Budget, Money Spent, Money Remaining, BudgetState State, long? PercentTenths);
