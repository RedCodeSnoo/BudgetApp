using BudgetApp.Core.Categories;
using BudgetApp.Infrastructure.Accounts;
using Microsoft.Data.Sqlite;

namespace BudgetApp.Infrastructure.Categories;

// Conversion entre les lignes SQLite et les types de Core : type en 0 (dépense) ou 1 (revenu),
// état en 0 (active) ou 1 (inactive), couleur et icône facultatives.
internal static class CategoryRows
{
    public const string Columns = "id, name, kind, is_inactive, color_key, icon_key";

    public static List<Category> ReadCategories(SqliteConnection connection, SqliteTransaction? transaction, string where = "", params (string Name, object? Value)[] parameters)
    {
        using var command = connection.Command(transaction, $"SELECT {Columns} FROM categories {where};", parameters);
        using var reader = command.ExecuteReader();

        var categories = new List<Category>();
        while (reader.Read())
            categories.Add(ReadCategory(reader));

        return categories;
    }

    private static Category ReadCategory(SqliteDataReader reader)
    {
        return new Category(
            reader.GetInt64(0),
            reader.GetString(1),
            reader.GetInt64(2) == 0 ? CategoryKind.Expense : CategoryKind.Income,
            reader.GetInt64(3) == 0 ? CategoryState.Active : CategoryState.Inactive,
            reader.IsDBNull(4) ? null : reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5));
    }
}
