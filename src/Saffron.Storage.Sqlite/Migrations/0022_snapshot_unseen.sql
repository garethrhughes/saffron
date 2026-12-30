-- Feature 0051, piece 3 (infosec, M-1): whether the folder held, as a snapshot was taken, something no snapshot looks into: a
-- submodule that isn't empty, or a file git was told not to look at that is there. 1 too when that couldn't be told, so it is
-- 1 for every row from before this script: nobody looked. A yes or no; no name of a file or a folder.
-- An applied script is never edited.

ALTER TABLE git_snapshot ADD COLUMN holds_unseen INTEGER NOT NULL DEFAULT 1 CHECK (holds_unseen IN (0, 1));
