-- Per-paragraph time: a long chair utterance reads out several vote results, and each needs its own
-- time to be paired with the right vote. Filled by ingest-parlamint (rerun it with --force).
ALTER TABLE segments ADD COLUMN started_at timestamp;
