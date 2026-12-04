using System;
using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Accounts;
using BudgetApp.Core.Forecasts;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;
using BudgetApp.Core.Reports;
using BudgetApp.Desktop.Controls.Charts;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un mois des graphiques de prévision : solde en fin de mois (ou aujourd'hui), entrées, sorties, variation, prévu ou réel.</summary>
public sealed record ForecastChartMonth(DatePeriod Month, string Label, Money Balance, Money In, Money Out, Money Change, bool Predicted, bool IsCurrent,
    string InText, string OutText);

/// <summary>
/// Graphiques de la page Prévisions et de leur vue agrandie (demande de l'utilisateur du 2026-12-04). Les mois passés sont réels (opérations
/// effectives), le mois en cours additionne le réel jusqu'à aujourd'hui et la prévision du reste du mois, les mois futurs viennent du moteur de
/// prévision (opérations prévues, récurrentes et habitudes). Aucun calcul financier ici : seulement l'assemblage des résultats de Core.
/// </summary>
public static class ForecastChartData
{
    /// <summary>
    /// Les mois de <paramref name="first"/> à <paramref name="last"/> (inclus) pour un compte ou tous les comptes actifs. Les mois futurs sont
    /// calculés par <see cref="ForecastEngine"/> avec un horizon suffisant (dix ans au plus).
    /// </summary>
    public static IReadOnlyList<ForecastChartMonth> Months(ForecastInput input, DateOnly today, long? accountId, DatePeriod first, DatePeriod last)
    {
        var current = CalendarPeriods.MonthContaining(today);
        var horizon = Math.Clamp((last.Start.Year - current.Start.Year) * 12 + last.Start.Month - current.Start.Month, 0, ForecastEngine.MaxHorizonMonths);
        var result = last.End >= current.Start
            ? ForecastEngine.Compute(input with { Today = today, HorizonMonths = horizon, AccountId = accountId })
            : null;
        var forecast = result?.Months.ToDictionary(m => m.Month.Start) ?? new Dictionary<DateOnly, ForecastMonth>();
        var selected = input.Accounts.Where(a => accountId is { } id ? a.Id == id : a.State == AccountState.Active).ToList();

        var months = new List<ForecastChartMonth>();
        for (var month = first; month.Start <= last.Start; month = CalendarPeriods.MonthContaining(month.End.AddDays(1)))
        {
            var real = CashFlow.AccountFlows(input.Operations, month, today, accountId);
            if (month.End < today || !forecast.TryGetValue(month.Start, out var f))
            {
                var date = month.End < today ? month.End : today;
                var balance = Sum(selected.Select(a => BalanceCalculator.BalanceAt(a.InitialBalance, a.Id, input.Operations, date)));
                months.Add(new ForecastChartMonth(month, FrenchDate.ShortMonth(month.Start), balance, real.In, real.Out, real.Net, false, month.Contains(today),
                    "+" + MoneyFormatter.Format(real.In), "−" + MoneyFormatter.Format(real.Out)));
                continue;
            }

            // Mois en cours : déjà fait + prévu d'ici la fin du mois ; mois futur : prévu en entier. Un compte compte ses virements.
            var income = f.KnownIncome + f.EstimatedIncome + (accountId is null ? Money.Zero : f.TransfersIn);
            var expense = f.KnownExpense + f.EstimatedExpense + (accountId is null ? Money.Zero : f.TransfersOut);
            var isCurrent = month.Contains(today);
            var inTotal = income + (isCurrent ? real.In : Money.Zero);
            var outTotal = expense + (isCurrent ? real.Out : Money.Zero);
            var change = f.BalanceChange + (isCurrent ? real.Net : Money.Zero);
            var estimatedIn = f.EstimatedIncome.Sign == 0 ? string.Empty : $" (dont estimé {MoneyFormatter.Format(f.EstimatedIncome)})";
            var estimatedOut = f.EstimatedExpense.Sign == 0 ? string.Empty : $" (dont estimé {MoneyFormatter.Format(f.EstimatedExpense)})";
            months.Add(new ForecastChartMonth(month, FrenchDate.ShortMonth(month.Start), f.EndBalance, inTotal, outTotal, change, true, isCurrent,
                "+" + MoneyFormatter.Format(inTotal) + estimatedIn, "−" + MoneyFormatter.Format(outTotal) + estimatedOut));
        }

        return months;
    }

    /// <summary>Barres du solde en fin de mois : réelles pleines, prévues estompées, le mois en cours mis en valeur ; une courbe relie les soldes.</summary>
    public static (IReadOnlyList<string> Labels, IReadOnlyList<ChartSeries> Series, IReadOnlyList<ChartSeries> Overlays, int Highlight) Balance(
        IReadOnlyList<ForecastChartMonth> months)
    {
        var labels = months.Select(m => m.Label).ToList();
        var texts = months.Select(m => MoneyFormatter.Format(m.Balance) + (m.IsCurrent ? " fin de mois (prévu)" : m.Predicted ? " fin de mois" : string.Empty)).ToList();
        var values = months.Select(m => (double?)m.Balance.Cents / 100).ToList();
        var series = new List<ChartSeries>
        {
            new("Solde en fin de mois", "AccentBrush", values, texts, DashedPoints: months.Select(m => m.Predicted).ToList()),
        };
        var overlays = new List<ChartSeries> { new("Tendance", "Accent2Brush", values, texts) };
        return (labels, series, overlays, months.Select((m, i) => (m, i)).FirstOrDefault(x => x.m.IsCurrent, (null!, -1)).i);
    }

    /// <summary>Cash flow au style du tableau de bord : entrées et sorties côte à côte, mois prévus estompés, courbe de la variation du solde.</summary>
    public static CashFlowChartData Flow(IReadOnlyList<ForecastChartMonth> months, bool withTransfers)
    {
        var chart = CashFlowChartData.SideBySide(
            months.Select(m => new CashFlowMonth(m.Label, m.In, m.Out, null, m.Change, m.Predicted)).ToList(),
            withTransfers ? "Entrées" : "Revenus", withTransfers ? "Sorties" : "Dépenses");
        var series = new List<ChartSeries>
        {
            chart.Series[0] with { ValueTexts = months.Select(m => m.InText).ToList() },
            chart.Series[1] with { ValueTexts = months.Select(m => m.OutText).ToList() },
        };
        var overlays = chart.Overlays.Select(o => o with { Name = "Variation du solde" }).ToList();
        return chart with { Series = series, Overlays = overlays };
    }

    private static Money Sum(IEnumerable<Money> amounts)
    {
        var total = Money.Zero;
        foreach (var amount in amounts)
            total += amount;
        return total;
    }
}
