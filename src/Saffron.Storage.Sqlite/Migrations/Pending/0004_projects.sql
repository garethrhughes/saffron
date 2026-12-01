-- Slice 2c (feature 0004, section 2.1). An applied script is never edited.
-- Pending: kept out of the app's scripts until stream A ships the store code that uses it, then moved up to
-- Migrations/ and its hash added to MigrationScripts.ShippedSha256.
CREATE TABLE project (
    id        TEXT    PRIMARY KEY,
    path      TEXT    NOT NULL UNIQUE,
    name      TEXT    NOT NULL,
    device    INTEGER NOT NULL,
    inode     INTEGER NOT NULL,
    position  INTEGER NOT NULL,
    added_at  INTEGER NOT NULL
) STRICT;

-- Where a project thread runs. A Scratchpad thread has no row (its folder is scratch/<thread>/).
CREATE TABLE thread_workspace (
    thread_id         TEXT    PRIMARY KEY REFERENCES thread(id) ON DELETE CASCADE,
    kind              TEXT    NOT NULL CHECK (kind IN ('worktree','checkout')),
    working_directory TEXT    NOT NULL,
    repository_root   TEXT,
    git_dir           TEXT,
    common_dir        TEXT,
    branch            TEXT,
    base_ref          TEXT,
    base_commit       TEXT,
    created_at        INTEGER NOT NULL,
    CHECK (kind = 'checkout' OR (branch IS NOT NULL AND base_commit IS NOT NULL AND common_dir IS NOT NULL AND git_dir IS NOT NULL))
) STRICT;

CREATE INDEX thread_by_project ON thread (project_id);
