using BudgetApp.Core.Accounts;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Categories;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Core.Forecasts;

/// <summary>Origine d'un montant prévu : opération planifiée, occurrence d'une série, ou estimation tirée de l'historique.</summary>
public enum ForecastSource
{
    Planned = 0,
    Recurring = 1,
    Estimate = 2,
}

/// <summary>Un mouvement prévu. Pour un virement, <see cref="DestinationAccountId"/> est renseigné.</summary>
public sealed record ForecastEvent(
    DateOnly Date,
    OperationType Type,
    long? AccountId,
    long? DestinationAccountId,
    long? CategoryId,
    Money Amount,
    ForecastSource Source,
    string Label);

/// <summary>Données nécessaires au calcul. <see cref="SeriesOperationIds"/> : opérations créées par une série (exclues des moyennes).</summary>
public sealed record ForecastInput(
    IReadOnlyList<Account> Accounts,
    IReadOnlyList<Operation> Operations,
    IReadOnlyDictionary<long, IReadOnlyList<SplitPart>> Splits,
    IReadOnlyList<Series> Series,
    IReadOnlySet<long> SeriesOperationIds,
    IReadOnlyList<Category> Categories,
    IReadOnlyList<Budget> Budgets,
    DateOnly Today,
    int HorizonMonths,
    long? AccountId = null);

/// <summary>Un mois de prévision : revenus et dépenses connus (planifiés et récurrents) et estimés, virements (vue d'un compte), cash flow.</summary>
public sealed record ForecastMonth(
    DatePeriod Month,
    Money KnownIncome,
    Money KnownExpense,
    Money EstimatedIncome,
    Money EstimatedExpense,
    Money TransfersIn,
    Money TransfersOut,
    Money CashFlow,
    Money EndBalance,
    bool IsPartial)
{
    /// <summary>Variation du solde sur le mois : revenus − dépenses (cash flow) + virements reçus − virements envoyés.</summary>
    public Money BalanceChange => CashFlow + TransfersIn - TransfersOut;
}

/// <summary>Avertissement : solde prévisionnel d'un compte négatif ou sous sa limite de découvert, à la première date concernée (§13.6).</summary>
public sealed record ForecastAlert(long AccountId, DateOnly Date, Money Balance, bool OverdraftExceeded);

/// <summary>
/// Prévision d'une catégorie de dépense (§13.1, §13.2) : moyenne mensuelle (hors occurrences récurrentes), budget mensuel en vigueur et économie
/// moyenne, puis sur les mois complets de l'horizon : dépenses prévues (moyenne × mois + montants connus de la catégorie), budget correspondant et
/// économie prévue. <see cref="Category"/> <c>null</c> : sans catégorie.
/// </summary>
public sealed record CategoryForecast(
    Category? Category,
    Money? MonthlyAverage,
    Money? MonthlyBudget,
    Money? MonthlySaving,
    Money ForecastFullMonths,
    Money? BudgetFullMonths,
    Money? SavingFullMonths);

/// <summary>Une série récurrente vue sur l'horizon : prochaine date, nombre d'occurrences et total (§13.5).</summary>
public sealed record RecurringForecast(Series Series, DateOnly NextDate, int Count, Money Total);

/// <summary>Comparaison d'un mois passé : réel, et ce que la méthode de la moyenne aurait estimé a posteriori (décision D14.7).</summary>
public sealed record ForecastCheck(DatePeriod Month, Money RealIncome, Money RealExpense, Money? EstimatedIncome, Money? EstimatedExpense);

/// <summary>Résultat d'une prévision.</summary>
public sealed record ForecastResult(
    DatePeriod Horizon,
    int HistoryMonths,
    Money RealBalance,
    Money ForecastBalance,
    Money TotalIncome,
    Money TotalExpense,
    Money CashFlow,
    IReadOnlyList<ForecastMonth> Months,
    IReadOnlyList<ForecastAlert> Alerts,
    IReadOnlyList<CategoryForecast> Categories,
    IReadOnlyList<RecurringForecast> RecurringExpenses,
    IReadOnlyList<RecurringForecast> RecurringIncomes,
    IReadOnlyList<RecurringForecast> RecurringTransfers,
    IReadOnlyList<ForecastCheck> Checks,
    IReadOnlyList<ForecastEvent> Events)
{
    /// <summary>Aucune série, aucune opération planifiée et aucun historique : la page affiche un état vide, sans fausses données.</summary>
    /// <summary>Total des virements reçus par le périmètre (depuis un compte hors périmètre) sur l'horizon.</summary>
    public Money TotalTransfersIn => Total(m => m.TransfersIn);

    /// <summary>Total des virements envoyés hors du périmètre sur l'horizon.</summary>
    public Money TotalTransfersOut => Total(m => m.TransfersOut);

    private Money Total(Func<ForecastMonth, Money> select)
    {
        var total = Money.Zero;
        foreach (var month in Months)
            total += select(month);
        return total;
    }

    public bool IsEmpty => Events.Count == 0 && HistoryMonths == 0;
}
