namespace BudgetApp.Infrastructure.Persistence.Migrations;

/// <summary>
/// Le catalogue des migrations livrées avec l'application.
///
/// Règles :
/// - les versions sont numérotées à partir de 1, sans trou, dans l'ordre ;
/// - une migration déjà livrée n'est jamais modifiée ni supprimée (une garde SHA-256 dans les tests le vérifie) ;
/// - chaque nouvelle migration est ajoutée à la fin de la liste avec son empreinte dans les tests.
///
/// La migration 1 crée les types de comptes et les comptes (phase 5). Les montants sont des entiers en centimes
/// (le contrôle <c>typeof</c> refuse un nombre à virgule), les dates sont du texte ISO <c>yyyy-MM-dd</c>.
/// Les listes de couleurs et d'icônes ne figurent pas dans le schéma : elles sont validées par <c>Core</c>.
///
/// La migration 2 crée les catégories (phase 6) : type en 0 (dépense) ou 1 (revenu), état en 0 (active) ou 1 (inactive),
/// couleur et icône facultatives, nom unique <b>dans un même type</b>. Les opérations (phase 7) référenceront les
/// catégories par une colonne qui se met à NULL à la suppression d'une catégorie.
/// </summary>
public static class ProductionMigrations
{
    public static IReadOnlyList<Migration> All { get; } = Array.AsReadOnly(new[]
    {
        new Migration(1, "CreateAccounts", CreateAccountsSql),
        new Migration(2, "CreateCategories", CreateCategoriesSql),
    });

    private const string CreateAccountsSql = """
    CREATE TABLE account_types (
        id       INTEGER PRIMARY KEY AUTOINCREMENT,
        name     TEXT NOT NULL CHECK (length(name) > 0),
        name_key TEXT NOT NULL UNIQUE
    );

    CREATE TABLE accounts (
        id                    INTEGER PRIMARY KEY AUTOINCREMENT,
        name                  TEXT NOT NULL CHECK (length(name) > 0),
        name_key              TEXT NOT NULL UNIQUE,
        type_id               INTEGER NOT NULL REFERENCES account_types (id) ON DELETE RESTRICT,
        initial_balance_cents INTEGER NOT NULL CHECK (typeof(initial_balance_cents) = 'integer'),
        created_on            TEXT NOT NULL CHECK (created_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        is_archived           INTEGER NOT NULL DEFAULT 0 CHECK (is_archived IN (0, 1)),
        color_key             TEXT NOT NULL,
        icon_key              TEXT,
        overdraft_limit_cents INTEGER CHECK (overdraft_limit_cents IS NULL
                              OR (typeof(overdraft_limit_cents) = 'integer' AND overdraft_limit_cents >= 0))
    );

    CREATE INDEX accounts_type_id ON accounts (type_id);
    """;

    private const string CreateCategoriesSql = """
    CREATE TABLE categories (
        id          INTEGER PRIMARY KEY AUTOINCREMENT,
        name        TEXT NOT NULL CHECK (length(name) > 0),
        name_key    TEXT NOT NULL,
        kind        INTEGER NOT NULL CHECK (typeof(kind) = 'integer' AND kind IN (0, 1)),
        is_inactive INTEGER NOT NULL DEFAULT 0 CHECK (typeof(is_inactive) = 'integer' AND is_inactive IN (0, 1)),
        color_key   TEXT,
        icon_key    TEXT,
        UNIQUE (kind, name_key)
    );
    """;
}
