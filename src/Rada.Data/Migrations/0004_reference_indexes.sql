-- Indexes on columns that reference paragraphs and utterances. Without them, replacing a sitting
-- checks every deleted row against the whole referencing table: hours instead of a minute on the
-- full corpus (found on the first forced re-ingest).
CREATE INDEX stage_notes_utterance_idx ON stage_notes (utterance_id);
CREATE INDEX stage_notes_segment_idx ON stage_notes (segment_id);
CREATE INDEX vote_events_anchor_idx ON vote_events (anchor_segment_id);
