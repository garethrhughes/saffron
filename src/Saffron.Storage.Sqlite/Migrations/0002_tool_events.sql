-- Slice 2a (feature 0002, section 4.4). An applied script is never edited.
ALTER TABLE event ADD COLUMN blob_ref TEXT;
ALTER TABLE event ADD COLUMN ref_seq INTEGER;
CREATE INDEX event_by_ref ON event (thread_id, ref_seq) WHERE ref_seq IS NOT NULL;
