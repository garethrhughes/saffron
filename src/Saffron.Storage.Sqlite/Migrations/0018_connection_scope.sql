-- Feature 0040, AC-22 (ADR 0083): a project's file can hold a connection of the same name as one of the user's, and it is another
-- connection. scope is 'user', or 'project:' and the project's stored id. What was kept before this is the user's: there was no other.
-- An applied script is never edited.

CREATE TABLE connection_definition_scoped (
    scope       TEXT    NOT NULL,
    connection  TEXT    NOT NULL,
    tool        TEXT    NOT NULL,
    runs_as     TEXT    NOT NULL,
    definition  TEXT    NOT NULL,
    description TEXT    NOT NULL,
    schema      TEXT    NOT NULL,
    kept_at     INTEGER NOT NULL,
    PRIMARY KEY (scope, connection, tool)
) STRICT, WITHOUT ROWID;

INSERT INTO connection_definition_scoped (scope, connection, tool, runs_as, definition, description, schema, kept_at)
SELECT 'user', connection, tool, runs_as, definition, description, schema, kept_at FROM connection_definition;

DROP TABLE connection_definition;
ALTER TABLE connection_definition_scoped RENAME TO connection_definition;

CREATE TABLE thread_connection_allowance_scoped (
    thread_id    TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    scope        TEXT    NOT NULL,
    connection   TEXT    NOT NULL,
    tool         TEXT    NOT NULL,
    definition   TEXT    NOT NULL,
    given_at     INTEGER NOT NULL,
    decision_seq INTEGER NOT NULL,
    PRIMARY KEY (thread_id, scope, connection, tool)
) STRICT, WITHOUT ROWID;

INSERT INTO thread_connection_allowance_scoped (thread_id, scope, connection, tool, definition, given_at, decision_seq)
SELECT thread_id, 'user', connection, tool, definition, given_at, decision_seq FROM thread_connection_allowance;

DROP TABLE thread_connection_allowance;
ALTER TABLE thread_connection_allowance_scoped RENAME TO thread_connection_allowance;

-- A column added to a table that has rows needs a value for them; every row written from now on names its own.
ALTER TABLE thread_connection_call ADD COLUMN scope TEXT NOT NULL DEFAULT 'user';
