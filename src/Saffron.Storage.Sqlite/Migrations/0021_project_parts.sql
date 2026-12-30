-- Feature 0051 (ADR 0089, points 1 and 9): a project's commands belong to a folder of it, a part. The folder is '' for the top
-- folder, which every row from before is; it is where the command starts, never text in it. A folder's name is the
-- repository's: confidential, as a line is, and never logged. An applied script is never edited.

CREATE TABLE project_command_new (
    project_id TEXT    NOT NULL REFERENCES project(id) ON DELETE CASCADE,
    folder     TEXT    NOT NULL DEFAULT '',
    name       TEXT    NOT NULL,
    command    TEXT    NOT NULL,
    source     TEXT    NOT NULL CHECK (source IN ('detected','agent','user')),
    position   INTEGER NOT NULL,
    PRIMARY KEY (project_id, folder, name, source),
    CHECK (source <> 'agent' OR folder = '')
) STRICT, WITHOUT ROWID;

INSERT INTO project_command_new (project_id, folder, name, command, source, position)
    SELECT project_id, '', name, command, source, position FROM project_command;

DROP TABLE project_command;

ALTER TABLE project_command_new RENAME TO project_command;

CREATE TABLE thread_project_command_new (
    thread_id TEXT    NOT NULL REFERENCES thread_project_commands(thread_id) ON DELETE CASCADE,
    folder    TEXT    NOT NULL DEFAULT '',
    name      TEXT    NOT NULL,
    command   TEXT    NOT NULL,
    source    TEXT    NOT NULL CHECK (source IN ('detected','agent','repository','user')),
    accepted  INTEGER NOT NULL CHECK (accepted IN (0, 1)),
    position  INTEGER NOT NULL,
    PRIMARY KEY (thread_id, folder, name),
    CHECK (source NOT IN ('agent','repository') OR folder = '')
) STRICT, WITHOUT ROWID;

INSERT INTO thread_project_command_new (thread_id, folder, name, command, source, accepted, position)
    SELECT thread_id, '', name, command, source, accepted, position FROM thread_project_command;

DROP TABLE thread_project_command;

ALTER TABLE thread_project_command_new RENAME TO thread_project_command;

-- A project's parts as they were last found, in their order, and whether the user left each out of the check: only the user's press in
-- Settings writes left_out. A part that is no longer found keeps its row while it is left out, so that it doesn't come back in by itself.
-- kind is of Saffron's closed set; past_cap says it was found past a cap and has no commands. A project with no row has one part, its top folder.
CREATE TABLE project_part (
    project_id TEXT    NOT NULL REFERENCES project(id) ON DELETE CASCADE,
    folder     TEXT    NOT NULL,
    kind       TEXT    NOT NULL,
    position   INTEGER NOT NULL,
    left_out   INTEGER NOT NULL DEFAULT 0 CHECK (left_out IN (0, 1)),
    past_cap   INTEGER NOT NULL DEFAULT 0 CHECK (past_cap IN (0, 1)),
    found      INTEGER NOT NULL DEFAULT 1 CHECK (found IN (0, 1)),
    PRIMARY KEY (project_id, folder)
) STRICT, WITHOUT ROWID;

-- A thread's copy of them, as it took them at its start.
CREATE TABLE thread_project_part (
    thread_id TEXT    NOT NULL REFERENCES thread_project_commands(thread_id) ON DELETE CASCADE,
    folder    TEXT    NOT NULL,
    kind      TEXT    NOT NULL,
    position  INTEGER NOT NULL,
    left_out  INTEGER NOT NULL DEFAULT 0 CHECK (left_out IN (0, 1)),
    past_cap  INTEGER NOT NULL DEFAULT 0 CHECK (past_cap IN (0, 1)),
    PRIMARY KEY (thread_id, folder)
) STRICT, WITHOUT ROWID;

-- How the parts were looked for: what was skipped or past a cap, as counts, and the folders not known to be covered, as JSON.
ALTER TABLE project_commands_state ADD COLUMN parts_look TEXT;
ALTER TABLE thread_project_commands ADD COLUMN parts_look TEXT;

-- A thread's rule for a project's command holds the folder it starts in beside its text (AC-13); '' is the top folder, and any other rule's.
ALTER TABLE permission_rule ADD COLUMN folder TEXT NOT NULL DEFAULT '';
