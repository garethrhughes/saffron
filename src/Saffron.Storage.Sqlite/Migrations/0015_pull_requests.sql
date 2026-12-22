-- Feature 0036, AC-13 (ADR 0076, point 14): a thread's pull request, one row per thread, deleted with the thread. The host, the
-- repository (owner/name), its number and address, the head commit the host reported, the commit Saffron last pushed for the
-- thread, when it opened, whether it opened as a draft or was already open, the "Remove the worktree once merged" switch, the end
-- of the checks wait and of the merge watch, and where it stands. No token, no title and no body: those are never kept.
-- An applied script is never edited.
CREATE TABLE thread_pull_request (
    thread_id          TEXT    NOT NULL PRIMARY KEY REFERENCES thread(id) ON DELETE CASCADE,
    host               TEXT    NOT NULL,
    repository         TEXT    NOT NULL,
    number             INTEGER NOT NULL CHECK (number > 0),
    url                TEXT    NOT NULL,
    head_commit        TEXT    NOT NULL,
    pushed_commit      TEXT    NOT NULL,
    opened_at          INTEGER NOT NULL,
    draft              INTEGER NOT NULL CHECK (draft IN (0, 1)),
    already_open       INTEGER NOT NULL CHECK (already_open IN (0, 1)),
    remove_when_merged INTEGER NOT NULL CHECK (remove_when_merged IN (0, 1)),
    checks_until       INTEGER,
    watch_until        INTEGER NOT NULL,
    state              TEXT    NOT NULL CHECK (state IN ('open', 'merged', 'closed', 'removed', 'kept'))
) STRICT, WITHOUT ROWID;
