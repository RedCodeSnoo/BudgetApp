using System.Collections.Generic;
using System.Linq;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Recurrences;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>Un abonnement du récapitulatif : coût mensuel moyen et annuel, rythme, prochaine échéance.</summary>
public sealed record SubscriptionItem(string Name, string PerMonthText, string PerYearText, string DetailText, string ColorKey, string IconKind);
