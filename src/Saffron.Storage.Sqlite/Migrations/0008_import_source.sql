-- Feature 0012 (slice 3e step 2), section 4: what kind of source an import came from (a folder, a package file, a Git
-- address), and for a Git address the folder inside the repository and the commit fetched. Rows written before are
-- folders. The address can name an account on a host: internal, never logged.
ALTER TABLE definition_import ADD COLUMN source_kind TEXT NOT NULL DEFAULT 'folder' CHECK (source_kind IN ('folder', 'file', 'git'));
ALTER TABLE definition_import ADD COLUMN source_commit TEXT;
ALTER TABLE definition_import ADD COLUMN source_folder TEXT;
