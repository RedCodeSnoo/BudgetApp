using System.Globalization;
using BudgetApp.Core.Monetary;
using BudgetApp.Core.Savings;
using BudgetApp.Infrastructure.Accounts;
using BudgetApp.Infrastructure.Operations;
using BudgetApp.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Savings;

public enum SavingsGoalSaveStatus
{
    Saved,
    Invalid,
    NotFound,
}

public sealed record SavingsGoalSaveResult(SavingsGoalSaveStatus Status, IReadOnlyList<SavingsGoalError> Errors, SavingsGoal? Goal)
{
    public bool IsSaved => Status == SavingsGoalSaveStatus.Saved;
}

/// <summary>Objectifs d'épargne liés à un compte (demande de l'utilisateur du 2026-11-25). Supprimer un objectif ne touche à aucune opération.</summary>
public sealed class SavingsGoalRepository
{
    private readonly SqliteDatabase _database;

    public SavingsGoalRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <summary>Les objectifs, par date cible (sans date en dernier), puis par nom.</summary>
    public IReadOnlyList<SavingsGoal> GetGoals()
    {
        using var connection = _database.OpenConnection();
        return Read(connection, null, string.Empty)
            .OrderBy(g => g.TargetDate ?? DateOnly.MaxValue)
            .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(g => g.Id)
            .ToList();
    }

    public SavingsGoalSaveResult Create(SavingsGoalInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        return _database.InTransaction((connection, transaction) =>
        {
            var validation = SavingsGoalRules.Validate(input, today, OperationRows.ReadAccountStates(connection, transaction));
            if (!validation.IsValid)
                return new SavingsGoalSaveResult(SavingsGoalSaveStatus.Invalid, validation.Errors, null);
            var valid = validation.Valid!;
            connection.Run(transaction,
                "INSERT INTO savings_goals (name, account_id, target_cents, target_date, created_on) VALUES ($name, $account, $target, $date, $today);",
                ("$name", valid.Name), ("$account", valid.AccountId), ("$target", valid.Target.Cents),
                ("$date", valid.TargetDate is { } d ? AccountRows.FormatDate(d) : null), ("$today", AccountRows.FormatDate(today)));
            var goal = new SavingsGoal(connection.LastInsertedId(transaction), valid.Name!, valid.AccountId, valid.Target, valid.TargetDate, today);
            return new SavingsGoalSaveResult(SavingsGoalSaveStatus.Saved, [], goal);
        });
    }

    public SavingsGoalSaveResult Update(long id, SavingsGoalInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);
        return _database.InTransaction((connection, transaction) =>
        {
            var current = Read(connection, transaction, "WHERE id = $id", ("$id", id)).FirstOrDefault();
            if (current is null)
                return new SavingsGoalSaveResult(SavingsGoalSaveStatus.NotFound, [], null);
            var validation = SavingsGoalRules.Validate(input, today, OperationRows.ReadAccountStates(connection, transaction));
            if (!validation.IsValid)
                return new SavingsGoalSaveResult(SavingsGoalSaveStatus.Invalid, validation.Errors, null);
            var valid = validation.Valid!;
            connection.Run(transaction,
                "UPDATE savings_goals SET name = $name, account_id = $account, target_cents = $target, target_date = $date WHERE id = $id;",
                ("$id", id), ("$name", valid.Name), ("$account", valid.AccountId), ("$target", valid.Target.Cents),
                ("$date", valid.TargetDate is { } d ? AccountRows.FormatDate(d) : null));
            var updated = current with { Name = valid.Name!, AccountId = valid.AccountId, Target = valid.Target, TargetDate = valid.TargetDate };
            return new SavingsGoalSaveResult(SavingsGoalSaveStatus.Saved, [], updated);
        });
    }

    public bool Delete(long id) =>
        _database.InTransaction((connection, transaction) => connection.Run(transaction, "DELETE FROM savings_goals WHERE id = $id;", ("$id", id)) > 0);

    private static List<SavingsGoal> Read(SqliteConnection connection, SqliteTransaction? transaction, string where, params (string, object?)[] parameters)
    {
        using var command = connection.Command(transaction, $"SELECT id, name, account_id, target_cents, target_date, created_on FROM savings_goals {where};", parameters);
        using var reader = command.ExecuteReader();
        var goals = new List<SavingsGoal>();
        while (reader.Read())
        {
            goals.Add(new SavingsGoal(
                reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2), Money.FromCents(reader.GetInt64(3)),
                reader.IsDBNull(4) ? null : ParseDate(reader.GetString(4)), ParseDate(reader.GetString(5))));
        }

        return goals;
    }

    private static DateOnly ParseDate(string text) => DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
