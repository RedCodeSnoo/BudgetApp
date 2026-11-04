using BudgetApp.Core.Accounts;
using BudgetApp.Core.Operations;
using BudgetApp.Desktop.ViewModels;
using static BudgetApp.Tests.OperationTestData;

namespace BudgetApp.Tests;

// Protège la présentation d'une ligne de la page Opérations : signe du montant, étiquettes, détail (catégorie et compte, virement avec mention
// « compte supprimé », ajustement avec solde constaté et motif), état « prévue », verrou d'un compte archivé et boutons proposés.
public class OperationRowViewModelTests
{
    private static readonly IReadOnlyDictionary<long, string> AccountNames = new Dictionary<long, string>
    {
        [1] = "Compte courant",
        [2] = "Livret A",
        [3] = "Ancien compte",
    };

    private static readonly IReadOnlyDictionary<long, string> CategoryNames = new Dictionary<long, string> { [10] = "Courses" };

    private static readonly IReadOnlyDictionary<long, AccountState> States = new Dictionary<long, AccountState>
    {
        [1] = AccountState.Active,
        [2] = AccountState.Active,
        [3] = AccountState.Archived,
    };

    private static OperationRowViewModel Row(Operation operation, DateOnly? today = null) =>
        new(operation, today ?? Today, AccountNames, CategoryNames, States, _ => Task.CompletedTask, _ => Task.CompletedTask);

    [Fact]
    public void Une_depense_a_un_signe_moins_une_couleur_de_depense_et_son_detail()
    {
        var row = Row(Operation(1, OperationType.Expense, 8420, categoryId: 10));

        Assert.Equal("−84,20 €", row.AmountText);
        Assert.True(row.IsExpense);
        Assert.False(row.IsIncome);
        Assert.Equal("Courses · Compte courant", row.Detail);
        Assert.False(row.HasTypeBadge);
        Assert.Equal("04/11/2026", row.DateText);
    }

    [Fact]
    public void Un_revenu_a_un_signe_plus_et_une_depense_sans_categorie_le_dit()
    {
        var income = Row(Operation(1, OperationType.Income, 215000));
        var expense = Row(Operation(2, OperationType.Expense, 100));

        Assert.StartsWith("+", income.AmountText);
        Assert.True(income.IsIncome);
        Assert.Equal("Sans catégorie · Compte courant", expense.Detail);
    }

    [Fact]
    public void Un_virement_n_a_ni_signe_ni_couleur_et_porte_l_etiquette_virement()
    {
        var row = Row(Transfer(1, 1, 2, 20000));

        Assert.DoesNotContain("+", row.AmountText);
        Assert.DoesNotContain("−", row.AmountText);
        Assert.False(row.IsIncome);
        Assert.False(row.IsExpense);
        Assert.Equal("Virement", row.TypeBadge);
        Assert.Equal("Compte courant → Livret A", row.Detail);
    }

    [Fact]
    public void Un_virement_dont_un_compte_est_supprime_affiche_la_mention_sans_nom()
    {
        var received = Operation(1, OperationType.Transfer, accountId: null, destinationAccountId: 2, mark: DeletedAccountMark.SourceDeleted);
        var sent = Operation(2, OperationType.Transfer, accountId: 1, destinationAccountId: null, mark: DeletedAccountMark.DestinationDeleted);

        Assert.Equal("Compte d'origine supprimé → Livret A", Row(received).Detail);
        Assert.Equal("Compte courant → Compte destinataire supprimé", Row(sent).Detail);
    }

    [Fact]
    public void Un_ajustement_affiche_son_signe_son_solde_constate_et_son_motif()
    {
        var negative = Operation(1, OperationType.Adjustment, -1250, accountId: 1) with
        {
            ObservedBalance = BudgetApp.Core.Monetary.Money.FromCents(12000),
            Reason = "oubli de ticket",
        };
        var positive = Operation(2, OperationType.Adjustment, 500, accountId: 1);

        var row = Row(negative);

        Assert.Equal("Ajustement", row.TypeBadge);
        Assert.True(row.IsExpense);
        Assert.Contains("solde constaté", row.Detail);
        Assert.Contains("motif : oubli de ticket", row.Detail);
        Assert.StartsWith("+", Row(positive).AmountText);
        Assert.True(Row(positive).IsIncome);
    }

    [Fact]
    public void Une_operation_future_est_prevue_et_celle_du_jour_ne_l_est_pas()
    {
        Assert.True(Row(Operation(1, date: Today.AddDays(1))).IsPlanned);
        Assert.False(Row(Operation(2, date: Today)).IsPlanned);
        Assert.False(Row(Operation(3, date: Today.AddDays(-1))).IsPlanned);
    }

    [Fact]
    public void Une_depense_ou_un_revenu_d_un_compte_actif_proposent_modifier_et_supprimer()
    {
        Assert.True(Row(Operation(1, OperationType.Expense)).CanAct);
        Assert.True(Row(Operation(2, OperationType.Income)).CanAct);
        Assert.False(Row(Operation(1)).IsLocked);
    }

    [Fact]
    public void Tous_les_types_d_operation_proposent_des_actions_quand_les_comptes_sont_actifs()
    {
        Assert.True(Row(Transfer(1, 1, 2)).CanAct);
        Assert.True(Row(Operation(2, OperationType.Adjustment, -100)).CanAct);
    }

    [Fact]
    public void Un_ajustement_d_un_compte_archive_est_verrouille_sans_action()
    {
        var row = Row(Operation(1, OperationType.Adjustment, -100, accountId: 3));

        Assert.True(row.IsLocked);
        Assert.False(row.CanAct);
    }

    [Fact]
    public void Un_virement_conserve_dont_le_compte_restant_est_actif_propose_des_actions()
    {
        var kept = Operation(1, OperationType.Transfer, accountId: 1, destinationAccountId: null, mark: DeletedAccountMark.DestinationDeleted);

        Assert.True(Row(kept).CanAct);
        Assert.False(Row(kept).IsLocked);
    }

    [Fact]
    public void Une_operation_d_un_compte_archive_est_verrouillee_sans_action()
    {
        var row = Row(Operation(1, OperationType.Expense, accountId: 3));

        Assert.True(row.IsLocked);
        Assert.False(row.CanAct);
        Assert.True(Row(Transfer(2, 1, 3)).IsLocked);
    }
}
