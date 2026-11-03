namespace BudgetApp.Infrastructure.Persistence.Migrations;

/// <summary>
/// Une évolution du schéma de la base : un numéro de version (à partir de 1), un nom et le SQL à exécuter.
/// L'objet est immuable. Une migration déjà livrée à un utilisateur ne doit plus jamais être modifiée ni supprimée :
/// toute correction passe par une nouvelle migration.
/// </summary>
public sealed class Migration
{
    public Migration(int version, string name, string sql)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(version, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        Version = version;
        Name = name;
        Sql = sql;
    }

    public int Version { get; }

    public string Name { get; }

    /// <summary>
    /// Une ou plusieurs instructions SQL. Elles s'exécutent dans la transaction de la migration : elles ne doivent
    /// donc contenir ni <c>COMMIT</c> ni <c>ROLLBACK</c> hors d'un <c>CREATE TRIGGER</c>, ni <c>PRAGMA user_version</c>
    /// (géré par <see cref="MigrationRunner"/>), ni <c>PRAGMA</c> incompatible avec une transaction.
    /// </summary>
    public string Sql { get; }
}
