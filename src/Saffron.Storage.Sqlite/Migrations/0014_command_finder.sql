-- Feature 0034, AC-8 (ADR 0074 point 6): the marker files' fingerprint command-finder last ran under for a project (empty
-- when none was stored then). It is not run again while the fingerprint is the same. Not a line, not a path: never logged.
-- An applied script is never edited.

ALTER TABLE project_commands_state ADD COLUMN finder_fingerprint TEXT;
