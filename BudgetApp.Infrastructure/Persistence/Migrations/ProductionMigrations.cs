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
        new Migration(5, "CreateSeries", CreateSeriesSql),
        new Migration(6, "CreateSavingsAndEnvelopes", CreateSavingsAndEnvelopesSql),
        new Migration(7, "CreateOperationSplits", CreateOperationSplitsSql),
        new Migration(8, "CreateChecksGoalsAndRollover", CreateChecksGoalsAndRolloverSql),
        new Migration(9, "LinkProjectsToAccounts", LinkProjectsToAccountsSql),
    });

    // Migration 9 : projets (refonte des enveloppes et des objectifs d'épargne demandée par l'utilisateur le 2026-11-29).
    // envelopes.account_id : compte sur lequel le projet réserve son argent (NULL pour un projet créé avant la refonte ; supprimer le compte
    // retire ce lien). envelope_movements.operation_id : virement réel qui a apporté l'argent mis de côté (supprimer le virement supprime la mise
    // de côté ; un virement n'apporte qu'à une seule mise de côté). project_refunds : virement qui reprend une dépense sur le compte du projet ;
    // supprimer l'une ou l'autre opération retire le lien (le dépôt supprime le virement avec la dépense). Les objectifs d'épargne
    // (savings_goals) sont convertis en projets par l'application au démarrage ; la table reste, vide.
    private const string LinkProjectsToAccountsSql = """
    ALTER TABLE envelopes ADD COLUMN account_id INTEGER REFERENCES accounts (id) ON DELETE SET NULL;
    ALTER TABLE envelope_movements ADD COLUMN operation_id INTEGER REFERENCES operations (id) ON DELETE CASCADE;

    CREATE UNIQUE INDEX envelope_movements_operation ON envelope_movements (operation_id) WHERE operation_id IS NOT NULL;
    CREATE INDEX envelopes_account ON envelopes (account_id);

    CREATE TABLE project_refunds (
        expense_id  INTEGER PRIMARY KEY REFERENCES operations (id) ON DELETE CASCADE,
        transfer_id INTEGER NOT NULL UNIQUE REFERENCES operations (id) ON DELETE CASCADE
    );
    """;

    // Migration 7 (phase 13) : sous-opérations (§10) d'une dépense ou d'un revenu, dans l'ordre de saisie. Supprimer l'opération supprime ses
    // sous-opérations ; supprimer une catégorie laisse la sous-opération « sans catégorie » (comme une opération, point 25(e)).
    // Pointage et rapprochement, objectifs d'épargne, report du reste d'un budget (demande de l'utilisateur du 2026-11-25).
    // operation_checks : une opération pointée pour un compte (un virement se pointe séparément sur ses deux comptes).
    private const string CreateChecksGoalsAndRolloverSql = """
    CREATE TABLE operation_checks (
        operation_id INTEGER NOT NULL REFERENCES operations (id) ON DELETE CASCADE,
        account_id   INTEGER NOT NULL REFERENCES accounts (id) ON DELETE CASCADE,
        checked_on   TEXT NOT NULL CHECK (checked_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        PRIMARY KEY (operation_id, account_id)
    );

    CREATE INDEX operation_checks_account ON operation_checks (account_id);

    CREATE TABLE reconciliations (
        id                      INTEGER PRIMARY KEY AUTOINCREMENT,
        account_id              INTEGER NOT NULL REFERENCES accounts (id) ON DELETE CASCADE,
        statement_date          TEXT NOT NULL CHECK (statement_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        statement_balance_cents INTEGER NOT NULL CHECK (typeof(statement_balance_cents) = 'integer'),
        validated_on            TEXT NOT NULL CHECK (validated_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]')
    );

    CREATE INDEX reconciliations_account ON reconciliations (account_id, statement_date);

    CREATE TABLE savings_goals (
        id           INTEGER PRIMARY KEY AUTOINCREMENT,
        name         TEXT NOT NULL CHECK (length(name) > 0),
        account_id   INTEGER NOT NULL REFERENCES accounts (id) ON DELETE CASCADE,
        target_cents INTEGER NOT NULL CHECK (typeof(target_cents) = 'integer' AND target_cents > 0),
        target_date  TEXT CHECK (target_date IS NULL OR target_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        created_on   TEXT NOT NULL CHECK (created_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]')
    );

    ALTER TABLE budgets ADD COLUMN rollover_from TEXT CHECK (rollover_from IS NULL OR rollover_from GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]');
    """;

    private const string CreateOperationSplitsSql = """
    CREATE TABLE operation_splits (
        id           INTEGER PRIMARY KEY AUTOINCREMENT,
        operation_id INTEGER NOT NULL REFERENCES operations (id) ON DELETE CASCADE,
        position     INTEGER NOT NULL CHECK (typeof(position) = 'integer' AND position >= 0),
        name         TEXT NOT NULL CHECK (length(name) > 0),
        category_id  INTEGER REFERENCES categories (id) ON DELETE SET NULL,
        amount_cents INTEGER NOT NULL CHECK (typeof(amount_cents) = 'integer' AND amount_cents > 0),
        UNIQUE (operation_id, position)
    );

    CREATE INDEX operation_splits_category ON operation_splits (category_id);
    """;

    // Migration 6 (phase 12) : marque « épargne » des types de comptes (0 ou 1, décision D12.1) ; enveloppes virtuelles (§7.5), leurs
    // contributions et retraits, et l'affectation d'une opération à zéro ou une enveloppe (clé primaire sur l'opération). Supprimer une
    // enveloppe supprime ses mouvements et ses affectations, jamais les opérations ; supprimer une opération retire son affectation.
    // Une catégorie sert de règle d'affectation à une seule enveloppe au plus ; la supprimer retire la règle.
    private const string CreateSavingsAndEnvelopesSql = """
    ALTER TABLE account_types ADD COLUMN is_savings INTEGER NOT NULL DEFAULT 0 CHECK (typeof(is_savings) = 'integer' AND is_savings IN (0, 1));

    CREATE TABLE envelopes (
        id               INTEGER PRIMARY KEY AUTOINCREMENT,
        name             TEXT NOT NULL CHECK (length(name) > 0),
        name_key         TEXT NOT NULL UNIQUE,
        color_key        TEXT,
        target_cents     INTEGER CHECK (target_cents IS NULL OR (typeof(target_cents) = 'integer' AND target_cents > 0)),
        target_date      TEXT CHECK (target_date IS NULL OR target_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        rule_category_id INTEGER UNIQUE REFERENCES categories (id) ON DELETE SET NULL,
        created_on       TEXT NOT NULL CHECK (created_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]')
    );

    CREATE TABLE envelope_movements (
        id            INTEGER PRIMARY KEY AUTOINCREMENT,
        envelope_id   INTEGER NOT NULL REFERENCES envelopes (id) ON DELETE CASCADE,
        movement_date TEXT NOT NULL CHECK (movement_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        kind          INTEGER NOT NULL CHECK (typeof(kind) = 'integer' AND kind IN (0, 1)),
        amount_cents  INTEGER NOT NULL CHECK (typeof(amount_cents) = 'integer' AND amount_cents > 0),
        note          TEXT
    );

    CREATE TABLE operation_envelopes (
        operation_id INTEGER PRIMARY KEY REFERENCES operations (id) ON DELETE CASCADE,
        envelope_id  INTEGER NOT NULL REFERENCES envelopes (id) ON DELETE CASCADE
    );

    CREATE INDEX envelope_movements_envelope ON envelope_movements (envelope_id);
    CREATE INDEX operation_envelopes_envelope ON operation_envelopes (envelope_id);
    """;

    // Migration 5 (phase 11) : les séries récurrentes et les clés d'occurrence (série, date prévue), uniques par contrainte (§8.5.3).
    // Une clé reste quand l'opération générée est supprimée (operation_id devient NULL) : l'occurrence n'est jamais générée à nouveau.
    // Supprimer une série supprime ses clés, pas ses opérations ; supprimer un compte supprime ses séries ; supprimer une catégorie
    // laisse la série sans catégorie.
    private const string CreateSeriesSql = """
    CREATE TABLE series (
        id                     INTEGER PRIMARY KEY AUTOINCREMENT,
        type                   INTEGER NOT NULL CHECK (typeof(type) = 'integer' AND type IN (0, 1, 2)),
        description            TEXT NOT NULL CHECK (length(description) > 0),
        amount_cents           INTEGER NOT NULL CHECK (typeof(amount_cents) = 'integer' AND amount_cents > 0),
        account_id             INTEGER NOT NULL REFERENCES accounts (id) ON DELETE CASCADE,
        destination_account_id INTEGER REFERENCES accounts (id) ON DELETE CASCADE,
        category_id            INTEGER REFERENCES categories (id) ON DELETE SET NULL,
        note                   TEXT,
        start_date             TEXT NOT NULL CHECK (start_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        end_date               TEXT CHECK (end_date IS NULL OR (end_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]' AND end_date >= start_date)),
        unit                   INTEGER NOT NULL CHECK (typeof(unit) = 'integer' AND unit IN (0, 1, 2, 3)),
        interval_count         INTEGER NOT NULL CHECK (typeof(interval_count) = 'integer' AND interval_count BETWEEN 1 AND 1000),
        state                  INTEGER NOT NULL DEFAULT 0 CHECK (typeof(state) = 'integer' AND state IN (0, 1, 2)),
        auto_suspended         INTEGER NOT NULL DEFAULT 0 CHECK (typeof(auto_suspended) = 'integer' AND auto_suspended IN (0, 1)),
        resume_from            TEXT CHECK (resume_from IS NULL OR resume_from GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        created_on             TEXT NOT NULL CHECK (created_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        modified_on            TEXT NOT NULL CHECK (modified_on GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        CHECK ((type = 2) = (destination_account_id IS NOT NULL)),
        CHECK (destination_account_id IS NULL OR destination_account_id <> account_id),
        CHECK (category_id IS NULL OR type IN (0, 1))
    );

    CREATE TABLE series_occurrences (
        id           INTEGER PRIMARY KEY AUTOINCREMENT,
        series_id    INTEGER NOT NULL REFERENCES series (id) ON DELETE CASCADE,
        planned_date TEXT NOT NULL CHECK (planned_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
        operation_id INTEGER REFERENCES operations (id) ON DELETE SET NULL,
        UNIQUE (series_id, planned_date)
    );

    CREATE INDEX series_occurrences_operation ON series_occurrences (operation_id);
    """;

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
