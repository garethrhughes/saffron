-- Slice 4a (feature 0013, sections 3 and 4.1): a workflow thread's copy of its workflow file, its cursor, and a session per
-- step. Its agents and their skills are rows of thread_definition as a one-agent thread's are, one per name.
-- An applied script is never edited.
CREATE TABLE thread_workflow (
    thread_id TEXT NOT NULL PRIMARY KEY REFERENCES thread(id) ON DELETE CASCADE,
    name      TEXT NOT NULL,
    root      TEXT NOT NULL CHECK (root IN ('project','home')),
    hash      TEXT NOT NULL,
    cursor    TEXT NOT NULL
) STRICT, WITHOUT ROWID;

-- The provider's session for each step id, so a step with context: continue resumes its own (AC-7).
CREATE TABLE thread_step_session (
    thread_id TEXT NOT NULL REFERENCES thread(id) ON DELETE CASCADE,
    step_id   TEXT NOT NULL,
    handle    TEXT NOT NULL,
    PRIMARY KEY (thread_id, step_id)
) STRICT, WITHOUT ROWID;
