using BudgetApp.Core.Operations;
using BudgetApp.Infrastructure.Persistence;

namespace BudgetApp.Infrastructure.Operations;

/// <summary>Une opération à importer et l'indication qu'elle est déjà vue sur le relevé (pointée sur son compte).</summary>
public sealed record ImportItem(OperationInput Input, bool MarkChecked);

public enum ImportStatus
{
    Imported,

    /// <summary>Au moins une opération est refusée par les règles : rien n'est enregistré.</summary>
    Invalid,
}

public sealed record ImportResult(ImportStatus Status, int Created, int? InvalidIndex, IReadOnlyList<OperationError> Errors);

/// <summary>
/// Enregistrement d'un import de relevé (demande de l'utilisateur du 2026-11-25) : tout ou rien, dans une seule transaction. Chaque opération est
/// validée avec les mêmes règles qu'une saisie ; si une seule est refusée, aucune n'est créée.
/// </summary>
public sealed class StatementImportRepository
{
    private readonly SqliteDatabase _database;

    public StatementImportRepository(SqliteDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    public ImportResult Import(IReadOnlyList<ImportItem> items, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(items);
        return _database.InTransaction((connection, transaction) =>
        {
            var context = OperationRows.ReadContext(connection, transaction, today);
            var valid = new List<(OperationInput Input, bool Check)>();
            for (var index = 0; index < items.Count; index++)
            {
                var validation = OperationValidator.Validate(items[index].Input, context);
                if (!validation.IsValid)
                    return new ImportResult(ImportStatus.Invalid, 0, index, validation.Errors);
                valid.Add((validation.Valid!, items[index].MarkChecked));
            }

            foreach (var (input, check) in valid)
            {
                var created = OperationRepository.InsertValid(connection, transaction, input, today);
                if (check)
                    ReconciliationRepository.SetChecked(connection, transaction, created.Id, input.AccountId, true, today);
            }

            return new ImportResult(ImportStatus.Imported, valid.Count, null, []);
        });
    }
}
