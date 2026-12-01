-- Slice 2d (feature 0005, section 7.1). An applied script is never edited.
CREATE TABLE git_snapshot (
    thread_id         TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    n                 INTEGER NOT NULL CHECK (n >= 0),
    kind              TEXT    NOT NULL CHECK (kind IN ('baseline','late_baseline','before_turn','after_turn')),
    commit_id         TEXT    NOT NULL,
    tree_id           TEXT    NOT NULL,
    head_commit       TEXT,
    step_execution_id TEXT,
    event_seq         INTEGER NOT NULL,
    gap               INTEGER NOT NULL DEFAULT 0 CHECK (gap IN (0, 1)),
    skipped_large     INTEGER NOT NULL DEFAULT 0,
    skipped_nested    INTEGER NOT NULL DEFAULT 0,
    skipped_other     INTEGER NOT NULL DEFAULT 0,
    created_at        INTEGER NOT NULL,
    PRIMARY KEY (thread_id, n)
) STRICT, WITHOUT ROWID;
