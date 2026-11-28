using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Reports;

/// <summary>Un mois d'économies : budget des catégories qui en ont un, ce qu'elles ont dépensé, l'économie (budget − dépenses) et le cumul.</summary>
public sealed record SavingsMonth(DatePeriod Month, Money Budget, Money Spent, Money Saved, Money Cumulative, bool HasBudget)
{
    public bool IsRespected => HasBudget && Saved.Sign >= 0;
}

/// <summary>Découpage d'une période pour le graphique des économies : par jour, par semaine ou par mois.</summary>
public enum SavingsSliceUnit
{
    Day,
    Week,
    Month,
}

/// <summary>Les tranches d'une période (bornées à la période et à aujourd'hui) et leur unité.</summary>
public sealed record SavingsSlices(IReadOnlyList<DatePeriod> Slices, SavingsSliceUnit Unit, bool IsCutAtToday);

/// <summary>Économies d'une catégorie sur plusieurs mois : budget, dépenses, économie, mois avec budget et mois où il a été respecté.</summary>
public sealed record CategorySavings(long CategoryId, Money Budget, Money Spent, Money Saved, int MonthsWithBudget, int MonthsRespected);

/// <summary>
/// Économies réalisées par rapport aux budgets, mois par mois et par catégorie (demande de l'utilisateur du 2026-11-29). Le budget d'un mois est
/// celui des catégories qui ont un budget ce mois-là : budget mensuel, à défaut budgets hebdomadaires au prorata des jours (même règle que pour une
/// période libre, sans le report, pour ne pas compter deux fois un même reste). Seules les dépenses de ces catégories sont comparées.
/// </summary>
public static class BudgetSavings
{
    public static IReadOnlyList<SavingsMonth> ByMonth(
        IReadOnlyList<Budget> budgets, IReadOnlyList<SpendingLine> lines, IReadOnlyList<DatePeriod> months, long? categoryId = null,
        ReportPeriodKind kind = ReportPeriodKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(months);
        var categories = budgets.Select(b => b.CategoryId).Distinct().Where(id => categoryId is null || id == categoryId).ToList();
        var result = new List<SavingsMonth>();
        Int128 cumulative = 0;
        foreach (var month in months)
        {
            Int128 budget = 0, spent = 0;
            var any = false;
            foreach (var id in categories)
            {
                if (SpendingReport.BudgetOver(kind, budgets, id, month) is not { } amount)
                    continue;
                any = true;
                budget += amount.Cents;
                spent += SpendingLines.Total(lines, month, id).Cents;
            }

            var saved = budget - spent;
            cumulative += saved;
            result.Add(new SavingsMonth(month, ToMoney(budget), ToMoney(spent), ToMoney(saved), ToMoney(cumulative), any));
        }

        return result;
    }

    /// <summary>Budget et dépenses additionnés sur toutes les tranches.</summary>
    public static (Money Budget, Money Spent) Totals(IEnumerable<SavingsMonth> months)
    {
        ArgumentNullException.ThrowIfNull(months);
        Int128 budget = 0, spent = 0;
        foreach (var month in months)
        {
            budget += month.Budget.Cents;
            spent += month.Spent.Cents;
        }

        return (ToMoney(budget), ToMoney(spent));
    }

    /// <summary>Économies par catégorie sur les mois donnés, de la plus grosse économie au plus gros dépassement.</summary>
    public static IReadOnlyList<CategorySavings> ByCategory(
        IReadOnlyList<Budget> budgets, IReadOnlyList<SpendingLine> lines, IReadOnlyList<DatePeriod> months, ReportPeriodKind kind = ReportPeriodKind.Custom)
    {
        ArgumentNullException.ThrowIfNull(budgets);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(months);
        var result = new List<CategorySavings>();
        foreach (var id in budgets.Select(b => b.CategoryId).Distinct())
        {
            Int128 budget = 0, spent = 0;
            int withBudget = 0, respected = 0;
            foreach (var month in months)
            {
                if (SpendingReport.BudgetOver(kind, budgets, id, month) is not { } amount)
                    continue;
                var monthSpent = SpendingLines.Total(lines, month, id);
                withBudget++;
                if (monthSpent <= amount)
                    respected++;
                budget += amount.Cents;
                spent += monthSpent.Cents;
            }

            if (withBudget > 0)
                result.Add(new CategorySavings(id, ToMoney(budget), ToMoney(spent), ToMoney(budget - spent), withBudget, respected));
        }

        return result.OrderByDescending(c => c.Saved.Cents).ThenBy(c => c.CategoryId).ToList();
    }

    /// <summary>
    /// Découpe la période choisie pour suivre les économies (demande de l'utilisateur du 2026-11-29 : la section suit la période de la page).
    /// Semaine → jours ; mois → semaines du lundi au dimanche ; année → mois ; période personnalisée → mois à partir de 62 jours, sinon semaines.
    /// Les tranches sont coupées aux bornes de la période et s'arrêtent à aujourd'hui : un budget de jours pas encore passés ne compte pas comme
    /// économisé (le budget d'une tranche incomplète est compté au prorata de ses jours). Aucune tranche si la période commence après aujourd'hui.
    /// </summary>
    public static SavingsSlices Slice(ReportPeriodKind kind, DatePeriod period, DateOnly today)
    {
        var unit = kind switch
        {
            ReportPeriodKind.Week => SavingsSliceUnit.Day,
            ReportPeriodKind.Month => SavingsSliceUnit.Week,
            ReportPeriodKind.Year => SavingsSliceUnit.Month,
            _ => period.DayCount >= 62 ? SavingsSliceUnit.Month : SavingsSliceUnit.Week,
        };
        if (period.Start > today)
            return new SavingsSlices([], unit, false);

        var end = period.End < today ? period.End : today;
        var slices = new List<DatePeriod>();
        var day = period.Start;
        while (day <= end)
        {
            var whole = unit switch
            {
                SavingsSliceUnit.Day => new DatePeriod(day, day),
                SavingsSliceUnit.Week => CalendarPeriods.WeekContaining(day),
                _ => CalendarPeriods.MonthContaining(day),
            };
            var sliceEnd = whole.End < end ? whole.End : end;
            slices.Add(new DatePeriod(day, sliceEnd));
            if (sliceEnd == DateOnly.MaxValue)
                break;
            day = sliceEnd.AddDays(1);
        }

        return new SavingsSlices(slices, unit, end < period.End);
    }

    /// <summary>Les <paramref name="count"/> mois civils qui se terminent par le mois contenant <paramref name="lastDate"/>, du plus ancien au plus récent.</summary>
    public static IReadOnlyList<DatePeriod> MonthsEndingWith(DateOnly lastDate, int count)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        var months = new List<DatePeriod>();
        var month = CalendarPeriods.MonthContaining(lastDate);
        for (var i = 0; i < count; i++)
        {
            months.Insert(0, month);
            if (month.Start == DateOnly.MinValue)
                break;
            month = CalendarPeriods.MonthContaining(month.Start.AddDays(-1));
        }

        return months;
    }

    private static Money ToMoney(Int128 value)
    {
        if (value > long.MaxValue || value < long.MinValue)
            throw new OverflowException("Un total d'économies dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)value);
    }
}
