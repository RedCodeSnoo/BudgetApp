using BudgetApp.Core.Monetary;
using BudgetApp.Desktop.ViewModels;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Améliorations visuelles du 2026-11-29 : opérations regroupées par jour, données du graphique de cash flow.
public sealed class VisualPolishTests : IDisposable
{
    private readonly OperationsDatabase _db = new();
    private readonly DialogLog _log = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Les_operations_sont_regroupees_par_jour_dans_l_ordre_de_la_liste()
    {
        var account = _db.NewAccount("Courant", 100000);
        _db.SaveExpense(account.Id, 1000, date: Today.AddDays(3), description: "Futur");
        _db.SaveExpense(account.Id, 1000, date: Today, description: "A");
        _db.SaveExpense(account.Id, 1000, date: Today, description: "B");
        _db.SaveExpense(account.Id, 1000, date: Today.AddDays(-1), description: "C");
        _db.SaveExpense(account.Id, 1000, date: new DateOnly(2026, 10, 2), description: "D");
        var page = _log.NewOperationsPage(_db);

        var groups = page.VisibleGroups;

        Assert.Equal(["À venir", "Aujourd'hui", "Hier", ""], groups.Select(g => g.Subtitle));
        Assert.Equal(["Samedi 7 novembre 2026", "Mercredi 4 novembre 2026", "Mardi 3 novembre 2026", "Vendredi 2 octobre 2026"], groups.Select(g => g.Title));
        Assert.Equal(("2 opérations", 2), (groups[1].CountText, groups[1].Rows.Count));
        Assert.Equal(page.VisibleRows, groups.SelectMany(g => g.Rows));
        Assert.True(groups[0].IsFuture);
    }

    [Fact]
    public void Le_cash_flow_dessine_les_revenus_en_haut_les_depenses_en_bas_et_la_variation()
    {
        var data = CashFlowChartData.From(
        [
            new CashFlowMonth("oct.", Money.FromCents(250000), Money.FromCents(180000), null, Money.FromCents(70000)),
            new CashFlowMonth("nov.", Money.FromCents(0), Money.FromCents(9000), Money.FromCents(12000), Money.FromCents(3000)),
        ]);

        Assert.Equal(["Revenus", "Dépenses", "Virements (reçus − envoyés)"], data.Series.Select(s => s.Name));
        Assert.Equal([2500.0, 0.0], data.Series[0].Values);
        Assert.Equal([-1800.0, -90.0], data.Series[1].Values);
        Assert.Equal([0.0, 120.0], data.Series[2].Values);
        Assert.Equal("Variation du solde", data.Overlays.Single().Name);
        Assert.Equal(["+700,00 €", "+30,00 €"], data.Overlays.Single().ValueTexts.Select(t => t.Replace(' ', ' ').Replace(' ', ' ')));
        Assert.Equal("−1 800,00 €", data.Series[1].ValueTexts[0].Replace(' ', ' ').Replace(' ', ' '));
        Assert.False(data.Series[0].Dashed);
        Assert.True(CashFlowChartData.From([new CashFlowMonth("déc.", Money.Zero, Money.Zero, null, Money.Zero)], forecast: true).Series[0].Dashed);
    }
}
