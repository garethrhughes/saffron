-- Slice 4b (feature 0016, section 6; ADR 0058, point 6): a workflow thread's copy of the project's .saffron/commands.yml is a
-- thread_definition row of kind 'commands', its bytes in definition_content as every copied file's are. SQLite cannot widen
-- a CHECK in place, so the table is made again with the rows it had. Nothing references thread_definition.
-- An applied script is never edited.
CREATE TABLE thread_definition_new (
    thread_id TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    kind      TEXT    NOT NULL CHECK (kind IN ('agent','skill','commands')),
    name      TEXT    NOT NULL,
    root      TEXT    NOT NULL CHECK (root IN ('project','home')),
    hash      TEXT    NOT NULL,
    position  INTEGER NOT NULL,
    PRIMARY KEY (thread_id, kind, name)
) STRICT, WITHOUT ROWID;

INSERT INTO thread_definition_new (thread_id, kind, name, root, hash, position)
    SELECT thread_id, kind, name, root, hash, position FROM thread_definition;

DROP TABLE thread_definition;

ALTER TABLE thread_definition_new RENAME TO thread_definition;
