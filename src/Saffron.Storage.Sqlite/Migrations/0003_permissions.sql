-- Slice 2b (feature 0003, section 5.3). An applied script is never edited.
CREATE TABLE permission_rule (
    id           TEXT    PRIMARY KEY,
    thread_id    TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    tool         TEXT    NOT NULL,
    match_kind   TEXT    NOT NULL CHECK (match_kind IN ('prefix','exact')),
    words_json   TEXT,
    exact_text   TEXT,
    created_at   INTEGER NOT NULL,
    decision_seq INTEGER NOT NULL,
    CHECK ((match_kind = 'prefix' AND words_json IS NOT NULL AND exact_text IS NULL)
        OR (match_kind = 'exact'  AND exact_text IS NOT NULL AND words_json IS NULL))
) STRICT;
CREATE INDEX permission_rule_by_thread ON permission_rule (thread_id);

-- A CLI process tree that may outlive the app (section 7.4). No foreign key: a sweep must outlive a deleted thread.
CREATE TABLE live_process (
    run_id      TEXT    PRIMARY KEY,
    thread_id   TEXT    NOT NULL,
    pid         INTEGER NOT NULL,
    session_id  INTEGER NOT NULL,
    start_ticks INTEGER NOT NULL,
    boot_id     TEXT    NOT NULL,
    recorded_at INTEGER NOT NULL
) STRICT;
