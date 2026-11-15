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
///
/// La migration 3 crée les opérations (phase 7) : un virement est une seule ligne qui relie deux comptes ; la mention « compte supprimé » et les
/// comptes encore présents sont cohérents par contrainte ; supprimer une catégorie rend ses opérations « sans catégorie » (<c>ON DELETE SET NULL</c>) ;
/// la base refuse de supprimer un compte dont une opération perdrait son compte sans que le dépôt ait appliqué la règle de <c>Core</c> avant.
///
/// La migration 4 crée les budgets (phase 8) : un budget par catégorie et par périodicité (hebdomadaire 0, mensuelle 1), et l'historique de ses
/// montants (une version par date d'effet ; un montant NULL marque la fin du budget). Supprimer une catégorie supprime ses budgets.
/// </summary>
public static class ProductionMigrations
{
    public static IReadOnlyList<Migration> All { get; } = Array.AsReadOnly(new[]
    {
        new Migration(1, "CreateAccounts", CreateAccountsSql),
        new Migration(2, "CreateCategories", CreateCategoriesSql),
        new Migration(3, "CreateOperations", CreateOperationsSql),
        new Migration(4, "CreateBudgets", CreateBudgetsSql),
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

    private const string CreateOperationsSql = """
    CREATE TABLE operations (
        id                     INTEGER PRIMARY KEY AUTOINCREMENT,
        type                   INTEGER NOT NULL CHECK (typeof(type) = 'integer' AND type IN (0, 1, 2, 3)),
        operation_date         TEXT NOT NULL CHECK (operation_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        description            TEXT NOT NULL CHECK (length(description) > 0),
        amount_cents           INTEGER NOT NULL CHECK (typeof(amount_cents) = 'integer'),
        account_id             INTEGER REFERENCES accounts (id) ON DELETE SET NULL,
        destination_account_id INTEGER REFERENCES accounts (id) ON DELETE SET NULL,
        deleted_mark           INTEGER NOT NULL DEFAULT 0 CHECK (typeof(deleted_mark) = 'integer' AND deleted_mark IN (0, 1, 2)),
        category_id            INTEGER REFERENCES categories (id) ON DELETE SET NULL,
        note                   TEXT,
        observed_balance_cents INTEGER CHECK (observed_balance_cents IS NULL OR typeof(observed_balance_cents) = 'integer'),
        reason                 TEXT,
        created_on             TEXT NOT NULL CHECK (created_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        modified_on            TEXT NOT NULL CHECK (modified_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        CHECK (type = 3 OR amount_cents > 0),
        CHECK (type <> 3 OR amount_cents <> 0),
        CHECK (type = 2 OR (account_id IS NOT NULL AND destination_account_id IS NULL AND deleted_mark = 0)),
        CHECK (type <> 2 OR (
            (account_id IS NOT NULL AND destination_account_id IS NOT NULL AND account_id <> destination_account_id AND deleted_mark = 0)
            OR (account_id IS NULL AND destination_account_id IS NOT NULL AND deleted_mark = 1)
            OR (account_id IS NOT NULL AND destination_account_id IS NULL AND deleted_mark = 2))),
        CHECK (category_id IS NULL OR type IN (0, 1)),
        CHECK ((type = 3) = (observed_balance_cents IS NOT NULL)),
        CHECK (type = 3 OR reason IS NULL)
    );

    CREATE INDEX operations_account_date ON operations (account_id, operation_date);
    CREATE INDEX operations_destination_account ON operations (destination_account_id);
    CREATE INDEX operations_category ON operations (category_id);
    CREATE INDEX operations_date ON operations (operation_date);
    """;

    private const string CreateBudgetsSql = """
    CREATE TABLE budgets (
        id          INTEGER PRIMARY KEY AUTOINCREMENT,
        category_id INTEGER NOT NULL REFERENCES categories (id) ON DELETE CASCADE,
        period_kind INTEGER NOT NULL CHECK (typeof(period_kind) = 'integer' AND period_kind IN (0, 1)),
        UNIQUE (category_id, period_kind)
    );

    CREATE TABLE budget_versions (
        id             INTEGER PRIMARY KEY AUTOINCREMENT,
        budget_id      INTEGER NOT NULL REFERENCES budgets (id) ON DELETE CASCADE,
        effective_from TEXT NOT NULL CHECK (effective_from GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        amount_cents   INTEGER CHECK (amount_cents IS NULL OR (typeof(amount_cents) = 'integer' AND amount_cents >= 0)),
        UNIQUE (budget_id, effective_from)
    );
    """;
}
