using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Core.Periods;

namespace BudgetApp.Core.Envelopes;

/// <summary>Réservations d'un compte : son solde réel, la part mise de côté pour ses projets, et le reste libre (jamais bloqué s'il est négatif).</summary>
public sealed record AccountReservation(long AccountId, Money Balance, Money Reserved, Money Free)
{
    /// <summary>Les projets réservent plus que le solde du compte : un avertissement est affiché, rien n'est bloqué ni diminué.</summary>
    public bool IsExceeded => Reserved.Cents > Balance.Cents;
}

/// <summary>
/// Rythme d'un projet avec objectif : somme à mettre de côté chaque mois pour atteindre l'objectif à la date voulue, retard, rythme réellement
/// observé sur les trois derniers mois et date à laquelle l'objectif serait atteint à ce rythme.
/// </summary>
public sealed record ProjectPace(Money? MonthlyNeeded, int? MonthsLeft, bool Overdue, Money AverageMonthlySaved, DateOnly? ProjectedDate);

/// <summary>Un point de l'évolution d'un projet : l'argent mis de côté (disponible, ou négatif en cas de déficit) à la fin d'une journée.</summary>
public sealed record ProjectPoint(DateOnly Date, Money Balance);

/// <summary>
/// Règles des projets (refonte des enveloppes et des objectifs d'épargne demandée par l'utilisateur le 2026-11-29). Un projet réserve une part du
/// solde d'un compte ; l'argent se met de côté par un vrai virement vers ce compte (ou se réserve sur l'argent déjà présent), et une dépense payée
/// depuis un autre compte peut être « reprise » sur le compte du projet par un virement de remboursement. Calculs exacts en centimes.
/// </summary>
public static class ProjectRules
{
    /// <summary>Nombre de mois pris en compte pour mesurer le rythme réel d'un projet.</summary>
    public const int PaceMonths = 3;

    /// <summary>Les mouvements qui comptent aujourd'hui : un mouvement lié à un virement prévu ne compte qu'à partir de sa date.</summary>
    public static IReadOnlyList<EnvelopeMovement> MovementsUntil(IEnumerable<EnvelopeMovement> movements, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(movements);
        return movements.Where(m => m.Date <= today).ToList();
    }

    /// <summary>
    /// Réservations d'un compte : somme des disponibles de ses projets (un déficit ne réserve rien), comparée au solde réel du compte.
    /// </summary>
    public static AccountReservation Reservation(long accountId, Money balance, IEnumerable<EnvelopeStatus> projectStatuses)
    {
        ArgumentNullException.ThrowIfNull(projectStatuses);
        Int128 reserved = 0;
        foreach (var status in projectStatuses)
            reserved += status.Available.Cents;
        return new AccountReservation(accountId, balance, ToMoney(reserved), ToMoney(balance.Cents - reserved));
    }

    /// <summary>
    /// Mise de côté initiale d'un objectif d'épargne converti en projet : l'objectif suivait tout le solde du compte ; le projet réserve ce qui reste
    /// libre sur le compte, sans dépasser l'objectif ni descendre sous zéro. Deux objectifs sur le même compte ne comptent donc plus le même argent.
    /// </summary>
    public static Money InitialReservation(Money target, Money accountBalance, Money alreadyReserved)
    {
        var free = (Int128)accountBalance.Cents - alreadyReserved.Cents;
        var amount = free < target.Cents ? free : target.Cents;
        return amount > 0 ? ToMoney(amount) : Money.Zero;
    }

    /// <summary>
    /// Une dépense affectée à un projet est « reprise » sur le compte du projet seulement si ce compte existe et n'est pas celui qui a payé :
    /// payer directement depuis le compte du projet n'appelle aucun virement.
    /// </summary>
    public static bool CanTakeFromProject(Envelope project, long payingAccountId)
    {
        ArgumentNullException.ThrowIfNull(project);
        return project.AccountId is { } account && account != payingAccountId;
    }

    /// <summary>Description du virement qui reprend une dépense sur le compte du projet (100 caractères au plus, comme toute description).</summary>
    public static string RefundDescription(string projectName) => Shorten("Reprise pour le projet « " + projectName + " »");

    /// <summary>Description du virement qui met de l'argent de côté pour un projet.</summary>
    public static string SavingDescription(string projectName) => Shorten("Mise de côté pour le projet « " + projectName + " »");

