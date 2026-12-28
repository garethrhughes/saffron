-- Feature 0046, AC-1 (ADR 0086, points 1 and 11): the threads in which the user turned the checker on, and the model they turned it on with. No row:
-- off, as in every new thread. Only the user's own press writes it. Kept with the thread and deleted with it.
-- model is the exact one the user's yes was for, where it is known; untested says that they were warned that it hasn't passed Saffron's test.
-- An applied script is never edited.
CREATE TABLE thread_checker (
    thread_id   TEXT    NOT NULL PRIMARY KEY REFERENCES thread(id) ON DELETE CASCADE,
    model_alias TEXT    NOT NULL,
    model       TEXT,
    untested    INTEGER NOT NULL CHECK (untested IN (0, 1)),
    turned_on_at INTEGER NOT NULL
) STRICT, WITHOUT ROWID;
