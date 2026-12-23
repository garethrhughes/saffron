-- Feature 0039 (ADR 0083): what Saffron keeps of the user's connections besides their own file. A definition is a digest, never a
-- server's text. An applied script is never edited.

-- AC-10: how a tool was described when it was first seen on Allow, or as the user accepted it since. runs_as is a digest of the
-- connection's command: with another command the tool is seen for the first time again. description and schema are digests of those
-- parts of the definition, so the user can be told which of them changed.
CREATE TABLE connection_definition (
    connection  TEXT    NOT NULL,
    tool        TEXT    NOT NULL,
    runs_as     TEXT    NOT NULL,
    definition  TEXT    NOT NULL,
    description TEXT    NOT NULL,
    schema      TEXT    NOT NULL,
    kept_at     INTEGER NOT NULL,
    PRIMARY KEY (connection, tool)
) STRICT, WITHOUT ROWID;

-- AC-8: the tools the user allowed in a thread, each as it was described then; withdrawn by the user and deleted with the thread.
CREATE TABLE thread_connection_allowance (
    thread_id    TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    connection   TEXT    NOT NULL,
    tool         TEXT    NOT NULL,
    definition   TEXT    NOT NULL,
    given_at     INTEGER NOT NULL,
    decision_seq INTEGER NOT NULL,
    PRIMARY KEY (thread_id, connection, tool)
) STRICT, WITHOUT ROWID;

-- AC-18: a call about to be sent, taken away once the server has answered. One that stays was cut off, and may have taken effect: the
-- thread asks before that tool is used again.
CREATE TABLE thread_connection_call (
    thread_id  TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    call_seq   INTEGER NOT NULL,
    connection TEXT    NOT NULL,
    tool       TEXT    NOT NULL,
    PRIMARY KEY (thread_id, call_seq)
) STRICT, WITHOUT ROWID;
