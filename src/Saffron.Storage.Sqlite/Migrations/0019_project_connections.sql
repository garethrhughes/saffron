-- Feature 0040, AC-18 to AC-26 (ADR 0083, amendment 3): what the user answered about the connections file a project's repository brings, and
-- what they set for its connections. The repository's file is never written, and nothing here is read from it but the accepted content itself.
-- An applied script is never edited.

-- AC-20: the last content of .saffron/connections.yml the user accepted for the project, byte for byte, so that the next question can say what
-- changed. digest is of those bytes: the file is used only while it holds exactly those.
CREATE TABLE project_connections_file (
    project_id  TEXT    NOT NULL PRIMARY KEY REFERENCES project(id) ON DELETE CASCADE,
    digest      TEXT    NOT NULL,
    content     BLOB    NOT NULL,
    accepted_at INTEGER NOT NULL
) STRICT, WITHOUT ROWID;

-- AC-21: a tool the user turned off or set to Allow; one without a row asks. runs_as is a digest of the connection's command, arguments and
-- values' names: a row counts for a connection that is run in exactly that way, and goes in the write that accepts another.
CREATE TABLE project_connection_switch (
    project_id TEXT NOT NULL REFERENCES project(id) ON DELETE CASCADE,
    connection TEXT NOT NULL,
    tool       TEXT NOT NULL,
    runs_as    TEXT NOT NULL,
    choice     TEXT NOT NULL CHECK (choice IN ('off', 'allow')),
    PRIMARY KEY (project_id, connection, tool)
) STRICT, WITHOUT ROWID;

-- AC-21: a folder agents can change that the user lets the server be given.
CREATE TABLE project_connection_folder (
    project_id TEXT NOT NULL REFERENCES project(id) ON DELETE CASCADE,
    connection TEXT NOT NULL,
    folder     TEXT NOT NULL,
    runs_as    TEXT NOT NULL,
    PRIMARY KEY (project_id, connection, folder)
) STRICT, WITHOUT ROWID;

-- AC-21 and AC-25: the agents the user gave a connection to, where the user's own file can't say it: every agent of a project's connection, and
-- a project's agent of the user's own (scope 'user', runs_as empty). agent_project is the project's stored id for a project's agent, and empty
-- for any other. Of two projects, so no reference: what names a project is deleted with it.
CREATE TABLE connection_agent (
    scope         TEXT NOT NULL,
    connection    TEXT NOT NULL,
    root          TEXT NOT NULL CHECK (root IN ('assistant', 'saffron', 'home', 'project')),
    agent_project TEXT NOT NULL CHECK ((root = 'project') = (agent_project <> '')),
    name          TEXT NOT NULL,
    runs_as       TEXT NOT NULL,
    PRIMARY KEY (scope, connection, root, agent_project, name)
) STRICT, WITHOUT ROWID;
