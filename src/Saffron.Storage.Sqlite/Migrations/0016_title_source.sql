-- Feature 0037 (ADR 0077 points 11 and 13): which title a thread has. 'first_line' is the first line of its task, which is
-- task text and never goes in a notification; 'named' is the short name the small model gave it. Nothing recorded which one an
-- existing thread has, so each counts as its first line. Saffron opens on All threads, so the remembered selection goes.
-- An applied script is never edited.
ALTER TABLE thread ADD COLUMN title_source TEXT NOT NULL DEFAULT 'first_line' CHECK (title_source IN ('first_line', 'named'));

DELETE FROM setting WHERE key = 'workspace.selection';
