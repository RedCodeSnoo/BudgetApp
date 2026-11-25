using System.Globalization;
using BudgetApp.Core.Budgets;
using BudgetApp.Core.Monetary;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Budgets;

/// <summary>Issue de la définition d'un budget.</summary>
public enum BudgetSaveStatus
{
    Saved,

    /// <summary>Montant négatif (un budget est positif ou nul, point 22).</summary>
    InvalidAmount,

    /// <summary>La catégorie n'existe pas.</summary>
    CategoryMissing,

    /// <summary>Seules les catégories de dépense ont un budget (§11).</summary>
    NotExpenseCategory,

    /// <summary>Une catégorie inactive ne reçoit pas de nouveau budget (décision D8.3) ; un budget existant reste modifiable.</summary>
    CategoryInactive,
}

/// <summary>
/// Lecture et écriture des budgets (§11) et de l'historique de leurs montants. Chaque écriture est une transaction qui prend le verrou d'écriture
/// dès le début. Définir ou supprimer un budget ajoute une version datée du jour (ou remplace celle du jour) : les périodes passées gardent leur
/// montant (point 26(a), décision D8.1). Les dépenses ne sont jamais modifiées.
/// </summary>
public sealed class BudgetRepository
{
    private readonly SqliteDatabase _database;

    public BudgetRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>Tous les budgets, avec leurs versions triées par date d'effet.</summary>
    public IReadOnlyList<Budget> GetBudgets()
    {
        using var connection = _database.OpenConnection();
        return ReadBudgets(connection, null);
    }

    /// <summary>
    /// Définit le montant du budget d'une catégorie de dépense pour une périodicité, à partir de <paramref name="today"/> (période en cours comprise).
    /// Crée le budget s'il n'existe pas.
    /// </summary>
    public BudgetSaveStatus SetBudget(long categoryId, BudgetPeriodKind kind, Money amount, DateOnly today)
    {
        if (!BudgetRules.IsValidAmount(amount))
            return BudgetSaveStatus.InvalidAmount;

        return _database.InTransaction((connection, transaction) =>
        {
            using (var command = connection.Command(transaction, "SELECT kind, is_inactive FROM categories WHERE id = $id;", ("$id", categoryId)))
            using (var reader = command.ExecuteReader())
            {
                if (!reader.Read())
                    return BudgetSaveStatus.CategoryMissing;
                if (reader.GetInt64(0) != 0)
                    return BudgetSaveStatus.NotExpenseCategory;
                var inactive = reader.GetInt64(1) != 0;
                reader.Close();

                var existing = FindBudgetId(connection, transaction, categoryId, kind);
                if (existing is null && inactive)
                    return BudgetSaveStatus.CategoryInactive;
            }

            var budgetId = FindBudgetId(connection, transaction, categoryId, kind);
            if (budgetId is null)
            {
                connection.Run(transaction, "INSERT INTO budgets (category_id, period_kind) VALUES ($category, $kind);",
                    ("$category", categoryId), ("$kind", (long)kind));
                budgetId = connection.LastInsertedId(transaction);
            }

            WriteVersion(connection, transaction, budgetId.Value, today, amount.Cents);
            return BudgetSaveStatus.Saved;
        });
    }

    /// <summary>
    /// Supprime le budget à partir de <paramref name="today"/> : la période en cours et les suivantes n'ont plus de budget, les périodes passées
    /// gardent le leur. Un budget créé le jour même disparaît entièrement. Renvoie faux si aucun budget n'est en vigueur.
    /// </summary>
    public bool RemoveBudget(long categoryId, BudgetPeriodKind kind, DateOnly today)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var budget = ReadBudgets(connection, transaction).FirstOrDefault(item => item.CategoryId == categoryId && item.Kind == kind);
            if (budget is null || BudgetRules.AmountFor(budget, BudgetRules.PeriodContaining(kind, today)) is null)
                return false;

            if (budget.Versions.All(version => version.EffectiveFrom >= today))
            {
                connection.Run(transaction, "DELETE FROM budgets WHERE id = $id;", ("$id", budget.Id));
                return true;
            }

            WriteVersion(connection, transaction, budget.Id, today, null);
            return true;
        });
    }

    /// <summary>
    /// Active ou désactive le report du reste du budget (demande de l'utilisateur du 2026-11-25). L'activation part du début de la période en
    /// cours (les périodes passées ne sont jamais reportées après coup) ; une activation déjà en place est conservée. Renvoie faux sans budget.
    /// </summary>
    public bool SetRollover(long categoryId, BudgetPeriodKind kind, bool enabled, DateOnly today)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            var budgetId = FindBudgetId(connection, transaction, categoryId, kind);
            if (budgetId is null)
                return false;
            if (!enabled)
                connection.Run(transaction, "UPDATE budgets SET rollover_from = NULL WHERE id = $id;", ("$id", budgetId.Value));
            else
                connection.Run(transaction, "UPDATE budgets SET rollover_from = $from WHERE id = $id AND rollover_from IS NULL;",
                    ("$id", budgetId.Value), ("$from", AccountRows.FormatDate(BudgetRules.PeriodContaining(kind, today).Start)));
            return true;
        });
    }

    private static void WriteVersion(SqliteConnection connection, SqliteTransaction transaction, long budgetId, DateOnly date, long? cents)
    {
        connection.Run(
            transaction,
            """
            INSERT INTO budget_versions (budget_id, effective_from, amount_cents) VALUES ($budget, $date, $amount)
            ON CONFLICT (budget_id, effective_from) DO UPDATE SET amount_cents = excluded.amount_cents;
            """,
            ("$budget", budgetId), ("$date", AccountRows.FormatDate(date)), ("$amount", cents));
    }

    private static long? FindBudgetId(SqliteConnection connection, SqliteTransaction transaction, long categoryId, BudgetPeriodKind kind)
    {
        using var command = connection.Command(transaction, "SELECT id FROM budgets WHERE category_id = $category AND period_kind = $kind;",
            ("$category", categoryId), ("$kind", (long)kind));
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    private static List<Budget> ReadBudgets(SqliteConnection connection, SqliteTransaction? transaction)
    {
        var versions = new Dictionary<long, List<BudgetVersion>>();
        using (var command = connection.Command(transaction, "SELECT budget_id, effective_from, amount_cents FROM budget_versions ORDER BY effective_from;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                if (!versions.TryGetValue(id, out var list))
                    versions[id] = list = [];
                var date = DateOnly.ParseExact(reader.GetString(1), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                list.Add(new BudgetVersion(date, reader.IsDBNull(2) ? null : Money.FromCents(reader.GetInt64(2))));
            }
        }

        var budgets = new List<Budget>();
        using (var command = connection.Command(transaction, "SELECT id, category_id, period_kind, rollover_from FROM budgets ORDER BY id;"))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var id = reader.GetInt64(0);
                var rollover = reader.IsDBNull(3) ? (DateOnly?)null : DateOnly.ParseExact(reader.GetString(3), "yyyy-MM-dd", CultureInfo.InvariantCulture);
                budgets.Add(new Budget(id, reader.GetInt64(1), (BudgetPeriodKind)reader.GetInt64(2), versions.GetValueOrDefault(id) ?? [], rollover));
            }
        }

        return budgets;
    }
}
