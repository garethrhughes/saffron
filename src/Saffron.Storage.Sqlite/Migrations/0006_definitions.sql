-- Slice 3a (feature 0007, section 3): the thread's copy of its agent and skills. An applied script is never edited.
-- One row per distinct file, by the SHA-256 of its bytes; deleted when no thread refers to it.
CREATE TABLE definition_content (
    hash  TEXT NOT NULL PRIMARY KEY CHECK (length(hash) = 64),
    bytes BLOB NOT NULL
) STRICT, WITHOUT ROWID;

-- What a thread copied when it started: its agent and each skill it carries.
CREATE TABLE thread_definition (
    thread_id TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    kind      TEXT    NOT NULL CHECK (kind IN ('agent','skill')),
    name      TEXT    NOT NULL,
    root      TEXT    NOT NULL CHECK (root IN ('project','home')),
    hash      TEXT    NOT NULL,
    position  INTEGER NOT NULL,
    PRIMARY KEY (thread_id, kind, name)
) STRICT, WITHOUT ROWID;

-- A copied skill's files; hash names a definition_content row.
CREATE TABLE thread_definition_file (
    thread_id TEXT NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    skill     TEXT NOT NULL,
    path      TEXT NOT NULL,
    hash      TEXT NOT NULL,
    PRIMARY KEY (thread_id, skill, path)
) STRICT, WITHOUT ROWID;
