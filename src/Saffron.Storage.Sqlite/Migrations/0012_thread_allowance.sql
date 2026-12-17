-- Feature 0031 (ADR 0072, point 1): the allowances a thread holds, given by the user on a command's card and withdrawn by the
-- user; kept with the thread and deleted with it. A name only: no command text.
-- An applied script is never edited.
CREATE TABLE thread_allowance (
    thread_id    TEXT    NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    allowance    TEXT    NOT NULL CHECK (allowance IN ('reading','builds_and_tests')),
    given_at     INTEGER NOT NULL,
    decision_seq INTEGER NOT NULL,
    PRIMARY KEY (thread_id, allowance)
) STRICT, WITHOUT ROWID;