    /// <summary>
    /// Rythme du projet. Sans objectif, seul le rythme réel est calculé. Le rythme réel est l'argent mis de côté (mises de côté − libérations −
    /// dépenses) sur les <see cref="PaceMonths"/> derniers mois, divisé par trois.
    /// </summary>
    public static ProjectPace Pace(
        Envelope project, EnvelopeStatus status, IEnumerable<EnvelopeMovement> movements, IEnumerable<Operation> expenses, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(movements);
        ArgumentNullException.ThrowIfNull(expenses);

        var from = today.AddMonths(-PaceMonths);
        Int128 net = 0;
        foreach (var movement in movements.Where(m => m.EnvelopeId == project.Id && m.Date > from && m.Date <= today))
            net += movement.Kind == EnvelopeMovementKind.Contribution ? movement.Amount.Cents : -movement.Amount.Cents;
        foreach (var expense in expenses.Where(e => e.Date > from && e.Date <= today))
            net -= expense.Amount.Cents;
        var average = ToMoney(RoundedDivision.Divide(net, PaceMonths));

        if (project.Target is not { } target || status.TargetReached)
            return new ProjectPace(null, null, false, average, null);

        var missing = (Int128)target.Cents - status.Available.Cents;
        int? monthsLeft = null;
        Money? monthly = null;
        var overdue = false;
        if (project.TargetDate is { } date)
        {
            if (date <= today)
            {
                overdue = true;
            }
            else
            {
                monthsLeft = Math.Max(1, MonthsBetween(today, date));
                monthly = ToMoney(CeilingDivide(missing, monthsLeft.Value));
            }
        }

        DateOnly? projected = null;
        if (average.Sign > 0)
        {
            var months = CeilingDivide(missing, average.Cents);
            if (months <= 1200)
                projected = today.AddMonths((int)months);
        }

        return new ProjectPace(monthly, monthsLeft, overdue, average, projected);
    }

    /// <summary>
    /// Évolution de l'argent mis de côté, un point par jour où il a changé, du plus ancien au plus récent (mises de côté +, libérations et
    /// dépenses −). Les mouvements et dépenses futurs ne comptent pas.
    /// </summary>
    public static IReadOnlyList<ProjectPoint> Evolution(IEnumerable<EnvelopeMovement> movements, IEnumerable<Operation> expenses, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(movements);
        ArgumentNullException.ThrowIfNull(expenses);
        var changes = movements
            .Where(m => m.Date <= today)
            .Select(m => (m.Date, Cents: (Int128)(m.Kind == EnvelopeMovementKind.Contribution ? m.Amount.Cents : -m.Amount.Cents)))
            .Concat(expenses.Where(e => e.Date <= today).Select(e => (e.Date, Cents: (Int128)(-e.Amount.Cents))))
            .GroupBy(c => c.Date)
            .OrderBy(g => g.Key);
        var points = new List<ProjectPoint>();
        Int128 balance = 0;
        foreach (var day in changes)
        {
            foreach (var change in day)
                balance += change.Cents;
            points.Add(new ProjectPoint(day.Key, ToMoney(balance)));
        }

        return points;
    }

    /// <summary>Nombre de mois civils entiers entre deux dates : du 15 janvier au 15 mars, 2 ; du 15 janvier au 14 mars, 1 ; du 31 janvier au 28 février, 1.</summary>
    public static int MonthsBetween(DateOnly from, DateOnly to)
    {
        var months = (to.Year - from.Year) * 12 + to.Month - from.Month;
        if (to.Day < from.Day && to.Day != MonthDays.LastDay(to.Year, to.Month))
            months--;
        return months;
    }

    private static string Shorten(string text) =>
        text.Length <= OperationLimits.DescriptionMaxLength ? text : text[..(OperationLimits.DescriptionMaxLength - 1)] + "…";

    private static Int128 CeilingDivide(Int128 numerator, Int128 denominator) => (numerator + denominator - 1) / denominator;

    private static Money ToMoney(Int128 cents)
    {
        if (cents > long.MaxValue || cents < long.MinValue)
            throw new OverflowException("Un montant de projet dépasse la capacité de l'entier 64 bits.");
        return Money.FromCents((long)cents);
    }
}
