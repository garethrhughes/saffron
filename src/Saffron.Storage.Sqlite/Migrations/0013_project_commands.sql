-- Feature 0034 (ADR 0074, points 1, 4, 7 and 8): a project's commands, kept in Saffron's own store and never in the project,
-- and a thread's copy of its project's effective commands. A line is internal data: never logged.
-- An applied script is never edited.

-- What Saffron detected, an agent named or the user set for a project: one row per name and source, side by side; which
-- wins is decided when a thread starts. A repository's own .saffron/commands.yml is read from the project, never stored here.
CREATE TABLE project_command (
    project_id TEXT    NOT NULL REFERENCES project(id) ON DELETE CASCADE,
    name       TEXT    NOT NULL,
    command    TEXT    NOT NULL,
    source     TEXT    NOT NULL CHECK (source IN ('detected','agent','user')),
    position   INTEGER NOT NULL,
    PRIMARY KEY (project_id, name, source)
) STRICT, WITHOUT ROWID;

-- The marker files' fingerprint the detected rows were found under (null: detect again at the next thread's start), and the
-- SHA-256 of the commands.yml content and of the agent-named set the user accepted.
CREATE TABLE project_commands_state (
    project_id            TEXT    PRIMARY KEY REFERENCES project(id) ON DELETE CASCADE,
    fingerprint           TEXT,
    detected_at           INTEGER,
    accepted_file_sha256  TEXT,
    accepted_agent_sha256 TEXT
) STRICT;

-- A thread's copy: its row says the thread took one (perhaps empty); a thread stored before this script has none.
CREATE TABLE thread_project_commands (
    thread_id TEXT PRIMARY KEY REFERENCES thread(id) ON DELETE CASCADE
) STRICT;

CREATE TABLE thread_project_command (
    thread_id TEXT    NOT NULL REFERENCES thread_project_commands(thread_id) ON DELETE CASCADE,
    name      TEXT    NOT NULL,
    command   TEXT    NOT NULL,
    source    TEXT    NOT NULL CHECK (source IN ('detected','agent','repository','user')),
    accepted  INTEGER NOT NULL CHECK (accepted IN (0, 1)),
    position  INTEGER NOT NULL,
    PRIMARY KEY (thread_id, name)
) STRICT, WITHOUT ROWID;
