-- Slice 4b (feature 0016, section 9; ADR 0058, point 9): a thread may copy an agent or a workflow from Saffron's own
-- read-only root, shipped with the app, and its copy keeps that root as 'saffron'. SQLite cannot widen a CHECK in place,
-- so both tables are made again with the rows they had. Nothing references either table.
-- An applied script is never edited.
CREATE TABLE thread_definition_new (
    thread_id TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    kind      TEXT    NOT NULL CHECK (kind IN ('agent','skill','commands')),
    name      TEXT    NOT NULL,
    root      TEXT    NOT NULL CHECK (root IN ('project','home','saffron')),
    hash      TEXT    NOT NULL,
    position  INTEGER NOT NULL,
    PRIMARY KEY (thread_id, kind, name)
) STRICT, WITHOUT ROWID;

INSERT INTO thread_definition_new (thread_id, kind, name, root, hash, position)
    SELECT thread_id, kind, name, root, hash, position FROM thread_definition;

DROP TABLE thread_definition;

ALTER TABLE thread_definition_new RENAME TO thread_definition;

CREATE TABLE thread_workflow_new (
    thread_id TEXT NOT NULL PRIMARY KEY REFERENCES thread(id) ON DELETE CASCADE,
    name      TEXT NOT NULL,
    root      TEXT NOT NULL CHECK (root IN ('project','home','saffron')),
    hash      TEXT NOT NULL,
    cursor    TEXT NOT NULL
) STRICT, WITHOUT ROWID;

INSERT INTO thread_workflow_new (thread_id, name, root, hash, cursor)
    SELECT thread_id, name, root, hash, cursor FROM thread_workflow;

DROP TABLE thread_workflow;

ALTER TABLE thread_workflow_new RENAME TO thread_workflow;
