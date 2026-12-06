-- Feature 0009 (slice 3c), section 6: where each imported file came from, so importing again updates a file the user
-- has not changed and keeps one they have. Paths are absolute and name the user's folders: internal, never logged.
CREATE TABLE definition_import (
    target       TEXT PRIMARY KEY,
    kind         TEXT NOT NULL CHECK (kind IN ('agent', 'skill')),
    source       TEXT NOT NULL,
    source_hash  TEXT NOT NULL,
    written_hash TEXT NOT NULL,
    rewritten    INTEGER NOT NULL CHECK (rewritten IN (0, 1)),
    imported_at  INTEGER NOT NULL
) STRICT;
