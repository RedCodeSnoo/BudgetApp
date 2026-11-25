using System;
using System.Threading.Tasks;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Savings;
using CommunityToolkit.Mvvm.Input;

namespace BudgetApp.Desktop.ViewModels;

/// <summary>
/// Un objectif d'épargne affiché : avancement (barre et pourcentage), reste à épargner, versement mensuel nécessaire et date estimée au rythme
/// actuel. Tous les montants viennent de <see cref="SavingsGoalRules"/> ; rien n'est calculé ici.
/// </summary>
public sealed partial class SavingsGoalRowViewModel
{
    private readonly Func<SavingsGoalRowViewModel, Task> _edit;
    private readonly Func<SavingsGoalRowViewModel, Task> _delete;

    public SavingsGoalRowViewModel(
        SavingsGoal goal,
        string accountName,
        string colorKey,
        SavingsGoalProgress progress,
        Func<SavingsGoalRowViewModel, Task> edit,
        Func<SavingsGoalRowViewModel, Task> delete)
    {
        Goal = goal;
        _edit = edit;
        _delete = delete;
        Name = goal.Name;
        AccountName = accountName;
        ColorKey = colorKey;
        Progress = progress;
        Percent = progress.PercentTenths / 10.0;
        PercentText = PercentFormatter.FormatTenths(progress.PercentTenths);
        AmountsText = $"{MoneyFormatter.Format(progress.Balance)} sur {MoneyFormatter.Format(goal.Target)}";
        IsReached = progress.Reached;
        IsOverdue = progress.Overdue;
        StatusText = progress.Reached ? "Atteint" : progress.Overdue ? "Date dépassée" : goal.TargetDate is { } date ? "Pour le " + FrenchDate.Format(date) : "Sans date";

        if (progress.Reached)
        {
            PlanText = "Objectif atteint : le solde du compte couvre le montant visé.";
        }
        else if (progress.Overdue)
        {
            PlanText = $"La date cible est passée et il manque encore {MoneyFormatter.Format(progress.Remaining)}.";
        }
        else if (progress.MonthlyNeeded is { } monthly && progress.MonthsLeft is { } months)
        {
            PlanText = $"Il reste {MoneyFormatter.Format(progress.Remaining)} : {MoneyFormatter.Format(monthly)} par mois pendant {months} mois.";
        }
        else
        {
            PlanText = $"Il reste {MoneyFormatter.Format(progress.Remaining)} à mettre de côté.";
        }

        var growth = progress.AverageMonthlyGrowth;
        PaceText = progress.Reached
            ? string.Empty
            : progress.ProjectedDate is { } projected
                ? $"Au rythme des trois derniers mois ({(growth.Sign > 0 ? "+" : string.Empty)}{MoneyFormatter.Format(growth)} par mois), atteint vers {FrenchDate.MonthYear(projected)}."
                : "Le compte n'a pas augmenté ces trois derniers mois : pas de date estimée.";
        IsLate = !progress.Reached && goal.TargetDate is { } target && (progress.ProjectedDate is null || progress.ProjectedDate > target);
    }

    public SavingsGoal Goal { get; }

    public SavingsGoalProgress Progress { get; }

    public string Name { get; }

    public string AccountName { get; }

    public string ColorKey { get; }

    public double Percent { get; }

    public string PercentText { get; }

    public string AmountsText { get; }

    public string StatusText { get; }

    public string PlanText { get; }

    public string PaceText { get; }

    public bool HasPace => PaceText.Length > 0;

    public bool IsReached { get; }

    public bool IsOverdue { get; }

    /// <summary>Au rythme actuel, l'objectif ne sera pas atteint à la date voulue.</summary>
    public bool IsLate { get; }

    public bool IsOnTrack => !IsReached && !IsLate && !IsOverdue;

    [RelayCommand]
    private Task EditAsync() => _edit(this);

    [RelayCommand]
    private Task DeleteAsync() => _delete(this);
}
