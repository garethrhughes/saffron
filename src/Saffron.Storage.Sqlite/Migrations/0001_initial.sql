-- Slice 1 (feature brief 0001, section 3.2). An applied script is never edited: add a new numbered script.
-- Times are Unix milliseconds, UTC.

CREATE TABLE schema_version (
    version       INTEGER PRIMARY KEY,
    applied_at    INTEGER NOT NULL,
    script_sha256 TEXT    NOT NULL
) STRICT;

CREATE TABLE thread (
    id               TEXT PRIMARY KEY,
    project_id       TEXT,
    title            TEXT    NOT NULL,
    state            TEXT    NOT NULL CHECK (state IN ('draft','queued','working','needs_you','failed','done','stopped')),
    state_reason     TEXT,
    provider_id      TEXT    NOT NULL,
    model_alias      TEXT    NOT NULL,
    provider_session TEXT,
    created_at       INTEGER NOT NULL,
    updated_at       INTEGER NOT NULL
) STRICT;

CREATE TABLE event (
    thread_id         TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    seq               INTEGER NOT NULL,
    step_execution_id TEXT,
    kind              TEXT    NOT NULL,
    ts                INTEGER NOT NULL,
    payload_json      TEXT    NOT NULL,
    PRIMARY KEY (thread_id, seq)
) STRICT, WITHOUT ROWID;

CREATE TABLE message_in_flight (
    thread_id         TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    seq               INTEGER NOT NULL,
    step_execution_id TEXT    NOT NULL,
    run_id            TEXT    NOT NULL,
    started_at        INTEGER NOT NULL,
    checkpointed_at   INTEGER NOT NULL,
    text              TEXT    NOT NULL,
    PRIMARY KEY (thread_id, seq)
) STRICT, WITHOUT ROWID;

CREATE TABLE draft (
    scope      TEXT PRIMARY KEY,      -- 'scratchpad', later 'project:<id>'
    text       TEXT    NOT NULL,
    updated_at INTEGER NOT NULL
) STRICT;

CREATE TABLE setting (
    key        TEXT PRIMARY KEY,
    value_json TEXT    NOT NULL,
    updated_at INTEGER NOT NULL
) STRICT;
