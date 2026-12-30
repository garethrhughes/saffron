-- Issue #114: whether a step of the thread's own ran between a snapshot and the one before it, so that a workflow's own changes
-- are never said to be made outside its thread. 1 for every row from before this script: nobody noted it. A yes or no.
-- An applied script is never edited.

ALTER TABLE git_snapshot ADD COLUMN own_work INTEGER NOT NULL DEFAULT 1 CHECK (own_work IN (0, 1));
