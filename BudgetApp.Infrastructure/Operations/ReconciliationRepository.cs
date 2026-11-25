using System.Globalization;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Operations;

/// <summary>Un rapprochement validé : le solde pointé du compte était égal au solde du relevé à cette date.</summary>
public sealed record ReconciliationRecord(long Id, long AccountId, DateOnly StatementDate, Money StatementBalance, DateOnly ValidatedOn);

public enum ReconciliationSaveStatus
{
    Saved,
    AccountMissing,

    /// <summary>Le solde pointé n'est pas égal au solde du relevé : un rapprochement n'est validé qu'avec un écart nul.</summary>
    NotBalanced,
}

/// <summary>
/// Pointage des opérations et rapprochements bancaires (demande de l'utilisateur du 2026-11-25). Le pointage est propre à un compte : un virement
/// se pointe séparément sur sa source et sur sa destination. Pointer ne modifie jamais une opération ni un solde.
/// </summary>
public sealed class ReconciliationRepository
{
    private readonly SqliteDatabase _database;

    public ReconciliationRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>Les opérations pointées, par compte.</summary>
    public IReadOnlyDictionary<long, IReadOnlySet<long>> GetChecks()
    {
        using var connection = _database.OpenConnection();
        using var command = connection.Command(null, "SELECT account_id, operation_id FROM operation_checks;");
        using var reader = command.ExecuteReader();
        var result = new Dictionary<long, HashSet<long>>();
        while (reader.Read())
        {
            var account = reader.GetInt64(0);
            if (!result.TryGetValue(account, out var set))
                result[account] = set = [];
            set.Add(reader.GetInt64(1));
        }

        return result.ToDictionary(pair => pair.Key, pair => (IReadOnlySet<long>)pair.Value);
    }

    public IReadOnlySet<long> GetCheckedIds(long accountId) =>
        GetChecks().TryGetValue(accountId, out var set) ? set : new HashSet<long>();

    /// <summary>Pointe ou dépointe une opération sur un compte. Renvoie faux si l'opération n'existe pas ou ne concerne pas ce compte.</summary>
    public bool SetChecked(long operationId, long accountId, bool isChecked, DateOnly today) =>
        _database.InTransaction((connection, transaction) => SetChecked(connection, transaction, operationId, accountId, isChecked, today));

    internal static bool SetChecked(SqliteConnection connection, SqliteTransaction transaction, long operationId, long accountId, bool isChecked, DateOnly today)
    {
        var operation = OperationRows.ReadOperations(connection, transaction, "WHERE id = $id", ("$id", operationId)).FirstOrDefault();
        if (operation is null || !Reconciliation.Concerns(operation, accountId))
            return false;
        if (isChecked)
            connection.Run(transaction, "INSERT OR IGNORE INTO operation_checks (operation_id, account_id, checked_on) VALUES ($operation, $account, $today);",
                ("$operation", operationId), ("$account", accountId), ("$today", AccountRows.FormatDate(today)));
        else
            connection.Run(transaction, "DELETE FROM operation_checks WHERE operation_id = $operation AND account_id = $account;",
                ("$operation", operationId), ("$account", accountId));
        return true;
    }

    /// <summary>Le dernier rapprochement validé du compte (date de relevé la plus récente), ou null.</summary>
    public ReconciliationRecord? GetLast(long accountId)
    {
        using var connection = _database.OpenConnection();
        using var command = connection.Command(null,
            "SELECT id, account_id, statement_date, statement_balance_cents, validated_on FROM reconciliations WHERE account_id = $id ORDER BY statement_date DESC, id DESC LIMIT 1;",
            ("$id", accountId));
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? new ReconciliationRecord(reader.GetInt64(0), reader.GetInt64(1), ParseDate(reader.GetString(2)), Money.FromCents(reader.GetInt64(3)), ParseDate(reader.GetString(4)))
            : null;
    }

    /// <summary>Enregistre un rapprochement, après avoir recalculé dans la même transaction que l'écart est bien nul.</summary>
    public ReconciliationSaveStatus Validate(long accountId, DateOnly statementDate, Money statementBalance, DateOnly today)
    {
        return _database.InTransaction((connection, transaction) =>
        {
            if (OperationRows.ReadInitialBalance(connection, transaction, accountId) is not { } initial)
                return ReconciliationSaveStatus.AccountMissing;
            var operations = OperationRows.ReadOperations(connection, transaction, "WHERE account_id = $id OR destination_account_id = $id", ("$id", accountId));
            var checkedIds = new HashSet<long>();
            using (var command = connection.Command(transaction, "SELECT operation_id FROM operation_checks WHERE account_id = $id;", ("$id", accountId)))
            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                    checkedIds.Add(reader.GetInt64(0));
            }

            var status = Reconciliation.Evaluate(initial, accountId, operations, checkedIds, statementDate, statementBalance);
            if (!status.IsBalanced)
                return ReconciliationSaveStatus.NotBalanced;
            connection.Run(transaction,
                "INSERT INTO reconciliations (account_id, statement_date, statement_balance_cents, validated_on) VALUES ($account, $date, $balance, $today);",
                ("$account", accountId), ("$date", AccountRows.FormatDate(statementDate)), ("$balance", statementBalance.Cents), ("$today", AccountRows.FormatDate(today)));
            return ReconciliationSaveStatus.Saved;
        });
    }

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
