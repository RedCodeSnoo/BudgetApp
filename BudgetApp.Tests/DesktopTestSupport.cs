using BudgetApp.Desktop.ViewModels;

namespace BudgetApp.Tests;

// Aides pour tester les ViewModels de Desktop sans ouvrir de fenêtre : horloge fixe, journal des messages affichés,
// et fonctions de dialogue factices dont la réponse est choisie par le test.

/// <summary>Horloge fixe (fuseau UTC) : la date du jour est toujours celle fournie, par exemple <see cref="OperationTestData.Today"/>.</summary>
internal sealed class FixedClock : TimeProvider
{
    private readonly DateOnly _date;

    public FixedClock(DateOnly date)
    {
        _date = date;
    }

    public override DateTimeOffset GetUtcNow() => new(_date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>Conserve les messages que l'application aurait affichés dans une fenêtre, et les formulaires qu'elle aurait ouverts.</summary>
internal sealed class DialogLog
{
    public List<(string Title, string Message)> Messages { get; } = [];

    public List<(string Title, string Message)> Confirmations { get; } = [];

    public List<OperationFormViewModel> Forms { get; } = [];

    /// <summary>Réponse donnée aux demandes de confirmation (par défaut : l'utilisateur annule).</summary>
    public bool ConfirmationAnswer { get; set; }

    public Task ShowMessage(string title, string message)
    {
        Messages.Add((title, message));
        return Task.CompletedTask;
    }

    public Task<bool> Confirm(string title, string message)
    {
        Confirmations.Add((title, message));
        return Task.FromResult(ConfirmationAnswer);
    }

    /// <summary>Ouvre un formulaire factice : il est conservé, et l'utilisateur « ferme la fenêtre » sans rien enregistrer.</summary>
    public Task<bool> OpenForm(OperationFormViewModel form)
    {
        Forms.Add(form);
        return Task.FromResult(false);
    }

    public OperationsViewModel NewOperationsPage(OperationsDatabase db, DateOnly? today = null) =>
        new(db.Operations, db.Accounts, db.Categories, new FixedClock(today ?? OperationTestData.Today), OpenForm, ShowMessage, Confirm, Confirm);
}
