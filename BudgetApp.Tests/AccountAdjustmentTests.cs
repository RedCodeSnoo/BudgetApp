using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège le bouton « Ajuster le solde » de la page Comptes (7.8) : proposé pour un compte actif seulement, formulaire d'ajustement dont le type et le compte
// sont imposés et dont le solde constaté est prérempli avec le solde réel, création automatique de l'ajustement, rafraîchissement de la page.
public class AccountAdjustmentTests
{
    private static AccountsViewModel Page(OperationsDatabase db, DialogLog log, Func<OperationFormViewModel, Task<bool>>? open = null) =>
        new(
            db.Accounts,
            db.Operations,
            _ => Task.FromResult(false),
            _ => Task.FromResult(false),
            log.ShowMessage,
            log.Confirm,
            (title, message, label) => Task.FromResult(false),
            (title, message, name) => Task.FromResult(false),
            open ?? log.OpenForm,
            log.Confirm,
            new FixedClock(Today));

    /// <summary>Simule l'utilisateur : saisit le nouveau solde, enregistre, puis la fenêtre se ferme sur le résultat.</summary>
    private static Func<OperationFormViewModel, Task<bool>> SaveWith(string newBalance, List<OperationFormViewModel>? forms = null) => async form =>
    {
        forms?.Add(form);
        bool closed = false;
        form.CloseRequested += result => closed = result;
        form.AmountText = newBalance;
        await form.SaveCommand.ExecuteAsync(null);
        return closed;
    };

    [Fact]
    public void Un_compte_actif_propose_ajuster_le_solde_et_un_compte_archive_non()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant");
        var old = db.NewAccount("Ancien");
        db.Accounts.Archive(old.Id);

        var page = Page(db, new DialogLog());

        Assert.True(page.ActiveRows.Single().CanAdjust);
        Assert.False(page.ArchivedRows.Single().CanAdjust);
        Assert.Contains("Courant", page.ActiveRows.Single().AdjustLabel);
    }

    [Fact]
    public async Task Ajuster_ouvre_un_formulaire_dont_le_type_et_le_compte_sont_imposes_et_le_solde_prerempli()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        db.SaveExpense(account.Id, 50000, date: Today.AddDays(10));
        var log = new DialogLog();
        var page = Page(db, log);

        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);

        var form = Assert.Single(log.Forms);
        Assert.Equal("Ajuster le solde de « Courant »", form.Title);
        Assert.True(form.IsAdjustment);
        Assert.False(form.ShowTypeChoice);
        Assert.False(form.IsAccountEditable);
        Assert.Equal([account.Id], form.AccountChoices.Select(choice => choice.Id));
        Assert.Equal(account.Id, form.SelectedAccount!.Id);
        // Solde réel d'aujourd'hui : la dépense prévue dans dix jours n'y est pas.
        Assert.Equal(Money.FromCents(120000), MoneyParser.Parse(form.AmountText).Value);
        Assert.Equal("Ajustement de solde", form.Description);
        Assert.Equal(Today.ToString("dd/MM/yyyy"), form.DateText);
        Assert.False(form.ShowCategory);
        Assert.False(form.ShowDestination);
    }

    [Fact]
    public async Task Fermer_la_fenetre_sans_enregistrer_ne_cree_rien()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var page = Page(db, new DialogLog());

        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);

        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Saisir_un_nouveau_solde_cree_l_ajustement_et_met_la_page_a_jour()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", 120000);
        var page = Page(db, new DialogLog(), SaveWith("1 150,00"));
        var before = page.ActiveRows.Single().BalanceText;

        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);

        var adjustment = Assert.Single(db.Operations.GetOperations());
        Assert.Equal(OperationType.Adjustment, adjustment.Type);
        Assert.Equal(Money.FromCents(-5000), adjustment.Amount);
        Assert.Equal(Money.FromCents(115000), adjustment.ObservedBalance);
        Assert.Equal(account.Id, adjustment.AccountId);
        Assert.NotEqual(before, page.ActiveRows.Single().BalanceText);
        Assert.Contains("150,00", page.ActiveRows.Single().BalanceText);
        Assert.Equal(Money.FromCents(120000), db.Accounts.GetAccount(account.Id)!.InitialBalance);
    }

    [Fact]
    public async Task Enregistrer_sans_changer_le_solde_est_refuse_car_il_n_y_a_rien_a_corriger()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var forms = new List<OperationFormViewModel>();
        var page = Page(db, new DialogLog(), SaveWith("1 200,00", forms));

        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);

        Assert.Contains("rien à corriger", Assert.Single(forms).AmountError);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Un_solde_negatif_demande_une_confirmation_et_annuler_n_ecrit_rien()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 5000);
        var log = new DialogLog { ConfirmationAnswer = false };
        var page = Page(db, log, SaveWith("-120,00"));

        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);

        Assert.Equal("Solde négatif", Assert.Single(log.Confirmations).Title);
        Assert.Empty(db.Operations.GetOperations());
    }

    [Fact]
    public async Task Un_solde_negatif_confirme_est_enregistre()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 5000);
        var log = new DialogLog { ConfirmationAnswer = true };
        var page = Page(db, log, SaveWith("-120,00"));

        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);

        Assert.Single(db.Operations.GetOperations());
        Assert.Contains("120,00", page.ActiveRows.Single().BalanceText);
    }

    [Fact]
    public async Task Un_solde_non_calculable_laisse_le_solde_constate_vide()
    {
        using var db = new OperationsDatabase();
        var account = db.NewAccount("Courant", long.MaxValue);
        db.SaveIncome(account.Id, 1);
        var log = new DialogLog();
        var page = Page(db, log);

        Assert.Null(page.ActiveRows.Single().RealBalance);
        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, Assert.Single(log.Forms).AmountText);
    }

    [Fact]
    public void Le_formulaire_d_ajustement_refuse_un_compte_nul()
    {
        using var db = new OperationsDatabase();

        Assert.Throws<ArgumentNullException>(() =>
            OperationFormViewModel.ForAdjustment(db.Operations, null!, null, () => Today, (t, m) => Task.CompletedTask, (t, m) => Task.FromResult(false)));
    }

    [Fact]
    public async Task L_ajustement_cree_depuis_la_page_comptes_apparait_dans_la_page_operations()
    {
        using var db = new OperationsDatabase();
        db.NewAccount("Courant", 120000);
        var log = new DialogLog();
        var page = Page(db, log, SaveWith("1 150,00"));
        var operations = log.NewOperationsPage(db);
        Assert.True(operations.IsEmpty);

        await page.ActiveRows.Single().AdjustCommand.ExecuteAsync(null);
        operations.Refresh();

        var row = Assert.Single(operations.VisibleRows);
        Assert.Equal("Ajustement", row.TypeBadge);
        Assert.True(row.CanAct);
    }
}
